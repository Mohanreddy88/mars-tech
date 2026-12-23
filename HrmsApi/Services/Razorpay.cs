using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace HrmsApi.Services;

/// <summary>A school's Razorpay API keys (decrypted, for one call).</summary>
public sealed record RazorpayKeys(string KeyId, string KeySecret)
{
    public bool TestMode => KeyId.StartsWith("rzp_test_", StringComparison.Ordinal);
}

/// <summary>A Razorpay payment, as much of it as we use.</summary>
public sealed record RazorpayPayment(string Id, string OrderId, string Status, long AmountPaise, string Method,
    string? Detail, string? Error)
{
    public bool Captured => Status == "captured";
    public bool Authorized => Status == "authorized";
    public bool Failed => Status == "failed";
}

/// <summary>Razorpay said no (bad keys, bad request) or couldn't be reached.</summary>
public sealed class RazorpayException(string message, HttpStatusCode? status = null) : Exception(message)
{
    public HttpStatusCode? Status { get; } = status;
}

/// <summary>
/// Razorpay's REST API (https://api.razorpay.com/v1), only what online fee payments need. Every call
/// takes the school's own keys: each company has its own Razorpay account.
/// </summary>
public interface IRazorpayApi
{
    /// <summary>Null when the keys work, else what's wrong (to show the admin).</summary>
    Task<string?> CheckKeysAsync(RazorpayKeys keys, CancellationToken ct = default);
    /// <summary>Creates an order for the amount (paise); returns its "order_…" id.</summary>
    Task<string> CreateOrderAsync(RazorpayKeys keys, long amountPaise, string receipt, IDictionary<string, string> notes, CancellationToken ct = default);
    Task<List<RazorpayPayment>> OrderPaymentsAsync(RazorpayKeys keys, string orderId, CancellationToken ct = default);
    Task<RazorpayPayment> PaymentAsync(RazorpayKeys keys, string paymentId, CancellationToken ct = default);
    /// <summary>Captures an authorized payment (when the account doesn't capture automatically).</summary>
    Task<RazorpayPayment> CaptureAsync(RazorpayKeys keys, string paymentId, long amountPaise, CancellationToken ct = default);
    /// <summary>Refunds the whole payment; returns the "rfnd_…" id.</summary>
    Task<string> RefundAsync(RazorpayKeys keys, string paymentId, string reason, CancellationToken ct = default);
}

public static class RazorpaySignature
{
    /// <summary>The checkout's reply is real: HMAC-SHA256(order_id|payment_id, key secret), hex.</summary>
    public static bool CheckoutIsValid(string orderId, string paymentId, string signature, string keySecret) =>
        Matches($"{orderId}|{paymentId}", signature, keySecret);

    /// <summary>The webhook call is real: HMAC-SHA256(raw body, webhook secret), hex (X-Razorpay-Signature).</summary>
    public static bool WebhookIsValid(string rawBody, string signature, string webhookSecret) =>
        Matches(rawBody, signature, webhookSecret);

    public static string Sign(string data, string secret) =>
        Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes(data))).ToLowerInvariant();

    private static bool Matches(string data, string signature, string secret)
    {
        if (string.IsNullOrEmpty(signature) || string.IsNullOrEmpty(secret)) return false;
        var expected = Encoding.ASCII.GetBytes(Sign(data, secret));
        var given = Encoding.ASCII.GetBytes(signature.Trim().ToLowerInvariant());
        return CryptographicOperations.FixedTimeEquals(expected, given);
    }

    /// <summary>Rupees → paise (Razorpay amounts are whole paise).</summary>
    public static long Paise(decimal rupees) => (long)Math.Round(rupees * 100, MidpointRounding.AwayFromZero);
}

public sealed class RazorpayApi : IRazorpayApi
{
    public const string HttpClientName = "Razorpay";
    private readonly IHttpClientFactory _http;

    public RazorpayApi(IHttpClientFactory http) => _http = http;

    public async Task<string?> CheckKeysAsync(RazorpayKeys keys, CancellationToken ct = default)
    {
        try
        {
            await SendAsync(keys, HttpMethod.Get, "orders?count=1", null, ct);
            return null;
        }
        catch (RazorpayException ex) when (ex.Status is HttpStatusCode.Unauthorized)
        {
            return "Razorpay didn't accept these keys. Copy the Key ID and Key Secret again (Razorpay → Account & Settings → API Keys).";
        }
        catch (RazorpayException ex)
        {
            return ex.Message;
        }
    }

    public async Task<string> CreateOrderAsync(RazorpayKeys keys, long amountPaise, string receipt, IDictionary<string, string> notes, CancellationToken ct = default)
    {
        var body = new { amount = amountPaise, currency = "INR", receipt, notes };
        var json = await SendAsync(keys, HttpMethod.Post, "orders", body, ct);
        return json.GetProperty("id").GetString() ?? throw new RazorpayException("Razorpay didn't return an order.");
    }

    public async Task<List<RazorpayPayment>> OrderPaymentsAsync(RazorpayKeys keys, string orderId, CancellationToken ct = default)
    {
        var json = await SendAsync(keys, HttpMethod.Get, $"orders/{Uri.EscapeDataString(orderId)}/payments", null, ct);
        return json.TryGetProperty("items", out var items) && items.ValueKind == JsonValueKind.Array
            ? items.EnumerateArray().Select(ToPayment).ToList()
            : new();
    }

    public async Task<RazorpayPayment> PaymentAsync(RazorpayKeys keys, string paymentId, CancellationToken ct = default) =>
        ToPayment(await SendAsync(keys, HttpMethod.Get, $"payments/{Uri.EscapeDataString(paymentId)}", null, ct));

    public async Task<RazorpayPayment> CaptureAsync(RazorpayKeys keys, string paymentId, long amountPaise, CancellationToken ct = default) =>
        ToPayment(await SendAsync(keys, HttpMethod.Post, $"payments/{Uri.EscapeDataString(paymentId)}/capture",
            new { amount = amountPaise, currency = "INR" }, ct));

    public async Task<string> RefundAsync(RazorpayKeys keys, string paymentId, string reason, CancellationToken ct = default)
    {
        var json = await SendAsync(keys, HttpMethod.Post, $"payments/{Uri.EscapeDataString(paymentId)}/refund",
            new { notes = new Dictionary<string, string> { ["reason"] = reason.Length > 250 ? reason[..250] : reason } }, ct);
        return json.GetProperty("id").GetString() ?? "";
    }

    /// <summary>Reads a payment entity (API reply or webhook payload).</summary>
    public static RazorpayPayment ToPayment(JsonElement p)
    {
        string? Str(JsonElement e, string name) =>
            e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

        var method = Str(p, "method") ?? "";
        var detail = method switch
        {
            "upi" => Str(p, "vpa") is { } vpa ? $"UPI · {vpa}" : "UPI",
            "card" when p.TryGetProperty("card", out var c) && c.ValueKind == JsonValueKind.Object =>
                $"Card · {Str(c, "network")} ••{Str(c, "last4")}".Trim(),
            "card" => "Card",
            "netbanking" => $"Net banking · {Str(p, "bank")}".TrimEnd(' ', '·'),
            "wallet" => $"Wallet · {Str(p, "wallet")}".TrimEnd(' ', '·'),
            "" => null,
            _ => method
        };
        return new RazorpayPayment(
            Str(p, "id") ?? "", Str(p, "order_id") ?? "", Str(p, "status") ?? "",
            p.TryGetProperty("amount", out var a) && a.TryGetInt64(out var paise) ? paise : 0,
            method, detail, Str(p, "error_description"));
    }

    private async Task<JsonElement> SendAsync(RazorpayKeys keys, HttpMethod method, string path, object? body, CancellationToken ct)
    {
        var client = _http.CreateClient(HttpClientName);
        using var req = new HttpRequestMessage(method, "https://api.razorpay.com/v1/" + path);
        req.Headers.Authorization = new AuthenticationHeaderValue("Basic",
            Convert.ToBase64String(Encoding.UTF8.GetBytes($"{keys.KeyId}:{keys.KeySecret}")));
        if (body != null) req.Content = JsonContent.Create(body, options: new JsonSerializerOptions { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull });

        HttpResponseMessage res;
        try { res = await client.SendAsync(req, ct); }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            throw new RazorpayException("Razorpay can't be reached right now. Try again in a minute.");
        }
        using (res)
        {
            var text = await res.Content.ReadAsStringAsync(ct);
            JsonElement json;
            try { json = JsonDocument.Parse(string.IsNullOrWhiteSpace(text) ? "{}" : text).RootElement.Clone(); }
            catch (JsonException) { json = default; }

            if (res.IsSuccessStatusCode) return json;

            var message = json.ValueKind == JsonValueKind.Object && json.TryGetProperty("error", out var err)
                          && err.TryGetProperty("description", out var d) ? d.GetString() : null;
            throw new RazorpayException(string.IsNullOrWhiteSpace(message)
                ? $"Razorpay answered {(int)res.StatusCode} ({res.ReasonPhrase})."
                : $"Razorpay: {message}", res.StatusCode);
        }
    }
}
