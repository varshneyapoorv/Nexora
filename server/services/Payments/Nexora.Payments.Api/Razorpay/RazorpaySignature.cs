using System.Security.Cryptography;
using System.Text;

namespace Nexora.Payments.Api.Razorpay;

/// <summary>Server-side HMAC verification (P2). Both checks use constant-time
/// comparison — a timing oracle on signature bytes would let an attacker forge one.</summary>
public static class RazorpaySignature
{
    /// <summary>Checkout callback: HMAC-SHA256(orderId + "|" + paymentId, key_secret) hex.</summary>
    public static bool VerifyPayment(string razorpayOrderId, string razorpayPaymentId, string signature, string keySecret) =>
        FixedTimeEquals(Hmac($"{razorpayOrderId}|{razorpayPaymentId}", keySecret), signature);

    /// <summary>Webhook: HMAC-SHA256(raw request body, webhook_secret) hex in X-Razorpay-Signature.</summary>
    public static bool VerifyWebhook(string rawBody, string signature, string webhookSecret) =>
        FixedTimeEquals(Hmac(rawBody, webhookSecret), signature);

    public static string Hmac(string payload, string secret) =>
        Convert.ToHexStringLower(HMACSHA256.HashData(
            Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes(payload)));

    private static bool FixedTimeEquals(string expectedHex, string actual) =>
        CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(expectedHex),
            Encoding.UTF8.GetBytes(actual.ToLowerInvariant()));
}
