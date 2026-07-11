using System.Net;
using System.Net.Http.Json;
using MassTransit.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Nexora.Contracts;
using Nexora.Learning.Api.Progress;
using Nexora.Learning.Infrastructure;
using Nexora.Tests.Catalog;

namespace Nexora.Tests.Learning;

/// <summary>Plan-§9 progress path: enrollment-gated writes, buffer overlay on
/// reads, periodic flush persistence.</summary>
public class ProgressTests(LearningApiFactory factory) : IClassFixture<LearningApiFactory>
{
    private record ProgressDto(Guid LessonId, int PositionSec, bool Completed, DateTimeOffset UpdatedAt);

    private async Task<(Guid UserId, Guid CourseId)> EnrollAsync()
    {
        var evt = new PaymentVerified(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
            Guid.NewGuid(), 499m, "INR", "Progress Course");
        var harness = factory.Services.GetRequiredService<ITestHarness>();
        await harness.Bus.Publish(evt);

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<LearningDbContext>();
        for (var i = 0; i < 50; i++)
        {
            if (await db.Enrollments.AsNoTracking().AnyAsync(e => e.OrderId == evt.OrderId))
                return (evt.UserId, evt.CourseId);
            await Task.Delay(50);
        }
        throw new InvalidOperationException("enrollment never created");
    }

    [Fact]
    public async Task Progress_write_requires_enrollment()
    {
        var stranger = factory.CreateClient().AsUser(Guid.NewGuid(), role: "Student");
        var res = await stranger.PutAsJsonAsync("/api/learning/progress",
            new { courseId = Guid.NewGuid(), lessonId = Guid.NewGuid(), positionSec = 30, completed = false });
        Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
    }

    [Fact]
    public async Task Buffered_progress_is_readable_before_flush_and_persisted_by_it()
    {
        var (userId, courseId) = await EnrollAsync();
        var lessonId = Guid.NewGuid();
        var client = factory.CreateClient().AsUser(userId, role: "Student");

        // Write lands in the buffer (NOT the DB — plan §9).
        (await client.PutAsJsonAsync("/api/learning/progress",
            new { courseId, lessonId, positionSec = 95, completed = false })).EnsureSuccessStatusCode();

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<LearningDbContext>();
            Assert.False(await db.LessonProgress.AnyAsync(p => p.LessonId == lessonId)); // not flushed yet
        }

        // But the read path overlays the buffer — the player sees it immediately.
        var beforeFlush = await client.GetFromJsonAsync<List<ProgressDto>>($"/api/learning/progress/{courseId}");
        var pending = Assert.Single(beforeFlush!);
        Assert.Equal(95, pending.PositionSec);

        // Drive one flush pass deterministically.
        using (var scope = factory.Services.CreateScope())
        {
            var buffer = scope.ServiceProvider.GetRequiredService<IProgressBuffer>();
            var db = scope.ServiceProvider.GetRequiredService<LearningDbContext>();
            await ProgressFlushService.FlushOnceAsync(buffer, db, CancellationToken.None);
            var row = await db.LessonProgress.SingleAsync(p => p.UserId == userId && p.LessonId == lessonId);
            Assert.Equal(95, row.PositionSec);
        }

        // Still readable after the flush (now from the DB).
        var afterFlush = await client.GetFromJsonAsync<List<ProgressDto>>($"/api/learning/progress/{courseId}");
        Assert.Equal(95, Assert.Single(afterFlush!).PositionSec);
    }

    [Fact]
    public async Task Completion_never_regresses_on_late_flush()
    {
        var (userId, courseId) = await EnrollAsync();
        var lessonId = Guid.NewGuid();
        var client = factory.CreateClient().AsUser(userId, role: "Student");

        (await client.PutAsJsonAsync("/api/learning/progress",
            new { courseId, lessonId, positionSec = 300, completed = true })).EnsureSuccessStatusCode();
        using (var scope = factory.Services.CreateScope())
            await ProgressFlushService.FlushOnceAsync(
                scope.ServiceProvider.GetRequiredService<IProgressBuffer>(),
                scope.ServiceProvider.GetRequiredService<LearningDbContext>(), CancellationToken.None);

        // A later heartbeat with completed=false (user re-watching) must not un-complete.
        (await client.PutAsJsonAsync("/api/learning/progress",
            new { courseId, lessonId, positionSec = 10, completed = false })).EnsureSuccessStatusCode();
        using (var scope = factory.Services.CreateScope())
            await ProgressFlushService.FlushOnceAsync(
                scope.ServiceProvider.GetRequiredService<IProgressBuffer>(),
                scope.ServiceProvider.GetRequiredService<LearningDbContext>(), CancellationToken.None);

        using var verify = factory.Services.CreateScope();
        var db2 = verify.ServiceProvider.GetRequiredService<LearningDbContext>();
        var row = await db2.LessonProgress.AsNoTracking()
            .SingleAsync(p => p.UserId == userId && p.LessonId == lessonId);
        Assert.True(row.Completed);       // sticky
        Assert.Equal(10, row.PositionSec); // position still updates
    }
}
