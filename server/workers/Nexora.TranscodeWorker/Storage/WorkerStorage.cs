using Amazon.S3;
using Amazon.S3.Model;
using Amazon.S3.Transfer;
using Microsoft.Extensions.Options;

namespace Nexora.TranscodeWorker.Storage;

/// <summary>Bound from config ("Storage") — same shape as Media's, so dev (MinIO)
/// and deploy (R2) share one configuration. The worker reads raw uploads from the
/// quarantine bucket and writes HLS renditions to the private media bucket.</summary>
public sealed class StorageOptions
{
    public const string SectionName = "Storage";
    public string Endpoint { get; set; } = "";
    public string AccessKey { get; set; } = "";
    public string SecretKey { get; set; } = "";
    public string QuarantineBucket { get; set; } = "nexora-quarantine";
    public string MediaBucket { get; set; } = "nexora-media";
}

/// <summary>Storage seam for the worker: download one raw object, upload a whole
/// rendition directory. Fake in tests so the consumer runs without S3/MinIO.</summary>
public interface IWorkerStorage
{
    Task DownloadAsync(string bucket, string key, string localPath, CancellationToken ct);
    /// <summary>Uploads every file under localDir to {keyPrefix}/{relative-path}.</summary>
    Task UploadDirectoryAsync(string bucket, string keyPrefix, string localDir, CancellationToken ct);
    /// <summary>Deletes one object (quarantine cleanup after a successful transcode, review #9).</summary>
    Task DeleteAsync(string bucket, string key, CancellationToken ct);
    string QuarantineBucket { get; }
    string MediaBucket { get; }
}

public sealed class S3WorkerStorage : IWorkerStorage, IDisposable
{
    private readonly AmazonS3Client _s3;
    private readonly StorageOptions _options;

    public S3WorkerStorage(IOptions<StorageOptions> options)
    {
        _options = options.Value;
        _s3 = new AmazonS3Client(_options.AccessKey, _options.SecretKey, new AmazonS3Config
        {
            ServiceURL = _options.Endpoint,
            ForcePathStyle = true, // MinIO + R2
        });
    }

    public string QuarantineBucket => _options.QuarantineBucket;
    public string MediaBucket => _options.MediaBucket;

    public async Task DownloadAsync(string bucket, string key, string localPath, CancellationToken ct)
    {
        using var transfer = new TransferUtility(_s3);
        await transfer.DownloadAsync(localPath, bucket, key, ct);
    }

    public async Task DeleteAsync(string bucket, string key, CancellationToken ct) =>
        await _s3.DeleteObjectAsync(bucket, key, ct);

    public async Task UploadDirectoryAsync(string bucket, string keyPrefix, string localDir, CancellationToken ct)
    {
        foreach (var file in Directory.EnumerateFiles(localDir, "*", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(localDir, file).Replace('\\', '/');
            await _s3.PutObjectAsync(new PutObjectRequest
            {
                BucketName = bucket,
                Key = $"{keyPrefix}/{relative}",
                FilePath = file,
                ContentType = ContentTypeFor(Path.GetExtension(file)),
                CannedACL = S3CannedACL.Private, // defense-in-depth: never public, even if the bucket default changes (C1)
                DisablePayloadSigning = true,    // R2/MinIO streaming-payload compatibility
            }, ct);
        }
    }

    private static string ContentTypeFor(string ext) => ext.ToLowerInvariant() switch
    {
        ".m3u8" => "application/vnd.apple.mpegurl",
        ".ts" => "video/mp2t",
        _ => "application/octet-stream",
    };

    public void Dispose() => _s3.Dispose();
}
