namespace Nexora.Catalog.Domain;

/// <summary>
/// A lesson references its video either as a YouTube id (most seed courses) or a
/// Media asset id (the one self-transcoded HLS course, wired in M6/M7). Exactly
/// one is set. IsPreview short-circuits the stream-authz chain (plan.md §9/§4).
/// </summary>
public class Lesson
{
    public Guid Id { get; set; }
    public Guid SectionId { get; set; }
    public string Title { get; set; } = null!;
    public int Order { get; set; }
    public int DurationSec { get; set; }

    /// <summary>Publicly streamable without enrollment (preview).</summary>
    public bool IsPreview { get; set; }

    /// <summary>Set for YouTube-embedded lessons.</summary>
    public string? YouTubeVideoId { get; set; }

    /// <summary>Set for self-hosted HLS lessons (Media service asset).</summary>
    public Guid? MediaAssetId { get; set; }
}
