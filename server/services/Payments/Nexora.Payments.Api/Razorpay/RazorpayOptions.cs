namespace Nexora.Payments.Api.Razorpay;

/// <summary>Bound from config/user-secrets ("Razorpay" section) — never committed.
/// CommissionPct is the SERVER-owned platform cut (P6): clients never send it.</summary>
public sealed class RazorpayOptions
{
    public const string SectionName = "Razorpay";

    public string KeyId { get; set; } = "";
    public string KeySecret { get; set; } = "";
    public string WebhookSecret { get; set; } = "";
    /// <summary>Platform commission fraction 0..1 (default 50/50 split — plan §13).</summary>
    public decimal CommissionPct { get; set; } = 0.5m;
}
