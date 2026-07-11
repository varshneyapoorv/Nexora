using FluentValidation;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Nexora.Chat.Api.Auth;
using Nexora.Chat.Api.Realtime;
using Nexora.Chat.Api.Services;
using Nexora.Chat.Domain;
using Nexora.Chat.Infrastructure;

namespace Nexora.Chat.Api.Controllers;

public sealed record ConversationSummary(Guid Id, string Type, Guid CourseId, Guid OtherUserId,
    string? LastMessage, DateTimeOffset? LastAt, bool Archived, bool Muted);
public sealed record OpenEducatorRequest(Guid CourseId);
public sealed record SendMessageRequest(string Body);

public sealed class SendMessageRequestValidator : AbstractValidator<SendMessageRequest>
{
    public SendMessageRequestValidator() => RuleFor(x => x.Body).NotEmpty().MaximumLength(4000);
}

[ApiController]
[Route("api/chat/conversations")]
[Authorize]
public class ConversationsController(
    ChatDbContext db,
    ConversationService conversations,
    MessageService messages) : ControllerBase
{
    // GET /api/chat/conversations — my threads with the other party + last message + flags
    [HttpGet]
    public async Task<ActionResult<List<ConversationSummary>>> Mine(CancellationToken ct)
    {
        var me = User.GetUserId();
        if (me == Guid.Empty) return Forbid();

        var myConvIds = await db.Participants.AsNoTracking()
            .Where(p => p.UserId == me).Select(p => p.ConversationId).ToListAsync(ct);

        var convs = await db.Conversations.AsNoTracking()
            .Where(c => myConvIds.Contains(c.Id))
            .Include(c => c.Participants)
            .ToListAsync(ct);

        var result = new List<ConversationSummary>(convs.Count);
        foreach (var c in convs)
        {
            var other = c.Participants.First(p => p.UserId != me).UserId;
            var last = await db.Messages.AsNoTracking()
                .Where(m => m.ConversationId == c.Id)
                .OrderByDescending(m => m.SentAt).FirstOrDefaultAsync(ct);
            var rel = await db.Relationships.AsNoTracking()
                .SingleOrDefaultAsync(r => r.UserId == me && r.OtherUserId == other, ct);
            result.Add(new ConversationSummary(c.Id, c.Type.ToString(), c.CourseId, other,
                last?.Body, last?.SentAt, rel?.Archived ?? false, rel?.Muted ?? false));
        }
        return result.OrderByDescending(r => r.LastAt ?? DateTimeOffset.MinValue).ToList();
    }

    // GET /api/chat/conversations/{id}/messages?before=&take= — history (participants only)
    // DECISION (review #11): reads of EXISTING history are gated on participant
    // membership only — NOT on the live enrollment/block rule. This is intentional,
    // WhatsApp-style: past messages you were party to remain readable after an
    // unenroll/block; only SENDING is re-authorized (M1). A non-participant still
    // gets 404 (no oracle). Revisit if a stricter "lose read on unenroll" is wanted.
    [HttpGet("{id:guid}/messages")]
    public async Task<ActionResult<List<MessageDto>>> Messages(
        Guid id, [FromQuery] DateTimeOffset? before, [FromQuery] int take = 50, CancellationToken ct = default)
    {
        var me = User.GetUserId();
        if (me == Guid.Empty) return Forbid();
        if (!await db.Participants.AsNoTracking().AnyAsync(p => p.ConversationId == id && p.UserId == me, ct))
            return NotFound(); // not a participant → no oracle

        var q = db.Messages.AsNoTracking().Where(m => m.ConversationId == id);
        if (before is not null) q = q.Where(m => m.SentAt < before);
        var page = await q.OrderByDescending(m => m.SentAt).Take(Math.Clamp(take, 1, 100))
            .Select(m => new MessageDto(m.Id, m.ConversationId, m.SenderId, m.Body, m.SentAt))
            .ToListAsync(ct);
        page.Reverse(); // oldest→newest for display
        return page;
    }

    // POST /api/chat/conversations/educator { courseId } — open/get the S↔E thread
    [HttpPost("educator")]
    public async Task<ActionResult<ConversationSummary>> OpenEducator(OpenEducatorRequest req, CancellationToken ct)
    {
        var me = User.GetUserId();
        if (me == Guid.Empty) return Forbid();

        var (outcome, conv) = await conversations.OpenStudentEducatorAsync(me, req.CourseId, ct);
        return outcome switch
        {
            OpenOutcome.Ok => await SummaryOf(conv!, me, ct),
            OpenOutcome.NotEnrolled => Problem(statusCode: 403, title: "Enroll in this course to message its educator."),
            OpenOutcome.EducatorDnd => Problem(statusCode: 409, title: "This educator isn't accepting new messages right now."),
            OpenOutcome.Blocked => Problem(statusCode: 403, title: "You can't message this person."),
            OpenOutcome.NotReady => Problem(statusCode: 409, title: "This conversation isn't ready yet — try again shortly."),
            _ => Problem(statusCode: 400, title: "Can't open this conversation."),
        };
    }

    // POST /api/chat/conversations/{id}/messages — REST send (same authz path as the hub)
    [HttpPost("{id:guid}/messages")]
    public async Task<ActionResult<MessageDto>> Send(Guid id, SendMessageRequest req, CancellationToken ct)
    {
        var me = User.GetUserId();
        if (me == Guid.Empty) return Forbid();

        var result = await messages.SendAsync(id, me, req.Body, ct);
        return result.Decision switch
        {
            SendDecision.Allowed => result.Message!,
            SendDecision.Blocked => Problem(statusCode: 403, title: "You can't message this person."),
            SendDecision.RateLimited => Problem(statusCode: 429, title: "You're sending messages too fast — slow down."),
            SendDecision.NotParticipant or SendDecision.NotFound => NotFound(),
            _ => Problem(statusCode: 403, title: "You're no longer allowed to message in this conversation."),
        };
    }

    private async Task<ConversationSummary> SummaryOf(Conversation c, Guid me, CancellationToken ct)
    {
        var other = c.Participants.First(p => p.UserId != me).UserId;
        var rel = await db.Relationships.AsNoTracking().SingleOrDefaultAsync(r => r.UserId == me && r.OtherUserId == other, ct);
        return new ConversationSummary(c.Id, c.Type.ToString(), c.CourseId, other, null, null, rel?.Archived ?? false, rel?.Muted ?? false);
    }
}
