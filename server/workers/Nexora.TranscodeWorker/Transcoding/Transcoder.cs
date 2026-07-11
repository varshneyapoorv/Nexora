using System.Diagnostics;
using System.Text;

namespace Nexora.TranscodeWorker.Transcoding;

/// <summary>One rung of the HLS ladder (plan §9).</summary>
public sealed record Rendition(string Name, int Height, int VideoBitrateK, int AudioBitrateK)
{
    public string Playlist => $"{Name}/index.m3u8";
}

public sealed record TranscodeResult(IReadOnlyList<string> Qualities);

/// <summary>Transcodes a local input into an HLS ladder under outputDir, writing
/// per-rendition playlists/segments plus a master.m3u8. Fake in tests so the
/// consumer's orchestration runs without ffmpeg installed.</summary>
public interface ITranscoder
{
    Task<TranscodeResult> TranscodeAsync(string inputPath, string outputDir, CancellationToken ct);
}

/// <summary>FFmpeg HLS ladder. Only renditions at/below the source height are
/// produced (never upscale). One ffmpeg pass per rung, then a hand-written
/// master.m3u8 referencing them by relative path (so every URL stays under the
/// signed-cookie path prefix). Fails LOUD — a non-zero exit or a missing ffmpeg
/// throws, which the consumer turns into VideoTranscodeFailed.</summary>
public sealed class FfmpegTranscoder(ILogger<FfmpegTranscoder> logger) : ITranscoder
{
    // Descending ladder; 1080p optional/off by default (plan §9 — cost).
    private static readonly Rendition[] Ladder =
    [
        new("720p", 720, 2800, 128),
        new("480p", 480, 1400, 128),
        new("360p", 360, 800, 96),
    ];

    private const int HlsSegmentSeconds = 6;
    // Hard watchdog (F3): a hung or maliciously-crafted input can't block the
    // instance's queue forever — the process is killed → VideoTranscodeFailed.
    private static readonly TimeSpan MaxTranscodeDuration = TimeSpan.FromHours(2);
    private static readonly TimeSpan MaxProbeDuration = TimeSpan.FromSeconds(30);

    public async Task<TranscodeResult> TranscodeAsync(string inputPath, string outputDir, CancellationToken ct)
    {
        var sourceHeight = await ProbeHeightAsync(inputPath, ct);
        // Keep rungs at or below the source; always keep at least the smallest.
        var rungs = Ladder.Where(r => r.Height <= sourceHeight).ToList();
        if (rungs.Count == 0) rungs.Add(Ladder[^1]);

        foreach (var r in rungs)
        {
            var dir = Path.Combine(outputDir, r.Name);
            Directory.CreateDirectory(dir);
            await RunFfmpegAsync(
            [
                "-y", "-i", inputPath,
                "-vf", $"scale=-2:{r.Height}",
                "-c:v", "libx264", "-profile:v", "main", "-preset", "veryfast",
                "-b:v", $"{r.VideoBitrateK}k", "-maxrate", $"{(int)(r.VideoBitrateK * 1.07)}k", "-bufsize", $"{r.VideoBitrateK * 2}k",
                "-c:a", "aac", "-b:a", $"{r.AudioBitrateK}k",
                "-hls_time", HlsSegmentSeconds.ToString(),
                "-hls_playlist_type", "vod",
                "-hls_segment_filename", Path.Combine(dir, "seg_%03d.ts"),
                Path.Combine(dir, "index.m3u8"),
            ], ct);
        }

        await File.WriteAllTextAsync(Path.Combine(outputDir, "master.m3u8"), BuildMaster(rungs), ct);
        return new TranscodeResult(rungs.Select(r => r.Name).ToList());
    }

    private static string BuildMaster(IReadOnlyList<Rendition> rungs)
    {
        var sb = new StringBuilder("#EXTM3U\n#EXT-X-VERSION:3\n");
        foreach (var r in rungs)
        {
            var bandwidth = (r.VideoBitrateK + r.AudioBitrateK) * 1000;
            var width = (int)Math.Round(r.Height * 16.0 / 9.0);
            sb.Append($"#EXT-X-STREAM-INF:BANDWIDTH={bandwidth},RESOLUTION={width}x{r.Height}\n");
            sb.Append($"{r.Playlist}\n");
        }
        return sb.ToString();
    }

    private async Task<int> ProbeHeightAsync(string inputPath, CancellationToken ct)
    {
        var (code, stdout, _) = await RunAsync("ffprobe",
            ["-v", "error", "-select_streams", "v:0", "-show_entries", "stream=height",
             "-of", "csv=p=0", inputPath], MaxProbeDuration, ct);
        if (code == 0 && int.TryParse(stdout.Trim(), out var h)) return h;
        logger.LogWarning("ffprobe couldn't read height (exit {Code}); assuming 720p", code); // F4
        return 720;
    }

    private async Task RunFfmpegAsync(string[] args, CancellationToken ct)
    {
        var (code, _, stderr) = await RunAsync("ffmpeg", args, MaxTranscodeDuration, ct);
        if (code != 0)
            throw new TranscodeInputException($"ffmpeg exited {code}: {Tail(stderr)}");
    }

    private async Task<(int Code, string Stdout, string Stderr)> RunAsync(
        string exe, string[] args, TimeSpan timeout, CancellationToken ct)
    {
        var psi = new ProcessStartInfo { FileName = exe, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (var a in args) psi.ArgumentList.Add(a);

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(timeout);

        Process? proc = null;
        try
        {
            proc = Process.Start(psi) ?? throw new TranscodeInputException($"{exe} did not start.");
            var stdout = await proc.StandardOutput.ReadToEndAsync(timeoutCts.Token);
            var stderr = await proc.StandardError.ReadToEndAsync(timeoutCts.Token);
            await proc.WaitForExitAsync(timeoutCts.Token);
            return (proc.ExitCode, stdout, stderr);
        }
        catch (OperationCanceledException) when (timeoutCts.IsCancellationRequested && !ct.IsCancellationRequested)
        {
            // Watchdog fired (F3): kill THIS runaway process → VideoTranscodeFailed.
            TryKill(proc);
            throw new TranscodeInputException($"{exe} exceeded the {timeout.TotalMinutes:0}-minute limit and was killed.");
        }
        catch (System.ComponentModel.Win32Exception)
        {
            // Fails closed — becomes VideoTranscodeFailed (see m7.md PENDING: install ffmpeg).
            logger.LogError("{Exe} is not on PATH — cannot transcode on this host", exe);
            throw new TranscodeInputException($"{exe} is not installed on this host.");
        }
        finally
        {
            proc?.Dispose();
        }
    }

    private static void TryKill(Process? p)
    {
        try { p?.Kill(entireProcessTree: true); } catch { /* already exited */ }
    }

    private static string Tail(string s) => s.Length <= 400 ? s : s[^400..];
}
