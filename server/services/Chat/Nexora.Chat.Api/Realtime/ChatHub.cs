using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Nexora.Chat.Api.Auth;
using Nexora.Chat.Api.Services;
using Nexora.Chat.Infrastructure;

namespace Nexora.Chat.Api.Realtime;

public sealed record MessageDto(Guid Id, Guid ConversationId, Guid SenderId, string Body, DateTimeOffset SentAt);

/// <summary>Real-time transport (SignalR + Redis backplane). JWT-authenticated.
/// The hub is a thin edge: joining a conversation group requires membership, and
/// SendMessage delegates to MessageService which re-runs the FULL authorizer (M1)
/// before persisting/broadcasting — group membership is never trusted as authz.</summary>
[Authorize]
public sealed class ChatHub(
    ChatDbContext db,
    ConnectionTracker tracker,
    ChatAuthorizer authorizer,
    MessageService messages) : Hub
{
    public static string Group(Guid conversationId) => $"conv:{conversationId}";

    public override async Task OnConnectedAsync()
    {
        var userId = Context.User!.GetUserId();
        tracker.Add(userId, Context.ConnectionId);

        // Auto-join ONLY conversations the user may currently participate in — a
        // reconnect must not silently re-add someone to a group they were evicted
        // from on block/unenroll (review #4). The authorizer is the same DB-backed
        // gate used on send, so this stays consistent.
        var convIds = await db.Participants.AsNoTracking()
            .Where(p => p.UserId == userId).Select(p => p.ConversationId).ToListAsync();
        foreach (var id in convIds)
            if (await authorizer.CanSendAsync(id, userId, Context.ConnectionAborted) == SendDecision.Allowed)
                await Groups.AddToGroupAsync(Context.ConnectionId, Group(id));

        await base.OnConnectedAsync();
    }

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        tracker.Remove(Context.User!.GetUserId(), Context.ConnectionId);
        await base.OnDisconnectedAsync(exception);
    }

    /// <summary>Send a text message. Re-authorized on every call (M1) via MessageService —
    /// a live connection is NOT a standing permission.</summary>
    public async Task SendMessage(Guid conversationId, string body)
    {
        var result = await messages.SendAsync(conversationId, Context.User!.GetUserId(), body, Context.ConnectionAborted);
        if (result.Decision != SendDecision.Allowed)
            throw new HubException(result.Decision switch
            {
                SendDecision.Blocked => "You can't message this person.",
                SendDecision.RateLimited => "You're sending messages too fast — slow down.",
                _ => "You're no longer allowed to message in this conversation.",
            });
    }
}
