using Microsoft.EntityFrameworkCore;
using Nexora.Chat.Domain;
using Nexora.Chat.Infrastructure;

namespace Nexora.Chat.Api.Services;

public enum SendDecision { Allowed, NotParticipant, Blocked, RuleFailed, NotFound, RateLimited }

/// <summary>The security-critical gate (SECURITY.md M1): re-run on EVERY send and
/// when opening a thread. Decides purely from Chat's local state — the enrollment
/// READ MODEL (event-fed, M2), relationships, and connection requests — so there's
/// no cross-service hop on the hot path. When enrollment drops (Unenrolled removes
/// the projection rows), the type rule naturally fails ⇒ access lost.</summary>
public sealed class ChatAuthorizer(ChatDbContext db)
{
    public async Task<SendDecision> CanSendAsync(Guid conversationId, Guid senderId, CancellationToken ct)
    {
        var conv = await db.Conversations.AsNoTracking()
            .Include(c => c.Participants)
            .SingleOrDefaultAsync(c => c.Id == conversationId, ct);
        if (conv is null) return SendDecision.NotFound;

        var participantIds = conv.Participants.Select(p => p.UserId).ToList();
        if (!participantIds.Contains(senderId)) return SendDecision.NotParticipant;

        var other = participantIds.First(id => id != senderId);

        // Block stops messaging in BOTH directions (either party blocked the other).
        if (await db.Relationships.AsNoTracking().AnyAsync(
                r => r.Blocked &&
                     ((r.UserId == senderId && r.OtherUserId == other) ||
                      (r.UserId == other && r.OtherUserId == senderId)), ct))
            return SendDecision.Blocked;

        var ruleHolds = conv.Type switch
        {
            ConversationType.StudentEducator => await StudentEducatorRuleAsync(senderId, other, ct),
            ConversationType.StudentStudent => await StudentStudentRuleAsync(senderId, other, ct),
            _ => false,
        };
        return ruleHolds ? SendDecision.Allowed : SendDecision.RuleFailed;
    }

    /// <summary>Intact iff the student side still has an enrollment under the educator
    /// side (checked symmetrically — either participant may be the educator).</summary>
    public async Task<bool> StudentEducatorRuleAsync(Guid a, Guid b, CancellationToken ct) =>
        await db.EnrollmentProjections.AsNoTracking().AnyAsync(
            e => (e.UserId == a && e.EducatorId == b) || (e.UserId == b && e.EducatorId == a), ct);

    /// <summary>Intact iff the two students currently share a course AND have an
    /// accepted connection request (either direction).</summary>
    public async Task<bool> StudentStudentRuleAsync(Guid a, Guid b, CancellationToken ct)
    {
        var aCourses = db.EnrollmentProjections.AsNoTracking().Where(e => e.UserId == a).Select(e => e.CourseId);
        var shareCourse = await db.EnrollmentProjections.AsNoTracking()
            .AnyAsync(e => e.UserId == b && aCourses.Contains(e.CourseId), ct);
        if (!shareCourse) return false;

        return await db.ConnectionRequests.AsNoTracking().AnyAsync(
            r => r.Status == ConnectionStatus.Accepted &&
                 ((r.FromUserId == a && r.ToUserId == b) || (r.FromUserId == b && r.ToUserId == a)), ct);
    }

    public async Task<bool> IsBlockedBetweenAsync(Guid a, Guid b, CancellationToken ct) =>
        await db.Relationships.AsNoTracking().AnyAsync(
            r => r.Blocked && ((r.UserId == a && r.OtherUserId == b) || (r.UserId == b && r.OtherUserId == a)), ct);
}
