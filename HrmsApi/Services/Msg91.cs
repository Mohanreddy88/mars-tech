using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace HrmsApi.Services;

/// <summary>MSG91 said no (bad auth key, template not approved, no credits) or couldn't be reached.</summary>
public sealed class SmsException(string message, bool retry = false) : Exception(message)
{
    /// <summary>Worth trying again later (MSG91 down); otherwise it won't work as it is.</summary>
    public bool Retry { get; } = retry;
}

/// <summary>
/// SMS through MSG91 (India), only what parent messages need. Every call takes the school's own auth key:
/// each school sends from its own MSG91 account, with its own DLT sender ID and templates. A message is
/// sent with an MSG91 template ID (the template is linked to the DLT template in MSG91); its variables are
/// filled with <c>values</c> in order (var1, var2…).
/// </summary>
public interface ISmsApi
{
    /// <summary>Checks the auth key; returns the SMS credits left, or null when MSG91 didn't say.</summary>
    Task<decimal?> CheckAsync(string authKey, CancellationToken ct = default);
    /// <summary>Sends one template SMS to an Indian mobile ("+919876543210"); returns MSG91's request id.</summary>
    Task<string> SendAsync(string authKey, string templateId, string toE164, IReadOnlyList<string> values, CancellationToken ct = default);
}

/// <summary>
/// MSG91's v5 template ("flow") API: POST {base}/api/v5/flow with header <c>authkey</c> and
/// <c>{ template_id, short_url, recipients: [{ mobiles: "91…", var1: …, var2: … }] }</c>; answer
/// <c>{ type: "success" | "error", message }</c>. The credits check uses the balance API (route 4 =
/// transactional). The base address can be changed with Sms__Msg91BaseUrl.
/// </summary>
public sealed class Msg91Api : ISmsApi
{
    public const string HttpClientName = "Msg91";
    private readonly IHttpClientFactory _http;
    private readonly string _base;

    public Msg91Api(IHttpClientFactory http, IConfiguration config)
    {
        _http = http;
        _base = (config["Sms:Msg91BaseUrl"] ?? "https://control.msg91.com").TrimEnd('/');
    }

    public async Task<decimal?> CheckAsync(string authKey, CancellationToken ct = default)
    {
        var client = _http.CreateClient(HttpClientName);
        HttpResponseMessage res;
        try { res = await client.GetAsync($"{_base}/api/balance.php?authkey={Uri.EscapeDataString(authKey)}&type=4", ct); }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            throw new SmsException("MSG91 can't be reached right now. Try again in a minute.", retry: true);
        }
        using (res)
        {
            var text = (await res.Content.ReadAsStringAsync(ct)).Trim().Trim('"');
            if (decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out var credits)) return credits;
            var (type, message) = Answer(text);
            if (type == "error" || res.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden
                || text.Contains("auth", StringComparison.OrdinalIgnoreCase))
                throw new SmsException(Explain(message ?? text));
            return null;   // answered, but not with a number: the test message will tell
        }
    }

    public async Task<string> SendAsync(string authKey, string templateId, string toE164, IReadOnlyList<string> values, CancellationToken ct = default)
    {
        var recipient = new Dictionary<string, string> { ["mobiles"] = new string(toE164.Where(char.IsDigit).ToArray()) };
        for (var i = 0; i < values.Count; i++)
        {
            // The variable names in the MSG91 template: ##var1##, ##var2##… (VAR1 also accepted, in case it was typed in capitals)
            recipient[$"var{i + 1}"] = values[i];
            recipient[$"VAR{i + 1}"] = values[i];
        }
        var body = new { template_id = templateId, short_url = "0", recipients = new[] { recipient } };

        var client = _http.CreateClient(HttpClientName);
        using var req = new HttpRequestMessage(HttpMethod.Post, $"{_base}/api/v5/flow") { Content = JsonContent.Create(body) };
        req.Headers.Add("authkey", authKey);
        req.Headers.Accept.ParseAdd("application/json");

        HttpResponseMessage res;
        try { res = await client.SendAsync(req, ct); }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            throw new SmsException("MSG91 can't be reached right now.", retry: true);
        }
        using (res)
        {
            var text = await res.Content.ReadAsStringAsync(ct);
            var (type, message) = Answer(text);
            if (res.IsSuccessStatusCode && type == "success") return message ?? "";
            if ((int)res.StatusCode >= 500 || res.StatusCode == HttpStatusCode.TooManyRequests)
                throw new SmsException("MSG91 is busy or down; it will be tried again.", retry: true);
            throw new SmsException(Explain(message ?? $"MSG91 answered {(int)res.StatusCode}."));
        }
    }

    private static (string? type, string? message) Answer(string text)
    {
        try
        {
            var json = JsonDocument.Parse(string.IsNullOrWhiteSpace(text) ? "{}" : text).RootElement;
            if (json.ValueKind != JsonValueKind.Object) return (null, null);
            string? S(string n) => json.TryGetProperty(n, out var v) ? v.ValueKind == JsonValueKind.String ? v.GetString() : v.ToString() : null;
            return (S("type")?.ToLowerInvariant(), S("message") ?? S("msg"));
        }
        catch (JsonException) { return (null, null); }
    }

    /// <summary>MSG91's answer in words the office understands.</summary>
    private static string Explain(string message)
    {
        var m = message.ToLowerInvariant();
        if (m.Contains("auth")) return "MSG91 refused the auth key. Copy it again from MSG91 → Authkey (API).";
        if (m.Contains("template")) return $"MSG91: {message}. Check the template ID and that its DLT template is approved.";
        if (m.Contains("balance") || m.Contains("credit")) return "No SMS credits left in the school's MSG91 account. Recharge in MSG91.";
        if (m.Contains("ip")) return $"MSG91: {message}. Turn off IP security for the auth key in MSG91, or allow the server's address.";
        return "MSG91: " + message;
    }
}
