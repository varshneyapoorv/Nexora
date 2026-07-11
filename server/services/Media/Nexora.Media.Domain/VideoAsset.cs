namespace Nexora.Media.Domain;

public enum AssetStatus
{
    AwaitingUpload = 0,
    Quarantined = 1,   // bytes landed in the quarantine bucket, not yet validated
    Validated = 2,     // ffprobe passed → VideoUploaded emitted → transcode (M7)
    Ready = 3,         // HLS renditions in the media bucket (VideoReady)
    Rejected = 4,      // failed quarantine validation — never leaves quarantine
    TranscodeFailed = 5, // passed validation but ffmpeg couldn't produce HLS (VideoTranscodeFailed)
}

/// <summary>One uploaded video (plan §7). The key prefix binds the object to its
/// uploading educator (C4 — no educator can overwrite another's asset); nothing
/// is streamable until the full quarantine → validate → transcode chain completes.</summary>
public class VideoAsset
{
    public Guid Id { get; set; }
    public Guid EducatorId { get; set; }
    public string OriginalFileName { get; set; } = "";
    public string ContentType { get; set; } = "";
    public long DeclaredSizeBytes { get; set; }

    /// <summary>quarantine bucket key: raw/{educatorId}/{assetId}/{fileName}</summary>
    public string QuarantineKey { get; set; } = "";
    /// <summary>media bucket key of master.m3u8 once transcoded (M7).</summary>
    public string? HlsPlaylistKey { get; set; }
    /// <summary>Comma-separated renditions, e.g. "360p,480p,720p" (set by VideoReady).</summary>
    public string? Qualities { get; set; }

    public AssetStatus Status { get; set; } = AssetStatus.AwaitingUpload;
    public string? RejectReason { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>Local read-model (lessonId → courseId, isPreview) fed by Catalog's
/// LessonPublished/LessonRetired events — the PRIMARY stream-authz source, so
/// playback survives Catalog downtime (hardened §2.2). MediaAssetId comes along
/// so the grant doesn't need Catalog either.</summary>
public class LessonStreamProjection
{
    public Guid LessonId { get; set; }
    public Guid CourseId { get; set; }
    /// <summary>The course's educator — a referenced VideoAsset must belong to them
    /// (Z2 defense-in-depth: Media refuses an asset owned by a different educator).</summary>
    public Guid CourseEducatorId { get; set; }
    public bool IsPreview { get; set; }
    public Guid? MediaAssetId { get; set; }
    public string? YouTubeVideoId { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}
