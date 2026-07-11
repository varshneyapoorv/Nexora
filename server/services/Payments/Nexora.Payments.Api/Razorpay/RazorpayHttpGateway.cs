using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;

namespace Nexora.Payments.Api.Razorpay;

/// <summary>Thin typed client over the Razorpay REST API (test mode in dev).
/// Basic auth key_id:key_secret; amounts are paise end-to-end (Razorpay native unit).</summary>
public sealed class RazorpayHttpGateway(HttpClient http, IOptions<RazorpayOptions> options) : IRazorpayGateway
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<string> CreateOrderAsync(long amountPaise, string currency, string receipt, CancellationToken ct)
    {
        var res = await SendAsync(HttpMethod.Post, "orders",
            new { amount = amountPaise, currency, receipt }, ct);
        return res.GetProperty("id").GetString()!;
    }

    public async Task<RazorpayPayment> GetPaymentAsync(string paymentId, CancellationToken ct)
    {
        var res = await SendAsync(HttpMethod.Get, $"payments/{Uri.EscapeDataString(paymentId)}", null, ct);
        return new RazorpayPayment(
            res.GetProperty("id").GetString()!,
            res.GetProperty("order_id").GetString() ?? "",
            res.GetProperty("amount").GetInt64(),
            res.GetProperty("status").GetString() ?? "",
            res.GetProperty("currency").GetString() ?? "");
    }

    public async Task<string> CreateTransferAsync(string paymentId, string linkedAccountId, long amountPaise, string currency, CancellationToken ct)
    {
        var res = await SendAsync(HttpMethod.Post,
            $"payments/{Uri.EscapeDataString(paymentId)}/transfers",
            new { transfers = new[] { new { account = linkedAccountId, amount = amountPaise, currency } } }, ct);
        return res.GetProperty("items")[0].GetProperty("id").GetString()!;
    }

    public async Task<IReadOnlyList<RazorpayTransfer>> GetTransfersAsync(string paymentId, CancellationToken ct)
    {
        var res = await SendAsync(HttpMethod.Get,
            $"payments/{Uri.EscapeDataString(paymentId)}/transfers", null, ct);
        return [.. res.GetProperty("items").EnumerateArray().Select(t => new RazorpayTransfer(
            t.GetProperty("id").GetString()!,
            t.GetProperty("amount").GetInt64(),
            t.TryGetProperty("status", out var s) ? s.GetString() ?? "" : ""))];
    }

    private async Task<JsonElement> SendAsync(HttpMethod method, string path, object? body, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(method, path);
        var o = options.Value;
        req.Headers.Authorization = new AuthenticationHeaderValue("Basic",
            Convert.ToBase64String(Encoding.UTF8.GetBytes($"{o.KeyId}:{o.KeySecret}")));
        if (body is not null)
            req.Content = new StringContent(JsonSerializer.Serialize(body, Json), Encoding.UTF8, "application/json");

        HttpResponseMessage res;
        try
        {
            res = await http.SendAsync(req, ct);
        }
        catch (HttpRequestException ex)
        {
            throw new RazorpayApiException($"Razorpay unreachable ({method} {path}).", ex);
        }

        using (res)
        {
            var json = await res.Content.ReadAsStringAsync(ct);
            if (!res.IsSuccessStatusCode)
                // Razorpay error bodies carry no secrets; status+body aid reconciliation.
                throw new RazorpayApiException($"Razorpay {method} {path} → {(int)res.StatusCode}: {json}");
            return JsonDocument.Parse(json).RootElement.Clone();
        }
    }
}
