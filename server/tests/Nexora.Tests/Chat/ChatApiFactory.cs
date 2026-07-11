using MassTransit;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Nexora.Chat.Domain;
using Nexora.Chat.Infrastructure;
using Nexora.Tests.Catalog;

namespace Nexora.Tests.Chat;

/// <summary>Chat through the real pipeline: Sqlite (named shared-cache — consumers
/// run on bus threads), header-driven Test auth, MassTransit test harness.
/// SignalR/Redis are not needed for the authz tests — those exercise the REST send
/// path + the authorizer, which is the same code the hub calls.</summary>
public class ChatApiFactory : WebApplicationFactory<ChatApiMarker>
{
    private readonly string _cs = $"DataSource=file:chat-{Guid.NewGuid():N}?mode=memory&cache=shared";
    private SqliteConnection? _keepAlive;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.ConfigureServices(services =>
        {
            _keepAlive = new SqliteConnection(_cs);
            _keepAlive.Open();
            services.AddDbContext<ChatDbContext>(o => o.UseSqlite(_cs));
            using var sp = services.BuildServiceProvider();
            using var scope = sp.CreateScope();
            scope.ServiceProvider.GetRequiredService<ChatDbContext>().Database.EnsureCreated();
        });
        builder.ConfigureTestServices(services =>
        {
            services.AddMassTransitTestHarness(x =>
            {
                x.AddConsumer<Nexora.Chat.Api.Consumers.EnrollmentCreatedConsumer>();
                x.AddConsumer<Nexora.Chat.Api.Consumers.UnenrolledChatConsumer>();
            });
            services.Configure<AuthenticationOptions>(o =>
            {
                o.DefaultAuthenticateScheme = TestAuthHandler.Scheme;
                o.DefaultChallengeScheme = TestAuthHandler.Scheme;
                o.DefaultScheme = TestAuthHandler.Scheme;
            });
            services.AddAuthentication().AddScheme<AuthenticationSchemeOptions, TestAuthHandler>(TestAuthHandler.Scheme, _ => { });
        });
    }

    /// <summary>Seed an enrollment read-model row directly (stands in for the event).</summary>
    public async Task EnrollAsync(Guid userId, Guid courseId, Guid educatorId)
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ChatDbContext>();
        db.EnrollmentProjections.Add(new EnrollmentProjection
        {
            Id = Guid.NewGuid(), UserId = userId, CourseId = courseId, EducatorId = educatorId,
            UpdatedAt = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync();
    }

    public async Task UnenrollAsync(Guid userId, Guid courseId)
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ChatDbContext>();
        await db.EnrollmentProjections.Where(e => e.UserId == userId && e.CourseId == courseId).ExecuteDeleteAsync();
    }

    public async Task SetDndAsync(Guid userId, bool enabled)
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ChatDbContext>();
        db.UserSettings.Add(new UserSettings { UserId = userId, DndEnabled = enabled });
        await db.SaveChangesAsync();
    }

    /// <summary>Run one reconcile pass against a supplied "Learning truth" set.</summary>
    public async Task<(int Added, int Removed)> ReconcileAsync(
        IReadOnlyList<Nexora.Contracts.EnrollmentSnapshotItem> truth)
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ChatDbContext>();
        return await Nexora.Chat.Api.Services.EnrollmentReconciler.ReconcileAsync(db, truth, default);
    }

    public async Task<bool> HasProjectionAsync(Guid userId, Guid courseId)
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ChatDbContext>();
        return await db.EnrollmentProjections.AsNoTracking().AnyAsync(e => e.UserId == userId && e.CourseId == courseId);
    }

    public async Task<Guid?> ProjectionEducatorAsync(Guid userId, Guid courseId)
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ChatDbContext>();
        var row = await db.EnrollmentProjections.AsNoTracking()
            .SingleOrDefaultAsync(e => e.UserId == userId && e.CourseId == courseId);
        return row?.EducatorId;
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        _keepAlive?.Dispose();
    }
}
