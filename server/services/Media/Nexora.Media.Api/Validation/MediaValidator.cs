using System.Diagnostics;
using System.Text.Json;

namespace Nexora.Media.Api.Validation;

public sealed record MediaValidationResult(bool IsValid, string? Reason, double? DurationSec);

/// <summary>Quarantine gate (C4): confirms the uploaded bytes are a real video of
/// an allowed codec/duration BEFORE VideoUploaded is emitted. Fails CLOSED —
/// including when ffprobe itself is unavailable.</summary>
public interface IMediaValidator
{
    Task<MediaValidationResult> ValidateAsync(Stream content, string fileName, CancellationToken ct);
}

public sealed class FfprobeMediaValidator(ILogger<FfprobeMediaValidator> logger) : IMediaValidator
{
    private static readonly string[] AllowedVideoCodecs = ["h264", "hevc", "vp9", "av1"];
    private const double MaxDurationSec = 4 * 60 * 60; // 4h hard cap

    // Bound concurrent validations (review #3): each spools the whole quarantine
    // object (up to 5 GB) to Media's local disk — Media is warm-tier and serves HLS,
    // so a burst of concurrent /complete calls could exhaust its disk/network. This
    // serialises the spool-heavy work to a small number in flight. (A future
    // improvement points ffprobe at a presigned GET URL to avoid the spool entirely.)
    private static readonly SemaphoreSlim Gate = new(2, 2);

    public async Task<MediaValidationResult> ValidateAsync(Stream content, string fileName, CancellationToken ct)
    {
        await Gate.WaitAsync(ct);
        // ffprobe needs a seekable file — spool the quarantine stream to temp.
        var tempPath = Path.Combine(Path.GetTempPath(), $"nexora-probe-{Guid.NewGuid():N}{Path.GetExtension(fileName)}");
        try
        {
            await using (var temp = File.Create(tempPath))
                await content.CopyToAsync(temp, ct);

            var psi = new ProcessStartInfo
            {
                FileName = "ffprobe",
                ArgumentList = { "-v", "error", "-print_format", "json", "-show_format", "-show_streams", tempPath },
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
            };

            using var process = Process.Start(psi);
            if (process is null)
                return new MediaValidationResult(false, "Validation unavailable (ffprobe did not start).", null);

            var stdout = await process.StandardOutput.ReadToEndAsync(ct);
            await process.WaitForExitAsync(ct);
            if (process.ExitCode != 0)
                return new MediaValidationResult(false, "Not a readable media file.", null);

            using var doc = JsonDocument.Parse(stdout);
            var streams = doc.RootElement.GetProperty("streams");
            var videoCodec = streams.EnumerateArray()
                .Where(s => s.GetProperty("codec_type").GetString() == "video")
                .Select(s => s.GetProperty("codec_name").GetString())
                .FirstOrDefault();

            if (videoCodec is null)
                return new MediaValidationResult(false, "File contains no video stream.", null);
            if (!AllowedVideoCodecs.Contains(videoCodec))
                return new MediaValidationResult(false, $"Video codec '{videoCodec}' is not allowed.", null);

            double? duration = null;
            if (doc.RootElement.TryGetProperty("format", out var format)
                && format.TryGetProperty("duration", out var d)
                && double.TryParse(d.GetString(), out var seconds))
                duration = seconds;

            if (duration > MaxDurationSec)
                return new MediaValidationResult(false, "Video exceeds the maximum duration (4h).", duration);

            return new MediaValidationResult(true, null, duration);
        }
        catch (System.ComponentModel.Win32Exception)
        {
            // ffprobe not installed — fail CLOSED with an actionable reason (see m6.md PENDING).
            logger.LogError("ffprobe is not on PATH — uploads cannot be validated on this machine");
            return new MediaValidationResult(false, "Validation unavailable on this host (ffprobe not installed).", null);
        }
        finally
        {
            try { File.Delete(tempPath); } catch { /* best effort */ }
            Gate.Release();
        }
    }
}
