using MassTransit;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Nexora.Catalog.Domain;
using Nexora.Catalog.Infrastructure;

namespace Nexora.Tests.Catalog;

/// <summary>Catalog service through the real pipeline, with Sqlite in-memory and
/// the header-driven Test auth scheme. FTS search isn't exercised here (Postgres-only)
/// — it's verified live; these tests target authorization + ownership behavior.</summary>
public class CatalogApiFactory : WebApplicationFactory<CatalogApiMarker>
{
    private readonly SqliteConnection _connection = new("DataSource=:memory:");

    /// <summary>Controls the asset-ownership check at lesson attach (M6 MED #1 fix).</summary>
    public FakeMediaClient Media { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing"); // skips AddNpgsqlDbContext + migrate/seed

        builder.ConfigureServices(services =>
        {
            _connection.Open();
            services.AddDbContext<CatalogDbContext>(o => o.UseSqlite(_connection));

            using var sp = services.BuildServiceProvider();
            using var scope = sp.CreateScope();
            scope.ServiceProvider.GetRequiredService<CatalogDbContext>().Database.EnsureCreated();
        });

        // Swap JWT for the header-driven Test scheme (real authz pipeline, no RS256).
        builder.ConfigureTestServices(services =>
        {
            // In-memory bus: satisfies IPublishEndpoint (LessonPublished/Retired, M6)
            // and records what the authoring endpoints publish.
            services.AddMassTransitTestHarness();

            // Fake Media client for the asset-ownership check at lesson attach.
            services.AddSingleton<Nexora.Catalog.Api.Clients.MediaClient>(Media);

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

    /// <summary>Insert a course directly (used to set up public-browse scenarios).</summary>
    public async Task<Course> SeedCourseAsync(Guid educatorId, string title, bool published, bool withLesson = true)
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CatalogDbContext>();
        var course = new Course
        {
            Id = Guid.NewGuid(),
            Slug = $"{title.ToLowerInvariant().Replace(' ', '-')}-{Guid.NewGuid():N}",
            Title = title,
            EducatorId = educatorId,
            EducatorDisplayName = "Seed Educator",
            Price = 499m,
            Currency = "INR",
            Level = CourseLevel.Beginner,
            IsPublished = published,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        if (withLesson)
            course.Sections.Add(new Section
            {
                Id = Guid.NewGuid(), CourseId = course.Id, Title = "S1", Order = 0,
                Lessons = [new Lesson { Id = Guid.NewGuid(), Title = "L1", Order = 0, DurationSec = 60, YouTubeVideoId = "abc" }],
            });
        db.Courses.Add(course);
        await db.SaveChangesAsync();
        return course;
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        _connection.Dispose();
    }
}

/// <summary>Fake Media internal client: tests register which asset belongs to whom.</summary>
public sealed class FakeMediaClient() : Nexora.Catalog.Api.Clients.MediaClient(new HttpClient())
{
    public Dictionary<Guid, Nexora.Contracts.MediaAssetInfo> Assets { get; } = [];

    public override Task<Nexora.Contracts.MediaAssetInfo?> GetAssetAsync(Guid assetId, CancellationToken ct) =>
        Task.FromResult(Assets.GetValueOrDefault(assetId));
}

/// <summary>Fluent helpers to attach the Test identity headers to a request.</summary>
public static class TestClientExtensions
{
    public static HttpClient AsUser(this HttpClient client, Guid sub, string? role = null, string? educatorStatus = null)
    {
        client.DefaultRequestHeaders.Remove("X-Test-Sub");
        client.DefaultRequestHeaders.Remove("X-Test-Role");
        client.DefaultRequestHeaders.Remove("X-Test-EducatorStatus");
        client.DefaultRequestHeaders.Add("X-Test-Sub", sub.ToString());
        if (role is not null) client.DefaultRequestHeaders.Add("X-Test-Role", role);
        if (educatorStatus is not null) client.DefaultRequestHeaders.Add("X-Test-EducatorStatus", educatorStatus);
        return client;
    }
}
