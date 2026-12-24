using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace HrmsApi.Services;

/// <summary>A school's WhatsApp Business connection (decrypted, for one call).</summary>
public sealed record WhatsAppAccount(string PhoneNumberId, string AccessToken);

/// <summary>The number Meta has for the Phone number ID.</summary>
public sealed record WhatsAppNumberInfo(string DisplayNumber, string? VerifiedName);

/// <summary>What Meta reported about a message it had accepted: "sent", "delivered", "read" or "failed" (with why).</summary>
public sealed record WhatsAppDelivery(string MessageId, string Status, DateTime At, string? Error)
{
    public const string Delivered = "delivered", Read = "read", Failed = "failed";
}

/// <summary>Meta said no (bad token, template not approved, number not on WhatsApp) or couldn't be reached.</summary>
public sealed class WhatsAppException(string message, bool retry = false, HttpStatusCode? status = null) : Exception(message)
{
    /// <summary>Worth trying again later (Meta down, rate limit); otherwise it won't work as it is.</summary>
    public bool Retry { get; } = retry;
    public HttpStatusCode? Status { get; } = status;
}

/// <summary>
/// WhatsApp Cloud API (Meta Graph API), only what fee messages need. Every call takes the school's own
/// Phone number ID and access token: each company sends from its own WhatsApp Business number.
/// Messages a business starts must use a template approved in WhatsApp Manager; its {{1}}, {{2}}… are
/// filled with <c>bodyValues</c>, and a template with a document header gets the receipt / invoice PDF.
/// </summary>
public interface IWhatsAppApi
{
    /// <summary>Checks the ID and token; returns the number parents will see.</summary>
    Task<WhatsAppNumberInfo> CheckAsync(WhatsAppAccount account, CancellationToken ct = default);
    /// <summary>Uploads a PDF for a message; returns Meta's media id (kept by Meta for 30 days).</summary>
    Task<string> UploadPdfAsync(WhatsAppAccount account, byte[] pdf, string fileName, CancellationToken ct = default);
    /// <summary>Sends a template message; returns Meta's "wamid.…".</summary>
    Task<string> SendTemplateAsync(WhatsAppAccount account, string toE164, string template, string language,
        IReadOnlyList<string> bodyValues, (string mediaId, string fileName)? document, CancellationToken ct = default);
}

public sealed class WhatsAppCloudApi : IWhatsAppApi
{
    public const string HttpClientName = "WhatsApp";
    private readonly IHttpClientFactory _http;
    private readonly string _base;

    public WhatsAppCloudApi(IHttpClientFactory http, IConfiguration config)
    {
        _http = http;
        // Graph API versions stay usable for about two years; override with WhatsApp__GraphVersion
        _base = $"https://graph.facebook.com/{config["WhatsApp:GraphVersion"] ?? "v23.0"}/";
    }

    public async Task<WhatsAppNumberInfo> CheckAsync(WhatsAppAccount account, CancellationToken ct = default)
    {
        var json = await SendAsync(account, HttpMethod.Get,
            $"{Uri.EscapeDataString(account.PhoneNumberId)}?fields=display_phone_number,verified_name", null, ct);
        var number = Str(json, "display_phone_number");
        if (string.IsNullOrEmpty(number)) throw new WhatsAppException("Meta didn't return a phone number for this Phone number ID.");
        return new WhatsAppNumberInfo(number, Str(json, "verified_name"));
    }

    public async Task<string> UploadPdfAsync(WhatsAppAccount account, byte[] pdf, string fileName, CancellationToken ct = default)
    {
        using var form = new MultipartFormDataContent
        {
            { new StringContent("whatsapp"), "messaging_product" },
            { new StringContent("application/pdf"), "type" }
        };
        var file = new ByteArrayContent(pdf);
        file.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        form.Add(file, "file", fileName);
        var json = await SendAsync(account, HttpMethod.Post, $"{Uri.EscapeDataString(account.PhoneNumberId)}/media", form, ct);
        return Str(json, "id") ?? throw new WhatsAppException("Meta didn't return the uploaded file.", retry: true);
    }

    public async Task<string> SendTemplateAsync(WhatsAppAccount account, string toE164, string template, string language,
        IReadOnlyList<string> bodyValues, (string mediaId, string fileName)? document, CancellationToken ct = default)
    {
        var components = new List<object>();
        if (document is { } d)
            components.Add(new
            {
                type = "header",
                parameters = new object[] { new { type = "document", document = new { id = d.mediaId, filename = d.fileName } } }
            });
        if (bodyValues.Count > 0)
            components.Add(new { type = "body", parameters = bodyValues.Select(v => (object)new { type = "text", text = v }).ToArray() });

        var body = new
        {
            messaging_product = "whatsapp",
            recipient_type = "individual",
            to = new string(toE164.Where(char.IsDigit).ToArray()),
            type = "template",
            template = new { name = template, language = new { code = language }, components }
        };
        var json = await SendAsync(account, HttpMethod.Post, $"{Uri.EscapeDataString(account.PhoneNumberId)}/messages",
            JsonContent.Create(body), ct);
        if (json.ValueKind == JsonValueKind.Object && json.TryGetProperty("messages", out var m)
            && m.ValueKind == JsonValueKind.Array && m.GetArrayLength() > 0)
            return Str(m[0], "id") ?? "";
        throw new WhatsAppException("Meta didn't accept the message.", retry: true);
    }

    private static string? Str(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private async Task<JsonElement> SendAsync(WhatsAppAccount account, HttpMethod method, string path, HttpContent? content, CancellationToken ct)
    {
        var client = _http.CreateClient(HttpClientName);
        using var req = new HttpRequestMessage(method, _base + path) { Content = content };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", account.AccessToken);

        HttpResponseMessage res;
        try { res = await client.SendAsync(req, ct); }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            throw new WhatsAppException("WhatsApp can't be reached right now.", retry: true);
        }
        using (res)
        {
            var text = await res.Content.ReadAsStringAsync(ct);
            JsonElement json;
            try { json = JsonDocument.Parse(string.IsNullOrWhiteSpace(text) ? "{}" : text).RootElement.Clone(); }
            catch (JsonException) { json = default; }
            if (res.IsSuccessStatusCode) return json;
            throw Problem(res.StatusCode, json);
        }
    }

    /// <summary>Meta's error in words the office understands (codes: developers.facebook.com/docs/whatsapp/cloud-api/support/error-codes).</summary>
    private static WhatsAppException Problem(HttpStatusCode status, JsonElement json)
    {
        int code = 0;
        string? message = null, details = null;
        if (json.ValueKind == JsonValueKind.Object && json.TryGetProperty("error", out var err) && err.ValueKind == JsonValueKind.Object)
        {
            if (err.TryGetProperty("code", out var c) && c.TryGetInt32(out var n)) code = n;
            message = Str(err, "message");
            if (err.TryGetProperty("error_data", out var data)) details = Str(data, "details");
        }
        var retry = status is HttpStatusCode.TooManyRequests || (int)status >= 500 || code is 4 or 80007 or 130429 or 131000 or 131016 or 133004;
        return new WhatsAppException(Explain(code, message, details) ?? $"WhatsApp answered {(int)status} ({status}).", retry, status);
    }

    /// <summary>A Meta error code in words the office understands, else Meta's own words; null = Meta said nothing.</summary>
    private static string? Explain(int code, string? message, string? details)
    {
        var text = code switch
        {
            190 => "The access token is not valid any more (it may have expired). Connect WhatsApp again with a permanent token.",
            10 or 200 => "The access token doesn't have permission to send from this number (give the system user whatsapp_business_messaging).",
            100 when (message ?? "").Contains("phone", StringComparison.OrdinalIgnoreCase) => "Check the Phone number ID (WhatsApp Manager → API setup).",
            131026 => "This number is not on WhatsApp (or can't receive messages).",
            131049 => "WhatsApp chose not to deliver it to this person now (its limit on marketing messages). Make sure the template's category is Utility, or try again in a day.",
            131050 => "This person has stopped marketing messages from the school on WhatsApp.",
            131053 => "WhatsApp could not use the PDF.",
            130472 => "WhatsApp did not deliver it (this person is in one of WhatsApp's own tests). Send it another way.",
            131030 => "Meta's test number can only send to numbers on its list: add this mobile in developers.facebook.com → your app → Try it out → To → Manage phone number list.",
            131047 => "More than 24 hours since the parent last wrote: only approved templates can be sent.",
            131051 => "This message type isn't supported.",
            132000 => "The template's number of {{ }} values doesn't match what was sent. Check the template in WhatsApp Manager.",
            132001 => "The template doesn't exist in this language, or isn't approved yet. Check its name and language.",
            132005 => "A value is too long for the template.",
            132007 => "The template was paused or rejected by WhatsApp.",
            132012 or 132018 => "The template's header doesn't match (tick \"attach the PDF\" only when the template has a Document header, and always when it has one).",
            133010 => "This phone number isn't registered with the WhatsApp Cloud API yet.",
            131042 => "There's a payment problem on the WhatsApp Business account (Meta Business → Billing).",
            131031 => "The WhatsApp Business account is locked or restricted.",
            _ => null
        };
        if (text == null)
        {
            var raw = string.IsNullOrWhiteSpace(details) ? message : $"{message} — {details}";
            if (string.IsNullOrWhiteSpace(raw)) return null;
            text = "WhatsApp: " + raw;
        }
        return text.Length > 480 ? text[..479] + "…" : text;
    }

    /// <summary>
    /// The delivery reports in a webhook call (entry[].changes[].value.statuses[]); parents' own messages and
    /// anything else are ignored.
    /// </summary>
    public static List<WhatsAppDelivery> ParseDeliveries(JsonElement root)
    {
        static IEnumerable<JsonElement> Items(JsonElement e, string name) =>
            e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Array
                ? v.EnumerateArray() : Enumerable.Empty<JsonElement>();

        var list = new List<WhatsAppDelivery>();
        foreach (var change in Items(root, "entry").SelectMany(e => Items(e, "changes")))
        {
            if (change.ValueKind != JsonValueKind.Object || !change.TryGetProperty("value", out var value)) continue;
            foreach (var st in Items(value, "statuses"))
            {
                if (Str(st, "id") is not { Length: > 0 } id || Str(st, "status") is not { } state) continue;
                var at = long.TryParse(Str(st, "timestamp"), out var unix) && unix is > 0 and < 253402300800
                    ? DateTimeOffset.FromUnixTimeSeconds(unix).UtcDateTime : DateTime.UtcNow;
                string? error = null;
                if (state == WhatsAppDelivery.Failed)
                {
                    var err = Items(st, "errors").FirstOrDefault();
                    var code = err.ValueKind == JsonValueKind.Object && err.TryGetProperty("code", out var c)
                               && c.ValueKind == JsonValueKind.Number && c.TryGetInt32(out var n) ? n : 0;
                    var details = err.ValueKind == JsonValueKind.Object && err.TryGetProperty("error_data", out var data) ? Str(data, "details") : null;
                    error = Explain(code, Str(err, "message") ?? Str(err, "title"), details) ?? "WhatsApp could not deliver it.";
                }
                list.Add(new WhatsAppDelivery(id, state, at, error));
            }
        }
        return list;
    }
}
