namespace Nexora.Contracts;

// ─────────────────────────────────────────────────────────────────────────────
// Event contracts shared across the mesh (plan.md §4). Producers publish these
// via the transactional outbox; consumers dedupe/act idempotently.
// Records only — no behavior. Do NOT redefine these per service.
// ─────────────────────────────────────────────────────────────────────────────

/// <summary>Payments → Learning. Emitted after HMAC + amount-vs-snapshot verification and Route split.
/// OrderId is the Payments-internal order id — Learning's idempotency key (unique index).
/// Amount/CourseTitle are the order-creation snapshots (never live Catalog values).</summary>
public sealed record PaymentVerified(
    Guid UserId,
    Guid CourseId,
    Guid EducatorId,
    Guid OrderId,
    decimal Amount,
    string Currency,
    string CourseTitle);

/// <summary>Learning → Chat (read-model) and others. Emitted when an enrollment is created.
/// Carries EducatorId so Chat's read-model can authorize student↔educator DMs
/// (and student↔student shared-course) with NO cross-service call on the send path.</summary>
public sealed record EnrollmentCreated(
    Guid UserId,
    Guid CourseId,
    Guid EducatorId);

/// <summary>Payments → Learning/Chat/Media. Refund revokes enrollment, chat membership, stream cache.</summary>
public sealed record Unenrolled(
    Guid UserId,
    Guid CourseId,
    Guid OrderId);

/// <summary>Media → TranscodeWorker. Raw upload passed quarantine validation (ffprobe).</summary>
public sealed record VideoUploaded(
    Guid AssetId,
    string StorageKey);

/// <summary>TranscodeWorker → Media. HLS renditions written to the private bucket.</summary>
public sealed record VideoReady(
    Guid AssetId,
    string HlsPlaylistKey,
    IReadOnlyList<string> Qualities);

/// <summary>TranscodeWorker → Media. Input couldn't be transcoded (bad media,
/// ffmpeg failure). Media marks the asset failed; no VideoReady is emitted.</summary>
public sealed record VideoTranscodeFailed(
    Guid AssetId,
    string Reason);

/// <summary>Catalog → Media projection: the stream-authz facts for one lesson.
/// Carries the video source AND the course's educator, so a grant needs NO live
/// Catalog call and can re-verify asset ownership locally (hardened §2.2 / Z2).</summary>
public sealed record LessonPublished(
    Guid LessonId,
    Guid CourseId,
    Guid CourseEducatorId,
    bool IsPreview,
    string? YouTubeVideoId,
    Guid? MediaAssetId);

/// <summary>Catalog → Media projection: lesson no longer streamable (unpublish/delete).
/// Without this, a stale projection row would keep authorizing a retired preview.</summary>
public sealed record LessonRetired(
    Guid LessonId,
    Guid CourseId);

/// <summary>Chat → notifications. Offline recipient gets an email/push.</summary>
public sealed record MessageReceived(
    Guid ConversationId,
    Guid SenderId,
    Guid RecipientId,
    DateTimeOffset SentAt);
