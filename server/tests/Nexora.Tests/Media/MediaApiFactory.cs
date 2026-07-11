using System.Collections.Concurrent;
using MassTransit;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Nexora.Contracts;
using Nexora.Media.Api.Clients;
using Nexora.Media.Api.Consumers;
using Nexora.Media.Api.Storage;
using Nexora.Media.Api.Validation;
using Nexora.Media.Infrastructure;
using Nexora.Tests.Catalog;

namespace Nexora.Tests.Media;

/// <summary>Media through the real pipeline: real authz chain, cookie service,
/// consumers; fakes at the seams (Learning/Catalog internal reads, object storage,
/// ffprobe). Named shared-cache Sqlite — consumers run on bus threads.</summary>
public class MediaApiFactory : WebApplicationFactory<MediaApiMarker>
{
    private readonly string _connectionString =
        $"DataSource=file:media-{Guid.NewGuid():N}?mode=memory&cache=shared";
    private SqliteConnection? _keepAlive;

    public FakeLearningClient Learning { get; } = new();
    public FakeCatalogStreamClient Catalog { get; } = new();
    public FakeObjectStorage Storage { get; } = new();
    public FakeMediaValidator Validator { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("Stream:CookieSecret", "test-stream-cookie-secret");

        builder.ConfigureServices(services =>
        {
            _keepAlive = new SqliteConnection(_connectionString);
            _keepAlive.Open();
            services.AddDbContext<MediaDbContext>(o => o.UseSqlite(_connectionString));

            using var sp = services.BuildServiceProvider();
            using var scope = sp.CreateScope();
            scope.ServiceProvider.GetRequiredService<MediaDbContext>().Database.EnsureCreated();
        });

        builder.ConfigureTestServices(services =>
        {
            services.AddMassTransitTestHarness(x =>
            {
                x.AddConsumer<LessonPublishedConsumer>();
                x.AddConsumer<LessonRetiredConsumer>();
                x.AddConsumer<UnenrolledStreamConsumer>();
                x.AddConsumer<VideoReadyConsumer>();
                x.AddConsumer<VideoTranscodeFailedConsumer>();
            });

            services.AddSingleton<LearningClient>(Learning);
            services.AddSingleton<CatalogStreamClient>(Catalog);
            services.AddSingleton<IObjectStorage>(Storage);
            services.AddSingleton<IMediaValidator>(Validator);

            services.Configure<AuthenticationOptions>(o =>
            {
                o.DefaultAuthenticateScheme = TestAuthHandler.Scheme;
                o.DefaultChallengeScheme = TestAuthHandler.Scheme;
                o.DefaultScheme = TestAuthHandler.Scheme;
            });
            services.AddAuthentication()
                .AddScheme<AuthenticationSchemeOptions, TestAuthHandler>(TestAuthHandler.Scheme, _ => { });
        });
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        _keepAlive?.Dispose();
    }
}

public sealed class FakeLearningClient() : LearningClient(new HttpClient())
{
    public ConcurrentDictionary<(Guid UserId, Guid CourseId), bool> Enrollments { get; } = new();
    public int Calls;

    public override Task<bool> IsEnrolledAsync(Guid userId, Guid courseId, CancellationToken ct)
    {
        Interlocked.Increment(ref Calls);
        return Task.FromResult(Enrollments.GetValueOrDefault((userId, courseId), false));
    }
}

public sealed class FakeCatalogStreamClient() : CatalogStreamClient(new HttpClient())
{
    public ConcurrentDictionary<Guid, LessonStreamFacts> Facts { get; } = new();
    public bool Down; // simulates Catalog outage

    public override Task<LessonStreamFacts?> GetStreamFactsAsync(Guid lessonId, CancellationToken ct) =>
        Down
            ? throw new HttpRequestException("catalog unreachable (simulated outage)")
            : Task.FromResult(Facts.GetValueOrDefault(lessonId));
}

public sealed class FakeObjectStorage : IObjectStorage
{
    public ConcurrentDictionary<(string Bucket, string Key), (byte[] Bytes, string ContentType)> Objects { get; } = new();

    public Task<string> PresignPutAsync(string bucket, string key, string contentType, TimeSpan expiry, CancellationToken ct) =>
        Task.FromResult($"https://fake-storage/{bucket}/{key}?sig=test");

    public Task<ObjectStat?> StatAsync(string bucket, string key, CancellationToken ct) =>
        Task.FromResult(Objects.TryGetValue((bucket, key), out var o)
            ? new ObjectStat(o.Bytes.LongLength, o.ContentType)
            : null);

    public Task<Stream?> GetAsync(string bucket, string key, CancellationToken ct) =>
        Task.FromResult<Stream?>(Objects.TryGetValue((bucket, key), out var o)
            ? new MemoryStream(o.Bytes)
            : null);

    public Task DeleteAsync(string bucket, string key, CancellationToken ct)
    {
        Objects.TryRemove((bucket, key), out _);
        return Task.CompletedTask;
    }

    public Task EnsureBucketsAsync(CancellationToken ct) => Task.CompletedTask;
}

public sealed class FakeMediaValidator : IMediaValidator
{
    public bool Accept { get; set; } = true;
    public string RejectReason { get; set; } = "Not a video (simulated).";

    public Task<MediaValidationResult> ValidateAsync(Stream content, string fileName, CancellationToken ct) =>
        Task.FromResult(Accept
            ? new MediaValidationResult(true, null, 120)
            : new MediaValidationResult(false, RejectReason, null));
}
