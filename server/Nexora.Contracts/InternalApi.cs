namespace Nexora.Contracts;

// ─────────────────────────────────────────────────────────────────────────────
// Internal (service-to-service) HTTP read contracts. These endpoints live under
// /internal/* which the gateway does NOT route (only /api/*) — reachable only on
// the internal ingress (invariant #1). Per-service identity hardens this at M10.
// ─────────────────────────────────────────────────────────────────────────────

/// <summary>Catalog → Payments: the live course facts read ONCE at order creation,
/// then frozen into the order as the snapshot (hardened §1.3).</summary>
public sealed record CoursePurchaseInfo(
    Guid Id,
    Guid EducatorId,
    string EducatorDisplayName,
    string Title,
    decimal Price,
    string Currency,
    bool IsPublished);

/// <summary>Identity → Payments: where an educator's Route transfer goes.
/// Null LinkedAccountId ⇒ transfer can't be attempted (split stays Pending).</summary>
public sealed record EducatorPayoutInfo(
    Guid UserId,
    string? RouteLinkedAccountId,
    string ApprovalStatus);

/// <summary>Learning → Media: the enrollment fact behind stream authz (Z5/Z6).
/// Media asks ONLY when the lesson isn't a preview (hardened §2.2).</summary>
public sealed record EnrollmentStatusInfo(
    Guid UserId,
    Guid CourseId,
    bool Enrolled);

/// <summary>Learning → Chat: authoritative enrollment tuple. Chat's reconciler
/// (M10/M2) diffs its read-model against this snapshot to correct any drift a
/// lost/delayed event might have caused.</summary>
public sealed record EnrollmentSnapshotItem(
    Guid UserId,
    Guid CourseId,
    Guid EducatorId);

/// <summary>Catalog → Media (projection miss fallback): the stream-relevant
/// lesson facts. The projection fed by LessonPublished is the primary source.
/// CourseEducatorId lets Media re-verify asset ownership at grant time (Z2).</summary>
public sealed record LessonStreamFacts(
    Guid LessonId,
    Guid CourseId,
    Guid CourseEducatorId,
    bool IsPreview,
    string? YouTubeVideoId,
    Guid? MediaAssetId,
    bool CoursePublished);

/// <summary>Media → Catalog: who owns a video asset. Catalog checks this at
/// lesson attach so an educator can't reference another educator's asset (Z2).</summary>
public sealed record MediaAssetInfo(
    Guid Id,
    Guid EducatorId,
    string Status);
