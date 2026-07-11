using MassTransit;
using Microsoft.EntityFrameworkCore;
using Nexora.Contracts;
using Nexora.Learning.Domain;
using Nexora.Learning.Infrastructure;

namespace Nexora.Learning.Api.Consumers;

/// <summary>The access half of the saga (hardened §1.6): a VERIFIED payment —
/// and only that — creates the enrollment. Idempotent on OrderId under
/// at-least-once delivery (P3); EnrollmentCreated goes out via the outbox.</summary>
public sealed class PaymentVerifiedConsumer(
    LearningDbContext db,
    ILogger<PaymentVerifiedConsumer> logger) : IConsumer<PaymentVerified>
{
    public async Task Consume(ConsumeContext<PaymentVerified> context)
    {
        var e = context.Message;

        // Duplicate delivery (same order) OR a second verified order for the same
        // user+course (double-buy) → already enrolled → ack and drop, never poison
        // the queue (both unique indexes back this).
        if (await db.Enrollments.AnyAsync(
                x => x.OrderId == e.OrderId || (x.UserId == e.UserId && x.CourseId == e.CourseId),
                context.CancellationToken))
        {
            logger.LogInformation("Duplicate PaymentVerified for order {OrderId} ignored (already enrolled)", e.OrderId);
            return;
        }

        db.Enrollments.Add(new Enrollment
        {
            Id = Guid.NewGuid(),
            UserId = e.UserId,
            CourseId = e.CourseId,
            EducatorId = e.EducatorId,
            OrderId = e.OrderId,
            CourseTitleSnapshot = e.CourseTitle,
            CreatedAt = DateTimeOffset.UtcNow,
        });

        // Outbox: commits with the enrollment row (Chat read-model consumes at M9).
        await context.Publish(new EnrollmentCreated(e.UserId, e.CourseId, e.EducatorId));

        try
        {
            await db.SaveChangesAsync(context.CancellationToken);
        }
        catch (DbUpdateException)
        {
            // Raced a concurrent duplicate — if either unique index held, drop ours.
            if (await db.Enrollments.AsNoTracking().AnyAsync(
                    x => x.OrderId == e.OrderId || (x.UserId == e.UserId && x.CourseId == e.CourseId),
                    context.CancellationToken))
            {
                logger.LogInformation("Concurrent duplicate enrollment for order {OrderId} dropped", e.OrderId);
                return;
            }
            throw;
        }

        logger.LogInformation("Enrollment created: user {UserId} → course {CourseId} (order {OrderId})",
            e.UserId, e.CourseId, e.OrderId);
    }
}

/// <summary>Refund revocation (§1.7): removes the enrollment. Idempotent —
/// deleting an already-deleted enrollment is a no-op.</summary>
public sealed class UnenrolledConsumer(
    LearningDbContext db,
    ILogger<UnenrolledConsumer> logger) : IConsumer<Unenrolled>
{
    public async Task Consume(ConsumeContext<Unenrolled> context)
    {
        var e = context.Message;

        var removed = await db.Enrollments
            .Where(x => x.UserId == e.UserId && x.CourseId == e.CourseId)
            .ExecuteDeleteAsync(context.CancellationToken);

        logger.LogInformation("Unenrolled user {UserId} from course {CourseId}: {Removed} enrollment(s) removed",
            e.UserId, e.CourseId, removed);
    }
}
