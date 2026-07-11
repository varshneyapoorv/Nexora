namespace Nexora.Payments.Api.Razorpay;

/// <summary>The payment provider seam: real HTTP client in production, fake in
/// tests (the saga's correctness — HMAC, snapshot compare, split, outbox — is
/// ours and fully testable without Razorpay credentials).</summary>
public interface IRazorpayGateway
{
    /// <summary>Creates a Razorpay order for the snapshot amount; returns its id.</summary>
    Task<string> CreateOrderAsync(long amountPaise, string currency, string receipt, CancellationToken ct);

    /// <summary>Fetches the payment so /verify can compare the CAPTURED amount
    /// against the order snapshot (P1) — never trusting the client's numbers.</summary>
    Task<RazorpayPayment> GetPaymentAsync(string paymentId, CancellationToken ct);

    /// <summary>Route transfer of the educator share to their linked account; returns transfer id.</summary>
    Task<string> CreateTransferAsync(string paymentId, string linkedAccountId, long amountPaise, string currency, CancellationToken ct);

    /// <summary>Transfers already attached to a payment. The outbound idempotency
    /// check: a lost HTTP response must not become a SECOND transfer on retry.</summary>
    Task<IReadOnlyList<RazorpayTransfer>> GetTransfersAsync(string paymentId, CancellationToken ct);
}

public sealed record RazorpayPayment(string Id, string OrderId, long AmountPaise, string Status, string Currency);

public sealed record RazorpayTransfer(string Id, long AmountPaise, string Status);

/// <summary>A Razorpay API call failed (network, 4xx/5xx, KYC…). The saga maps
/// this to its own state machine — it never bubbles as a raw 500 to students.</summary>
public sealed class RazorpayApiException(string message, Exception? inner = null) : Exception(message, inner);
