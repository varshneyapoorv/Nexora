using MassTransit;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Nexora.Chat.Api.Realtime;
using Nexora.Chat.Domain;
using Nexora.Chat.Infrastructure;
using Nexora.Contracts;

namespace Nexora.Chat.Api.Consumers;

/// <summary>Feeds the enrollment read model (M2). Upsert — at-least-once safe.</summary>
public sealed class EnrollmentCreatedConsumer(ChatDbContext db) : IConsumer<EnrollmentCreated>
{
    public async Task Consume(ConsumeContext<EnrollmentCreated> context)
    {
        var e = context.Message;
        var row = await db.EnrollmentProjections
            .SingleOrDefaultAsync(p => p.UserId == e.UserId && p.CourseId == e.CourseId, context.CancellationToken);
        if (row is null)
        {
            db.EnrollmentProjections.Add(new EnrollmentProjection
            {
                Id = Guid.NewGuid(), UserId = e.UserId, CourseId = e.CourseId,
                EducatorId = e.EducatorId, UpdatedAt = DateTimeOffset.UtcNow,
            });
        }
        else
        {
            row.EducatorId = e.EducatorId;
            row.UpdatedAt = DateTimeOffset.UtcNow;
        }

        try { await db.SaveChangesAsync(context.CancellationToken); }
        catch (DbUpdateException)
        {
            if (!await db.EnrollmentProjections.AsNoTracking()
                    .AnyAsync(p => p.UserId == e.UserId && p.CourseId == e.CourseId, context.CancellationToken))
                throw; // genuine failure, not a duplicate race
        }
    }
}

/// <summary>Refund/unenroll (M2 + M3): drop the read-model row so send-time authz
/// fails, AND remove the user from the live SignalR groups of any course-scoped
/// conversation so they stop RECEIVING pushes (send-side check alone isn't enough).</summary>
public sealed class UnenrolledChatConsumer(
    ChatDbContext db,
    ConnectionTracker tracker,
    IHubContext<ChatHub> hub,
    ILogger<UnenrolledChatConsumer> logger) : IConsumer<Unenrolled>
{
    public async Task Consume(ConsumeContext<Unenrolled> context)
    {
        var e = context.Message;

        await db.EnrollmentProjections
            .Where(p => p.UserId == e.UserId && p.CourseId == e.CourseId)
            .ExecuteDeleteAsync(context.CancellationToken);

        // Kick the user out of the live groups for conversations tied to this course.
        var affected = await db.Conversations.AsNoTracking()
            .Where(c => c.CourseId == e.CourseId && c.Participants.Any(p => p.UserId == e.UserId))
            .Select(c => c.Id).ToListAsync(context.CancellationToken);

        foreach (var connId in tracker.ConnectionsOf(e.UserId))
            foreach (var convId in affected)
                await hub.Groups.RemoveFromGroupAsync(connId, ChatHub.Group(convId), context.CancellationToken);

        logger.LogInformation("Unenrolled {UserId} from course {CourseId}: read-model row removed, {N} live group(s) left",
            e.UserId, e.CourseId, affected.Count);
    }
}
