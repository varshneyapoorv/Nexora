using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using FluentValidation;
using MassTransit;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Nexora.Contracts;
using Nexora.Media.Api.Storage;
using Nexora.Media.Api.Validation;
using Nexora.Media.Domain;
using Nexora.Media.Infrastructure;

namespace Nexora.Media.Api.Controllers;

public sealed record CreateUploadRequest(string FileName, string ContentType, long SizeBytes);

public sealed class CreateUploadRequestValidator : AbstractValidator<CreateUploadRequest>
{
    public static readonly string[] AllowedContentTypes =
        ["video/mp4", "video/quicktime", "video/x-matroska", "video/webm"];
    public const long MaxBytes = 5_000_000_000; // 5 GB hard cap (C4)

    public CreateUploadRequestValidator()
    {
        RuleFor(x => x.FileName).NotEmpty().MaximumLength(300)
            .Must(f => !f.Contains("..") && !f.Contains('/') && !f.Contains('\\'))
            .WithMessage("File name must not contain path separators.");
        RuleFor(x => x.ContentType).Must(AllowedContentTypes.Contains)
            .WithMessage($"Content type must be one of: {string.Join(", ", AllowedContentTypes)}.");
        RuleFor(x => x.SizeBytes).GreaterThan(0).LessThanOrEqualTo(MaxBytes);
    }
}

public sealed record CreateUploadResponse(Guid AssetId, string UploadUrl, DateTimeOffset ExpiresAt);

public sealed record AssetStatusResponse(Guid AssetId, string Status, string? RejectReason, string? Qualities);

/// <summary>Educator upload pipeline (hardened §2.4 / C4): presign constrained to
/// content-type + owner key prefix → quarantine bucket → ffprobe validation →
/// only then VideoUploaded (via outbox) → M7 transcode.</summary>
[ApiController]
[Route("api/media/uploads")]
[Authorize(Roles = "Educator,Admin")]
public class UploadsController(
    MediaDbContext db,
    IObjectStorage storage,
    IMediaValidator validator,
    IPublishEndpoint publish,
    IOptions<StorageOptions> storageOptions,
    ILogger<UploadsController> logger) : ControllerBase
{
    private static readonly TimeSpan PresignExpiry = TimeSpan.FromMinutes(15);

    // POST /api/media/uploads — returns a presigned PUT into quarantine
    [HttpPost]
    public async Task<ActionResult<CreateUploadResponse>> Create(CreateUploadRequest request, CancellationToken ct)
    {
        var educatorId = GetUserId();
        if (educatorId == Guid.Empty) return Forbid();

        var asset = new VideoAsset
        {
            Id = Guid.NewGuid(),
            EducatorId = educatorId,
            OriginalFileName = request.FileName,
            ContentType = request.ContentType,
            DeclaredSizeBytes = request.SizeBytes,
            Status = AssetStatus.AwaitingUpload,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        // Owner-scoped key prefix: educator A can never address educator B's objects (C4).
        asset.QuarantineKey = $"raw/{educatorId}/{asset.Id}/{request.FileName}";

        var url = await storage.PresignPutAsync(
            storageOptions.Value.QuarantineBucket, asset.QuarantineKey,
            request.ContentType, PresignExpiry, ct);

        db.Assets.Add(asset);
        await db.SaveChangesAsync(ct);

        return new CreateUploadResponse(asset.Id, url, DateTimeOffset.UtcNow.Add(PresignExpiry));
    }

    // POST /api/media/uploads/{assetId}/complete — quarantine gate: stat + ffprobe
    [HttpPost("{assetId:guid}/complete")]
    public async Task<ActionResult<AssetStatusResponse>> Complete(Guid assetId, CancellationToken ct)
    {
        var educatorId = GetUserId();
        if (educatorId == Guid.Empty) return Forbid();

        // Ownership: not-owned → 404, no oracle (same rule as Catalog Z2).
        var asset = await db.Assets.SingleOrDefaultAsync(
            a => a.Id == assetId && a.EducatorId == educatorId, ct);
        if (asset is null) return NotFound();

        if (asset.Status is AssetStatus.Validated or AssetStatus.Ready)
            return ToStatus(asset); // idempotent re-complete
        if (asset.Status == AssetStatus.Rejected)
            return ToStatus(asset);

        var stat = await storage.StatAsync(storageOptions.Value.QuarantineBucket, asset.QuarantineKey, ct);
        if (stat is null)
            return Conflict(new ProblemDetails { Title = "No uploaded file found for this asset." });

        // The size cap a presigned PUT can't enforce is enforced HERE, before
        // anything reads the bytes (C4).
        if (stat.SizeBytes > CreateUploadRequestValidator.MaxBytes)
        {
            asset.Status = AssetStatus.Rejected;
            asset.RejectReason = "File exceeds the maximum size.";
            asset.UpdatedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync(ct);
            await DeleteQuarantineAsync(asset, ct); // review #9 — don't retain rejected uploads
            return ToStatus(asset);
        }

        asset.Status = AssetStatus.Quarantined;

        await using var content = await storage.GetAsync(storageOptions.Value.QuarantineBucket, asset.QuarantineKey, ct);
        if (content is null)
            return Conflict(new ProblemDetails { Title = "No uploaded file found for this asset." });

        var result = await validator.ValidateAsync(content, asset.OriginalFileName, ct);
        if (!result.IsValid)
        {
            asset.Status = AssetStatus.Rejected;
            asset.RejectReason = result.Reason;
            asset.UpdatedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync(ct);
            await DeleteQuarantineAsync(asset, ct); // review #9 — don't retain rejected uploads
            logger.LogWarning("Asset {AssetId} rejected in quarantine: {Reason}", asset.Id, result.Reason);
            return ToStatus(asset);
        }

        asset.Status = AssetStatus.Validated;
        asset.UpdatedAt = DateTimeOffset.UtcNow;

        // Outbox: the event commits WITH the status change — the M7 worker picks it up.
        await publish.Publish(new VideoUploaded(asset.Id, asset.QuarantineKey), ct);
        await db.SaveChangesAsync(ct);

        return ToStatus(asset);
    }

    // GET /api/media/uploads/{assetId} — status poll (own assets only)
    [HttpGet("{assetId:guid}")]
    public async Task<ActionResult<AssetStatusResponse>> Status(Guid assetId, CancellationToken ct)
    {
        var educatorId = GetUserId();
        if (educatorId == Guid.Empty) return Forbid();

        var asset = await db.Assets.AsNoTracking().SingleOrDefaultAsync(
            a => a.Id == assetId && a.EducatorId == educatorId, ct);
        return asset is null ? NotFound() : ToStatus(asset);
    }

    // Best-effort: a rejected raw upload has no further use — remove it from quarantine
    // so unvetted bytes don't linger (review #9). A bucket lifecycle rule is the backstop.
    private async Task DeleteQuarantineAsync(VideoAsset asset, CancellationToken ct)
    {
        try { await storage.DeleteAsync(storageOptions.Value.QuarantineBucket, asset.QuarantineKey, ct); }
        catch (Exception ex) { logger.LogWarning(ex, "Could not delete rejected quarantine object {Key}", asset.QuarantineKey); }
    }

    private static AssetStatusResponse ToStatus(VideoAsset a) =>
        new(a.Id, a.Status.ToString(), a.RejectReason, a.Qualities);

    private Guid GetUserId()
    {
        var sub = User.FindFirstValue(JwtRegisteredClaimNames.Sub)
                  ?? User.FindFirstValue(ClaimTypes.NameIdentifier);
        return Guid.TryParse(sub, out var id) ? id : Guid.Empty;
    }
}
