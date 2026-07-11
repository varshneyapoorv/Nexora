using System.Net;
using System.Net.Http.Json;
using MassTransit;
using MassTransit.Testing;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Nexora.Contracts;
using Nexora.Learning.Api.Consumers;
using Nexora.Learning.Infrastructure;
using Nexora.Tests.Catalog;

namespace Nexora.Tests.Learning;

public class LearningApiFactory : WebApplicationFactory<LearningApiMarker>
{
    // Consumers run on bus threads CONCURRENTLY with the test thread — a single
    // shared SqliteConnection throws "database is locked" on parallel use. A named
    // shared-cache in-memory DB gives every DbContext its own connection to the
    // same database; the keep-alive connection pins the DB for the fixture's life.
    private readonly string _connectionString =
        $"DataSource=file:learning-{Guid.NewGuid():N}?mode=memory&cache=shared";
    private SqliteConnection? _keepAlive;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");

        builder.ConfigureServices(services =>
        {
            _keepAlive = new SqliteConnection(_connectionString);
            _keepAlive.Open();
            services.AddDbContext<LearningDbContext>(o => o.UseSqlite(_connectionString));

            using var sp = services.BuildServiceProvider();
            using var scope = sp.CreateScope();
            scope.ServiceProvider.GetRequiredService<LearningDbContext>().Database.EnsureCreated();
        });

        builder.ConfigureTestServices(services =>
        {
            // Real consumers on an in-memory bus — the actual §1.6 code path.
            services.AddMassTransitTestHarness(x =>
            {
                x.AddConsumer<PaymentVerifiedConsumer>();
                x.AddConsumer<UnenrolledConsumer>();
            });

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

/// <summary>§1.6: PaymentVerified → exactly one enrollment (idempotent on OrderId);
/// Unenrolled → revoked; /enrollments/me gated by auth.</summary>
public class LearningTests(LearningApiFactory factory) : IClassFixture<LearningApiFactory>
{
    private static PaymentVerified NewPayment(Guid? userId = null) => new(
        userId ?? Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
        499m, "INR", "Test Course");

    [Fact]
    public async Task Duplicate_PaymentVerified_creates_exactly_one_enrollment()
    {
        var harness = factory.Services.GetRequiredService<ITestHarness>();
        var evt = NewPayment();

        await harness.Bus.Publish(evt);
        await harness.Bus.Publish(evt); // at-least-once duplicate (same OrderId)

        // Deterministically wait for the OUTCOME (the committed enrollment row) rather
        // than snapshotting the consumed stream, which is empty on a cold run and was
        // the source of the flake (review #10). The dedup invariant is "exactly one
        // enrollment + one event despite two publishes" — the second delivery can only
        // ever drop (never publish a second event), so these single-asserts are stable.
        await WaitForEnrollmentAsync(evt.OrderId);

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<LearningDbContext>();
        var enrollment = Assert.Single(await db.Enrollments.Where(e => e.OrderId == evt.OrderId).ToListAsync());
        Assert.Equal(evt.UserId, enrollment.UserId);
        Assert.Equal("Test Course", enrollment.CourseTitleSnapshot);

        // Exactly one EnrollmentCreated despite the duplicate delivery.
        var published = await harness.Published.SelectAsync<EnrollmentCreated>(
            x => x.Context.Message.UserId == evt.UserId && x.Context.Message.CourseId == evt.CourseId).ToListAsync();
        Assert.Single(published);
    }

    [Fact]
    public async Task Double_buy_with_a_different_order_id_is_dropped_not_poisoned()
    {
        var harness = factory.Services.GetRequiredService<ITestHarness>();
        var first = NewPayment();
        // Same user+course, DIFFERENT order (the two-tabs double-charge shape).
        var second = first with { OrderId = Guid.NewGuid() };

        await harness.Bus.Publish(first);
        await WaitForEnrollmentAsync(first.OrderId);
        await harness.Bus.Publish(second);
        await harness.Consumed.SelectAsync<PaymentVerified>(
            x => x.Context.Message.OrderId == second.OrderId).Any();

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<LearningDbContext>();
        // Exactly one enrollment; the duplicate was acked and dropped (no retry loop).
        Assert.Single(await db.Enrollments
            .Where(e => e.UserId == first.UserId && e.CourseId == first.CourseId).ToListAsync());
        Assert.False(await db.Enrollments.AnyAsync(e => e.OrderId == second.OrderId));
    }

    [Fact]
    public async Task Unenrolled_removes_the_enrollment()
    {
        var harness = factory.Services.GetRequiredService<ITestHarness>();
        var evt = NewPayment();

        await harness.Bus.Publish(evt);
        await harness.Consumed.SelectAsync<PaymentVerified>(
            x => x.Context.Message.OrderId == evt.OrderId).Any();
        // The enrollment must be COMMITTED before Unenrolled goes out, or the
        // delete no-ops on rows that don't exist yet (Consumed can race SaveChanges).
        await WaitForEnrollmentAsync(evt.OrderId);

        await harness.Bus.Publish(new Unenrolled(evt.UserId, evt.CourseId, evt.OrderId));
        await harness.Consumed.SelectAsync<Unenrolled>(
            x => x.Context.Message.OrderId == evt.OrderId).Any();

        // The Consumed signal can race the consumer's commit by a few ms — poll
        // briefly instead of asserting a single snapshot (deterministic outcome,
        // bounded wait; still fails loudly if the delete never happens).
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<LearningDbContext>();
        var removed = false;
        for (var i = 0; i < 50 && !removed; i++)
        {
            removed = !await db.Enrollments.AsNoTracking().AnyAsync(e => e.OrderId == evt.OrderId);
            if (!removed) await Task.Delay(50);
        }
        Assert.True(removed, "enrollment should be removed after Unenrolled is consumed");
    }

    [Fact]
    public async Task Enrollments_me_requires_auth_and_returns_only_my_courses()
    {
        var harness = factory.Services.GetRequiredService<ITestHarness>();
        var mine = NewPayment();
        var someoneElses = NewPayment();
        await harness.Bus.Publish(mine);
        await harness.Bus.Publish(someoneElses);
        await WaitForEnrollmentAsync(mine.OrderId);
        await WaitForEnrollmentAsync(someoneElses.OrderId);

        var anonymous = await factory.CreateClient().GetAsync("/api/learning/enrollments/me");
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);

        var client = factory.CreateClient().AsUser(mine.UserId, role: "Student");
        var list = await client.GetFromJsonAsync<List<EnrollmentDto>>("/api/learning/enrollments/me");
        var entry = Assert.Single(list!);
        Assert.Equal(mine.CourseId, entry.CourseId);

        var status = await client.GetFromJsonAsync<StatusDto>($"/api/learning/enrollments/me/{mine.CourseId}");
        Assert.True(status!.Enrolled);
        var notEnrolled = await client.GetFromJsonAsync<StatusDto>($"/api/learning/enrollments/me/{someoneElses.CourseId}");
        Assert.False(notEnrolled!.Enrolled);
    }

    private async Task WaitForEnrollmentAsync(Guid orderId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<LearningDbContext>();
        for (var i = 0; i < 50; i++)
        {
            if (await db.Enrollments.AsNoTracking().AnyAsync(e => e.OrderId == orderId)) return;
            await Task.Delay(50);
        }
        Assert.Fail("enrollment was never created for the published PaymentVerified");
    }

    private record EnrollmentDto(Guid CourseId, string CourseTitle, DateTimeOffset EnrolledAt);
    private record StatusDto(bool Enrolled);
}
