namespace Nexora.Learning.Domain;

/// <summary>Student ↔ course access record (plan §7). OrderId is the idempotency
/// key: PaymentVerified is at-least-once, and the unique index on OrderId makes
/// a duplicate delivery a no-op (hardened §1.6 / P3).</summary>
public class Enrollment
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public Guid CourseId { get; set; }
    /// <summary>Course's educator (from the verified payment) — lets Learning be the
    /// authoritative snapshot Chat's read-model reconciler diffs against (M10/M2).</summary>
    public Guid EducatorId { get; set; }
    public Guid OrderId { get; set; }
    /// <summary>Course title frozen at purchase — dashboards never depend on a live Catalog call.</summary>
    public string CourseTitleSnapshot { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
}
