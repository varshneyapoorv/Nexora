using Amazon.S3;
using Amazon.S3.Model;

namespace Nexora.Media.Api.Storage;

/// <summary>Bound from config ("Storage"). Dev: the Aspire MinIO container.
/// Deploy: Cloudflare R2 (S3-compatible) — same code, different endpoint/keys.</summary>
public sealed class StorageOptions
{
    public const string SectionName = "Storage";

    public string Endpoint { get; set; } = "";
    public string AccessKey { get; set; } = "";
    public string SecretKey { get; set; } = "";
    /// <summary>Raw uploads land here; NOTHING is served from it (C4 quarantine).</summary>
    public string QuarantineBucket { get; set; } = "nexora-quarantine";
    /// <summary>PRIVATE bucket holding HLS renditions; served only via signed-cookie checks (C1).</summary>
    public string MediaBucket { get; set; } = "nexora-media";
}

public sealed record ObjectStat(long SizeBytes, string ContentType);

/// <summary>The storage seam: S3 API in production paths, fake in tests.</summary>
public interface IObjectStorage
{
    /// <summary>Presigned PUT constrained to content-type; expiry ≤15 min (C4).
    /// S3 presigned PUTs can't cap size server-side — the size cap is enforced
    /// at complete-time via StatAsync before anything leaves quarantine.</summary>
    Task<string> PresignPutAsync(string bucket, string key, string contentType, TimeSpan expiry, CancellationToken ct);

    Task<ObjectStat?> StatAsync(string bucket, string key, CancellationToken ct);

    Task<Stream?> GetAsync(string bucket, string key, CancellationToken ct);

    /// <summary>Deletes one object — quarantine cleanup for a rejected upload (review #9).</summary>
    Task DeleteAsync(string bucket, string key, CancellationToken ct);

    Task EnsureBucketsAsync(CancellationToken ct);
}

public sealed class S3ObjectStorage : IObjectStorage, IDisposable
{
    private readonly AmazonS3Client _s3;
    private readonly StorageOptions _options;

    public S3ObjectStorage(Microsoft.Extensions.Options.IOptions<StorageOptions> options)
    {
        _options = options.Value;
        _s3 = new AmazonS3Client(_options.AccessKey, _options.SecretKey, new AmazonS3Config
        {
            ServiceURL = _options.Endpoint,
            ForcePathStyle = true, // MinIO + R2 both use path-style
        });
    }

    public async Task<string> PresignPutAsync(string bucket, string key, string contentType, TimeSpan expiry, CancellationToken ct)
    {
        var request = new GetPreSignedUrlRequest
        {
            BucketName = bucket,
            Key = key,
            Verb = HttpVerb.PUT,
            Expires = DateTime.UtcNow.Add(expiry),
            ContentType = contentType, // signed in — a different type breaks the signature
        };
        return await _s3.GetPreSignedURLAsync(request);
    }

    public async Task<ObjectStat?> StatAsync(string bucket, string key, CancellationToken ct)
    {
        try
        {
            var meta = await _s3.GetObjectMetadataAsync(bucket, key, ct);
            return new ObjectStat(meta.ContentLength, meta.Headers.ContentType ?? "");
        }
        catch (AmazonS3Exception ex) when (ex.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            return null;
        }
    }

    public async Task<Stream?> GetAsync(string bucket, string key, CancellationToken ct)
    {
        try
        {
            var res = await _s3.GetObjectAsync(bucket, key, ct);
            return res.ResponseStream;
        }
        catch (AmazonS3Exception ex) when (ex.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            return null;
        }
    }

    public async Task DeleteAsync(string bucket, string key, CancellationToken ct) =>
        await _s3.DeleteObjectAsync(bucket, key, ct);

    public async Task EnsureBucketsAsync(CancellationToken ct)
    {
        foreach (var bucket in new[] { _options.QuarantineBucket, _options.MediaBucket })
        {
            try
            {
                await _s3.PutBucketAsync(bucket, ct);
            }
            catch (AmazonS3Exception ex) when (
                ex.ErrorCode is "BucketAlreadyOwnedByYou" or "BucketAlreadyExists")
            {
                // fine — idempotent create
            }
        }
    }

    public void Dispose() => _s3.Dispose();
}
