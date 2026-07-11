namespace Nexora.Identity.Domain;

/// <summary>Educator lifecycle: self-register → Pending → Admin approves/suspends
/// (SECURITY.md Z3). RouteLinkedAccountId lands in M5 (Razorpay Route onboarding).</summary>
public enum EducatorApprovalStatus
{
    Pending = 0,
    Approved = 1,
    Suspended = 2,
}

public class EducatorProfile
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public string? Bio { get; set; }
    public EducatorApprovalStatus ApprovalStatus { get; set; } = EducatorApprovalStatus.Pending;
    public string? RouteLinkedAccountId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? ApprovedAt { get; set; }
}
