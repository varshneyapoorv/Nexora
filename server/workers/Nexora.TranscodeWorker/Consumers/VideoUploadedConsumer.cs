using MassTransit;
using Nexora.Contracts;
using Nexora.TranscodeWorker.Storage;
using Nexora.TranscodeWorker.Transcoding;

namespace Nexora.TranscodeWorker.Consumers;

/// <summary>The ephemeral pipeline (plan §9 / hardened §2.4): download the raw
/// upload from quarantine → FFmpeg HLS ladder → upload renditions to the private
/// media bucket → publish VideoReady. All work is per-message and every temp
/// artifact is deleted afterward — no idle compute (the cost lever, COST.md §2;
/// the process scales to zero on an empty queue in deploy).
///
/// At-least-once safe: re-delivery re-transcodes to the same keys and Media's
/// VideoReady consumer only flips a still-Validated asset — a duplicate is a no-op.
/// Any failure publishes VideoTranscodeFailed (Media marks the asset failed) and
/// ACKs, so a genuinely bad input isn't retried forever.</summary>
public sealed class VideoUploadedConsumer(
    IWorkerStorage storage,
    ITranscoder transcoder,
    ILogger<VideoUploadedConsumer> logger) : IConsumer<VideoUploaded>
{
    public async Task Consume(ConsumeContext<VideoUploaded> context)
    {
        var e = context.Message;
        var work = Path.Combine(Path.GetTempPath(), $"nexora-transcode-{e.AssetId:N}");
        var inputDir = Path.Combine(work, "in");
        var outputDir = Path.Combine(work, "out");
        Directory.CreateDirectory(inputDir);
        Directory.CreateDirectory(outputDir);
        var inputPath = Path.Combine(inputDir, "source" + Path.GetExtension(e.StorageKey));

        try
        {
            logger.LogInformation("Transcoding asset {AssetId} from {Key}", e.AssetId, e.StorageKey);

            await storage.DownloadAsync(storage.QuarantineBucket, e.StorageKey, inputPath, context.CancellationToken);

            var result = await transcoder.TranscodeAsync(inputPath, outputDir, context.CancellationToken);

            // Renditions land under hls/{assetId}/... — exactly where Media's
            // HlsController serves from and StreamController points master.m3u8.
            var keyPrefix = $"hls/{e.AssetId}";
            await storage.UploadDirectoryAsync(storage.MediaBucket, keyPrefix, outputDir, context.CancellationToken);

            await context.Publish(new VideoReady(e.AssetId, $"{keyPrefix}/master.m3u8", result.Qualities));

            // Raw source has served its purpose — delete it from quarantine so raw
            // uploads don't accumulate forever (review #9). Best-effort; a lifecycle
            // rule on the bucket is the backstop (DEPLOY.md).
            try { await storage.DeleteAsync(storage.QuarantineBucket, e.StorageKey, context.CancellationToken); }
            catch (Exception ex) { logger.LogWarning(ex, "Could not delete quarantine source {Key}", e.StorageKey); }

            logger.LogInformation("Asset {AssetId} ready: {Qualities}", e.AssetId, string.Join(",", result.Qualities));
        }
        catch (TranscodeInputException ex)
        {
            // DETERMINISTIC input failure (bad media, ffmpeg exit/kill/missing) — retrying
            // won't help, so fail the asset permanently and ACK (review #1).
            logger.LogError(ex, "Transcode permanently failed for asset {AssetId}", e.AssetId);
            await context.Publish(new VideoTranscodeFailed(e.AssetId, ex.Message));
        }
        // Everything else (storage download/upload, timeouts, transient faults) is
        // NOT caught → it propagates so MassTransit retries with backoff, instead of
        // permanently failing a multi-GB upload on a 30-second blip (review #1).
        finally
        {
            try { Directory.Delete(work, recursive: true); } catch { /* best-effort cleanup */ }
        }
    }
}
