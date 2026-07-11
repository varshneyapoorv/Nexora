using MassTransit;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Nexora.Chat.Api.Realtime;
using Nexora.Chat.Domain;
using Nexora.Chat.Infrastructure;
using Nexora.Contracts;

namespace Nexora.Chat.Api.Services;

public sealed record SendResult(SendDecision Decision, MessageDto? Message);

/// <summary>The one place a message is created — used by BOTH the SignalR hub and
/// the REST send endpoint, so authorization (M1) can't be bypassed by choosing a
/// transport. Re-authorizes, persists, offline-notifies, then broadcasts.</summary>
public sealed class MessageService(
    ChatDbContext db,
    ChatAuthorizer authorizer,
    ConnectionTracker tracker,
    SendRateLimiter rateLimiter,
    IHubContext<ChatHub> hub,
    IPublishEndpoint publish)
{
    public async Task<SendResult> SendAsync(Guid conversationId, Guid senderId, string body, CancellationToken ct)
    {
        body = (body ?? "").Trim();
        if (body.Length is 0 or > 4000)
            return new SendResult(SendDecision.RuleFailed, null);

        // Per-user throttle (M4) — checked here so BOTH the hub and REST are covered.
        if (!rateLimiter.TryAcquire(senderId))
            return new SendResult(SendDecision.RateLimited, null);

        var decision = await authorizer.CanSendAsync(conversationId, senderId, ct);
        if (decision != SendDecision.Allowed) return new SendResult(decision, null);

        var msg = new Message
        {
            Id = Guid.NewGuid(), ConversationId = conversationId, SenderId = senderId,
            Body = body, SentAt = DateTimeOffset.UtcNow,
        };
        db.Messages.Add(msg);

        var recipient = await db.Participants.AsNoTracking()
            .Where(p => p.ConversationId == conversationId && p.UserId != senderId)
            .Select(p => p.UserId).SingleOrDefaultAsync(ct);
        if (recipient != Guid.Empty && !tracker.IsOnline(recipient))
            await publish.Publish(new MessageReceived(conversationId, senderId, recipient, msg.SentAt), ct);

        await db.SaveChangesAsync(ct);

        var dto = new MessageDto(msg.Id, conversationId, senderId, body, msg.SentAt);
        await hub.Clients.Group(ChatHub.Group(conversationId)).SendAsync("messageReceived", dto, ct);
        return new SendResult(SendDecision.Allowed, dto);
    }
}
