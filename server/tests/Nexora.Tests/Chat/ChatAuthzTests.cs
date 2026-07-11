using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Nexora.Chat.Infrastructure;
using Nexora.Tests.Catalog;

namespace Nexora.Tests.Chat;

/// <summary>SECURITY.md M1/M2/M5 matrix: you can only message where the type rule
/// holds, losing enrollment revokes access, blocks stop sending, DND gates new S↔E.</summary>
public class ChatAuthzTests(ChatApiFactory factory) : IClassFixture<ChatApiFactory>
{
    private record ConvDto(Guid Id, string Type, Guid CourseId, Guid OtherUserId);
    private record MsgDto(Guid Id, Guid ConversationId, Guid SenderId, string Body, DateTimeOffset SentAt);
    private record ConnDto(Guid Id, Guid FromUserId, Guid ToUserId, Guid CourseId, string Status);

    private HttpClient As(Guid id, string role = "Student") =>
        factory.CreateClient().AsUser(id, role: role, educatorStatus: role == "Educator" ? "Approved" : null);

    // ── Student ↔ Educator ───────────────────────────────────────────────────

    [Fact]
    public async Task Enrolled_student_can_open_and_message_the_educator()
    {
        var (student, educator, course) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        await factory.EnrollAsync(student, course, educator);

        var open = await As(student).PostAsJsonAsync("/api/chat/conversations/educator", new { courseId = course });
        open.EnsureSuccessStatusCode();
        var conv = await open.Content.ReadFromJsonAsync<ConvDto>();
        Assert.Equal("StudentEducator", conv!.Type);
        Assert.Equal(educator, conv.OtherUserId);

        var send = await As(student).PostAsJsonAsync($"/api/chat/conversations/{conv.Id}/messages", new { body = "Hello prof" });
        send.EnsureSuccessStatusCode();
        Assert.Equal("Hello prof", (await send.Content.ReadFromJsonAsync<MsgDto>())!.Body);
    }

    [Fact]
    public async Task Non_enrolled_student_cannot_open_educator_dm()
    {
        var res = await As(Guid.NewGuid()).PostAsJsonAsync("/api/chat/conversations/educator", new { courseId = Guid.NewGuid() });
        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
    }

    [Fact]
    public async Task Educator_DND_blocks_a_new_dm_but_not_an_existing_thread()
    {
        var (student, educator, course) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        await factory.EnrollAsync(student, course, educator);
        // Open BEFORE DND, send one message.
        var conv = await (await As(student).PostAsJsonAsync("/api/chat/conversations/educator", new { courseId = course }))
            .Content.ReadFromJsonAsync<ConvDto>();

        await factory.SetDndAsync(educator, true);

        // A brand-new student can't open a thread now…
        var other = Guid.NewGuid();
        await factory.EnrollAsync(other, course, educator);
        var blocked = await As(other).PostAsJsonAsync("/api/chat/conversations/educator", new { courseId = course });
        Assert.Equal(HttpStatusCode.Conflict, blocked.StatusCode);

        // …but the existing thread still works (DND is open-time only).
        var stillOk = await As(student).PostAsJsonAsync($"/api/chat/conversations/{conv!.Id}/messages", new { body = "follow-up" });
        stillOk.EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task Unenrolling_revokes_send_access_M2()
    {
        var (student, educator, course) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        await factory.EnrollAsync(student, course, educator);
        var conv = await (await As(student).PostAsJsonAsync("/api/chat/conversations/educator", new { courseId = course }))
            .Content.ReadFromJsonAsync<ConvDto>();
        (await As(student).PostAsJsonAsync($"/api/chat/conversations/{conv!.Id}/messages", new { body = "hi" })).EnsureSuccessStatusCode();

        await factory.UnenrollAsync(student, course); // read-model row gone

        var afterUnenroll = await As(student).PostAsJsonAsync($"/api/chat/conversations/{conv.Id}/messages", new { body = "still here?" });
        Assert.Equal(HttpStatusCode.Forbidden, afterUnenroll.StatusCode); // type rule now fails (M1/M2)
    }

    // ── Student ↔ Student (shared course + accepted request) ──────────────────

    [Fact]
    public async Task Student_student_dm_requires_shared_course_and_accepted_request()
    {
        var (a, b, course) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var educator = Guid.NewGuid();

        // No shared course yet → request refused.
        var early = await As(a).PostAsJsonAsync("/api/chat/connections", new { toUserId = b, courseId = course });
        Assert.Equal(HttpStatusCode.Forbidden, early.StatusCode);

        await factory.EnrollAsync(a, course, educator);
        await factory.EnrollAsync(b, course, educator);

        var req = await (await As(a).PostAsJsonAsync("/api/chat/connections", new { toUserId = b, courseId = course }))
            .Content.ReadFromJsonAsync<ConnDto>();
        Assert.Equal("Pending", req!.Status);

        // Only the addressee can accept; A can't self-accept.
        Assert.Equal(HttpStatusCode.NotFound, (await As(a).PostAsync($"/api/chat/connections/{req.Id}/accept", null)).StatusCode);

        var accepted = await As(b).PostAsync($"/api/chat/connections/{req.Id}/accept", null);
        accepted.EnsureSuccessStatusCode();

        // Now A has a conversation with B and can message.
        var convs = await As(a).GetFromJsonAsync<List<ConvDto>>("/api/chat/conversations");
        var conv = Assert.Single(convs!);
        Assert.Equal("StudentStudent", conv.Type);
        (await As(a).PostAsJsonAsync($"/api/chat/conversations/{conv.Id}/messages", new { body = "hey classmate" })).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task A_rejected_request_can_be_re_sent_and_accepted_no_deadlock()
    {
        // review #6 — a single rejection must not deadlock the pair forever.
        var (a, b, course, educator) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        await factory.EnrollAsync(a, course, educator);
        await factory.EnrollAsync(b, course, educator);

        var req1 = await (await As(a).PostAsJsonAsync("/api/chat/connections", new { toUserId = b, courseId = course }))
            .Content.ReadFromJsonAsync<ConnDto>();
        (await As(b).PostAsync($"/api/chat/connections/{req1!.Id}/reject", null)).EnsureSuccessStatusCode();

        // A re-requests → a FRESH pending request (not the rejected one returned as-is).
        var req2 = await (await As(a).PostAsJsonAsync("/api/chat/connections", new { toUserId = b, courseId = course }))
            .Content.ReadFromJsonAsync<ConnDto>();
        Assert.Equal("Pending", req2!.Status);

        // …and B can now accept it (would have 409'd on the stale Rejected row before).
        (await As(b).PostAsync($"/api/chat/connections/{req2.Id}/accept", null)).EnsureSuccessStatusCode();
        var convs = await As(a).GetFromJsonAsync<List<ConvDto>>("/api/chat/conversations");
        Assert.Contains(convs!, c => c.Type == "StudentStudent");
    }

    // ── Block (M3 send-side) + membership ─────────────────────────────────────

    [Fact]
    public async Task Blocked_user_cannot_send()
    {
        var (student, educator, course) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        await factory.EnrollAsync(student, course, educator);
        var conv = await (await As(student).PostAsJsonAsync("/api/chat/conversations/educator", new { courseId = course }))
            .Content.ReadFromJsonAsync<ConvDto>();

        // Educator blocks the student.
        (await As(educator, "Educator").PostAsync($"/api/chat/relationships/{student}/block", null)).EnsureSuccessStatusCode();

        var send = await As(student).PostAsJsonAsync($"/api/chat/conversations/{conv!.Id}/messages", new { body = "let me in" });
        Assert.Equal(HttpStatusCode.Forbidden, send.StatusCode);
    }

    [Fact]
    public async Task Outsider_cannot_read_or_post_to_a_conversation_theyre_not_in()
    {
        var (student, educator, course) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        await factory.EnrollAsync(student, course, educator);
        var conv = await (await As(student).PostAsJsonAsync("/api/chat/conversations/educator", new { courseId = course }))
            .Content.ReadFromJsonAsync<ConvDto>();

        var outsider = As(Guid.NewGuid());
        Assert.Equal(HttpStatusCode.NotFound, (await outsider.GetAsync($"/api/chat/conversations/{conv!.Id}/messages")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await outsider.PostAsJsonAsync($"/api/chat/conversations/{conv.Id}/messages", new { body = "hi" })).StatusCode);
    }

    [Fact]
    public async Task Unauthenticated_is_401()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.CreateClient().GetAsync("/api/chat/conversations")).StatusCode);
    }

    [Fact]
    public async Task Rapid_sends_are_rate_limited_M4()
    {
        var (student, educator, course) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        await factory.EnrollAsync(student, course, educator);
        var client = As(student);
        var conv = await (await client.PostAsJsonAsync("/api/chat/conversations/educator", new { courseId = course }))
            .Content.ReadFromJsonAsync<ConvDto>();

        // The limiter allows 30 / 10s per user; the 31st+ within the window must 429.
        var codes = new List<HttpStatusCode>();
        for (var i = 0; i < 40; i++)
            codes.Add((await client.PostAsJsonAsync($"/api/chat/conversations/{conv!.Id}/messages", new { body = $"msg {i}" })).StatusCode);

        Assert.Contains(HttpStatusCode.TooManyRequests, codes);       // throttle kicked in (M4)
        Assert.True(codes.Count(c => c == HttpStatusCode.OK) <= 30);  // never more than the ceiling
    }
}
