using Microsoft.EntityFrameworkCore;
using Nexora.Chat.Domain;
using Nexora.Chat.Infrastructure;

namespace Nexora.Chat.Api.Services;

public enum OpenOutcome { Ok, NotEnrolled, EducatorDnd, Blocked, SelfChat, NotReady }

public sealed record OpenResult(OpenOutcome Outcome, Conversation? Conversation);

/// <summary>Creates/finds the 1:1 conversations, enforcing the OPEN-time rules
/// (plan §9b). Send-time authz is separate (ChatAuthorizer) and always re-checked.</summary>
public sealed class ConversationService(ChatDbContext db, ChatAuthorizer authorizer)
{
    /// <summary>Student opens a direct thread with the educator of a course they're
    /// enrolled in. No connection request. Respects the educator's DND (M5).</summary>
    public async Task<OpenResult> OpenStudentEducatorAsync(Guid studentId, Guid courseId, CancellationToken ct)
    {
        // Enrollment proven by the read model — and it gives us the educator id.
        var enrollment = await db.EnrollmentProjections.AsNoTracking()
            .SingleOrDefaultAsync(e => e.UserId == studentId && e.CourseId == courseId, ct);
        if (enrollment is null) return new OpenResult(OpenOutcome.NotEnrolled, null);

        var educatorId = enrollment.EducatorId;
        // A pre-M10 projection row can carry a zero educator (migration default) until
        // the backfill runs — don't open a thread no educator can see (review #16).
        if (educatorId == Guid.Empty) return new OpenResult(OpenOutcome.NotReady, null);
        if (educatorId == studentId) return new OpenResult(OpenOutcome.SelfChat, null);
        if (await authorizer.IsBlockedBetweenAsync(studentId, educatorId, ct))
            return new OpenResult(OpenOutcome.Blocked, null);

        var existing = await FindDirectAsync(ConversationType.StudentEducator, studentId, educatorId, ct);
        if (existing is not null) return new OpenResult(OpenOutcome.Ok, existing);

        // New thread only if the educator is accepting messages (DND = office hours).
        var dnd = await db.UserSettings.AsNoTracking()
            .Where(s => s.UserId == educatorId).Select(s => s.DndEnabled).SingleOrDefaultAsync(ct);
        if (dnd) return new OpenResult(OpenOutcome.EducatorDnd, null);

        return new OpenResult(OpenOutcome.Ok, await CreateAsync(ConversationType.StudentEducator, courseId, studentId, educatorId, ct));
    }

    /// <summary>Called when a connection request is accepted — creates (or returns)
    /// the student↔student thread for the shared course.</summary>
    public async Task<Conversation> OpenStudentStudentAsync(Guid a, Guid b, Guid courseId, CancellationToken ct)
    {
        var existing = await FindDirectAsync(ConversationType.StudentStudent, a, b, ct);
        return existing ?? await CreateAsync(ConversationType.StudentStudent, courseId, a, b, ct);
    }

    private async Task<Conversation?> FindDirectAsync(ConversationType type, Guid a, Guid b, CancellationToken ct) =>
        await db.Conversations
            .Include(c => c.Participants)
            .Where(c => c.Type == type
                && c.Participants.Any(p => p.UserId == a)
                && c.Participants.Any(p => p.UserId == b))
            .FirstOrDefaultAsync(ct);

    private async Task<Conversation> CreateAsync(ConversationType type, Guid courseId, Guid a, Guid b, CancellationToken ct)
    {
        var conv = new Conversation
        {
            Id = Guid.NewGuid(), Type = type, CourseId = courseId,
            PairKey = Conversation.MakePairKey(a, b), CreatedAt = DateTimeOffset.UtcNow,
            Participants =
            [
                new Participant { Id = Guid.NewGuid(), UserId = a },
                new Participant { Id = Guid.NewGuid(), UserId = b },
            ],
        };
        db.Conversations.Add(conv);
        try
        {
            await db.SaveChangesAsync(ct);
            return conv;
        }
        catch (DbUpdateException)
        {
            // A concurrent open won the (Type, PairKey) unique-index race — return theirs (review #17).
            db.ChangeTracker.Clear();
            var existing = await FindDirectAsync(type, a, b, ct);
            if (existing is not null) return existing;
            throw; // truly unexpected — not the pair-key collision
        }
    }
}
