using System.Collections.Concurrent;
using MassTransit;
using MassTransit.Testing;
using Microsoft.Extensions.DependencyInjection;
using Nexora.Contracts;
using Nexora.TranscodeWorker.Consumers;
using Nexora.TranscodeWorker.Storage;
using Nexora.TranscodeWorker.Transcoding;

namespace Nexora.Tests.Transcode;

/// <summary>The worker's orchestration (plan §9): VideoUploaded → download →
/// transcode → upload → VideoReady, and the failure path → VideoTranscodeFailed.
/// Storage + ffmpeg are faked so the pipeline logic is tested without S3 or ffmpeg.</summary>
public class TranscodeWorkerTests
{
    private static async Task<ITestHarness> StartHarnessAsync(IWorkerStorage storage, ITranscoder transcoder)
    {
        var provider = new ServiceCollection()
            .AddSingleton(storage)
            .AddSingleton(transcoder)
            .AddMassTransitTestHarness(x => x.AddConsumer<VideoUploadedConsumer>())
            .AddLogging()
            .BuildServiceProvider(true);
        var harness = provider.GetRequiredService<ITestHarness>();
        await harness.Start();
        return harness;
    }

    [Fact]
    public async Task Valid_upload_transcodes_uploads_renditions_and_publishes_VideoReady()
    {
        var assetId = Guid.NewGuid();
        var storage = new FakeWorkerStorage();
        storage.QuarantineObjects[$"raw/{Guid.NewGuid()}/{assetId}/source.mp4"] = [];
        var key = storage.QuarantineObjects.Keys.First();
        var transcoder = new FakeTranscoder { Qualities = ["720p", "480p", "360p"] };

        var harness = await StartHarnessAsync(storage, transcoder);
        try
        {
            await harness.Bus.Publish(new VideoUploaded(assetId, key));

            Assert.True(await harness.Consumed.Any<VideoUploaded>());
            var ready = await harness.Published.SelectAsync<VideoReady>().FirstOrDefault();
            Assert.NotNull(ready);
            var msg = ready!.Context.Message;
            Assert.Equal(assetId, msg.AssetId);
            Assert.Equal($"hls/{assetId}/master.m3u8", msg.HlsPlaylistKey);
            Assert.Equal(["720p", "480p", "360p"], msg.Qualities);

            // Renditions were uploaded to the media bucket under hls/{assetId}/.
            Assert.Contains(storage.Uploaded, u => u.Bucket == "nexora-media" && u.KeyPrefix == $"hls/{assetId}");
            Assert.False(await harness.Published.Any<VideoTranscodeFailed>());
        }
        finally { await harness.Stop(); }
    }

    [Fact]
    public async Task Transcoder_failure_publishes_VideoTranscodeFailed_and_no_VideoReady()
    {
        var assetId = Guid.NewGuid();
        var storage = new FakeWorkerStorage();
        var key = $"raw/{Guid.NewGuid()}/{assetId}/source.mp4";
        storage.QuarantineObjects[key] = [];
        var transcoder = new FakeTranscoder { Throw = "ffmpeg exited 1: invalid data" };

        var harness = await StartHarnessAsync(storage, transcoder);
        try
        {
            await harness.Bus.Publish(new VideoUploaded(assetId, key));

            var failed = await harness.Published.SelectAsync<VideoTranscodeFailed>().FirstOrDefault();
            Assert.NotNull(failed);
            Assert.Equal(assetId, failed!.Context.Message.AssetId);
            Assert.Contains("ffmpeg", failed.Context.Message.Reason);
            Assert.False(await harness.Published.Any<VideoReady>());
        }
        finally { await harness.Stop(); }
    }

    [Fact]
    public async Task Transient_download_failure_propagates_for_retry_not_a_permanent_fail()
    {
        // A storage blip is TRANSIENT — it must NOT become a permanent VideoTranscodeFailed
        // (that would force a multi-GB re-upload). It propagates so MassTransit retries;
        // here (no retry configured in the harness) it faults, and crucially publishes
        // neither VideoReady nor VideoTranscodeFailed (review #1).
        var assetId = Guid.NewGuid();
        var storage = new FakeWorkerStorage { ThrowOnDownload = "quarantine object briefly unavailable" };
        var transcoder = new FakeTranscoder();

        var harness = await StartHarnessAsync(storage, transcoder);
        try
        {
            await harness.Bus.Publish(new VideoUploaded(assetId, "raw/x/y/source.mp4"));
            Assert.True(await harness.Consumed.Any<VideoUploaded>(x => x.Exception is not null)); // faulted
            Assert.False(await harness.Published.Any<VideoTranscodeFailed>());                     // NOT permanent
            Assert.False(await harness.Published.Any<VideoReady>());
        }
        finally { await harness.Stop(); }
    }
}

internal sealed class FakeWorkerStorage : IWorkerStorage
{
    public ConcurrentDictionary<string, byte[]> QuarantineObjects { get; } = new();
    public List<(string Bucket, string KeyPrefix)> Uploaded { get; } = [];
    public string? ThrowOnDownload { get; set; }

    public string QuarantineBucket => "nexora-quarantine";
    public string MediaBucket => "nexora-media";

    public Task DownloadAsync(string bucket, string key, string localPath, CancellationToken ct)
    {
        // Transient (storage) faults — propagate so the consumer retries, NOT a permanent fail.
        if (ThrowOnDownload is not null) throw new InvalidOperationException(ThrowOnDownload);
        if (!QuarantineObjects.ContainsKey(key)) throw new InvalidOperationException($"missing {key}");
        File.WriteAllBytes(localPath, [1, 2, 3]); // stand-in raw bytes for the transcoder
        return Task.CompletedTask;
    }

    public Task DeleteAsync(string bucket, string key, CancellationToken ct)
    {
        QuarantineObjects.TryRemove(key, out _);
        return Task.CompletedTask;
    }

    public Task UploadDirectoryAsync(string bucket, string keyPrefix, string localDir, CancellationToken ct)
    {
        Uploaded.Add((bucket, keyPrefix));
        return Task.CompletedTask;
    }
}

internal sealed class FakeTranscoder : ITranscoder
{
    public IReadOnlyList<string> Qualities { get; set; } = ["360p"];
    public string? Throw { get; set; }

    public Task<TranscodeResult> TranscodeAsync(string inputPath, string outputDir, CancellationToken ct)
    {
        if (Throw is not null) throw new TranscodeInputException(Throw); // deterministic input failure
        // Produce a plausible master.m3u8 so the upload step has something to send.
        File.WriteAllText(Path.Combine(outputDir, "master.m3u8"), "#EXTM3U\n");
        return Task.FromResult(new TranscodeResult(Qualities));
    }
}
