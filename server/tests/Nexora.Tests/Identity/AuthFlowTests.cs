using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace Nexora.Tests.Identity;

/// <summary>Milestone 2 auth tests (plan.md §12 + SECURITY.md A1/A4/Z1/Z4).
/// Behavior through the real HTTP pipeline; one assertion focus per test.</summary>
public class AuthFlowTests : IClassFixture<IdentityApiFactory>
{
    private readonly IdentityApiFactory _factory;

    public AuthFlowTests(IdentityApiFactory factory) => _factory = factory;

    private HttpClient Client() => _factory.CreateClient();

    private static StringContent Json(object o) =>
        new(JsonSerializer.Serialize(o), System.Text.Encoding.UTF8, "application/json");

    private async Task<(string AccessToken, string RefreshCookie, JsonElement User)> RegisterAndLoginAsync(
        HttpClient client, string email, string role = "Student", string password = "Passw0rd-1!")
    {
        var reg = await client.PostAsync("/api/auth/register",
            Json(new { email, password, displayName = "Test User", role }));
        Assert.Equal(HttpStatusCode.Created, reg.StatusCode);

        var login = await client.PostAsync("/api/auth/login", Json(new { email, password }));
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);

        var body = await login.Content.ReadFromJsonAsync<JsonElement>();
        var cookie = ExtractRefreshCookie(login);
        return (body.GetProperty("accessToken").GetString()!, cookie, body.GetProperty("user"));
    }

    private static string ExtractRefreshCookie(HttpResponseMessage response)
    {
        var setCookie = response.Headers.GetValues("Set-Cookie")
            .First(c => c.StartsWith("nexora_refresh="));
        return setCookie.Split(';')[0]; // "nexora_refresh=<value>"
    }

    // ── Login / lockout (A1) ────────────────────────────────────────────────

    [Fact]
    public async Task Login_WithValidCredentials_ReturnsAccessToken_AndRefreshCookie()
    {
        var client = Client();
        var (access, cookie, user) = await RegisterAndLoginAsync(client, "happy@nexora.test");

        Assert.False(string.IsNullOrWhiteSpace(access));
        Assert.StartsWith("nexora_refresh=", cookie);
        Assert.Equal("Student", user.GetProperty("role").GetString());
    }

    [Fact]
    public async Task Login_WithWrongPassword_Returns401()
    {
        var client = Client();
        await RegisterAndLoginAsync(client, "wrongpw@nexora.test");

        var bad = await client.PostAsync("/api/auth/login",
            Json(new { email = "wrongpw@nexora.test", password = "not-the-password" }));
        Assert.Equal(HttpStatusCode.Unauthorized, bad.StatusCode);
    }

    [Fact]
    public async Task Login_AfterFiveFailures_LocksAccount_EvenWithCorrectPassword()
    {
        var client = Client();
        await RegisterAndLoginAsync(client, "lockout@nexora.test");

        for (var i = 0; i < 5; i++)
            await client.PostAsync("/api/auth/login",
                Json(new { email = "lockout@nexora.test", password = "wrong-guess" }));

        var lockedOut = await client.PostAsync("/api/auth/login",
            Json(new { email = "lockout@nexora.test", password = "Passw0rd-1!" })); // CORRECT password
        Assert.Equal(HttpStatusCode.Unauthorized, lockedOut.StatusCode);
    }

    // ── Protected routes / roles (Z1, Z4) ──────────────────────────────────

    [Fact]
    public async Task ProtectedRoute_WithoutToken_Returns401()
    {
        var response = await Client().GetAsync("/api/auth/me");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task AdminRoute_AsStudent_Returns403()
    {
        var client = Client();
        var (access, _, _) = await RegisterAndLoginAsync(client, "student-not-admin@nexora.test");

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", access);
        var response = await client.GetAsync("/api/auth/admin/educators");
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Register_CannotRequestAdminRole()
    {
        var client = Client();
        var response = await client.PostAsync("/api/auth/register",
            Json(new { email = "sneaky@nexora.test", password = "Passw0rd-1!", displayName = "Sneaky", role = "Admin" }));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode); // validator rejects
    }

    // ── Refresh rotation + reuse detection (A4) ────────────────────────────

    [Fact]
    public async Task Refresh_RotatesToken_AndOldTokenReuse_RevokesFamily()
    {
        var client = Client();
        var (_, cookie1, _) = await RegisterAndLoginAsync(client, "rotate@nexora.test");

        // 1) legitimate refresh with cookie1 → OK + cookie2
        var req1 = new HttpRequestMessage(HttpMethod.Post, "/api/auth/refresh");
        req1.Headers.Add("Cookie", cookie1);
        var res1 = await client.SendAsync(req1);
        Assert.Equal(HttpStatusCode.OK, res1.StatusCode);
        var cookie2 = ExtractRefreshCookie(res1);
        Assert.NotEqual(cookie1, cookie2);

        // 2) REPLAY cookie1 (already rotated) → reuse detected → 401
        var replay = new HttpRequestMessage(HttpMethod.Post, "/api/auth/refresh");
        replay.Headers.Add("Cookie", cookie1);
        var replayRes = await client.SendAsync(replay);
        Assert.Equal(HttpStatusCode.Unauthorized, replayRes.StatusCode);

        // 3) family revoked → even the NEWEST token (cookie2) is now dead
        var req2 = new HttpRequestMessage(HttpMethod.Post, "/api/auth/refresh");
        req2.Headers.Add("Cookie", cookie2);
        var res2 = await client.SendAsync(req2);
        Assert.Equal(HttpStatusCode.Unauthorized, res2.StatusCode);
    }

    [Fact]
    public async Task Logout_RevokesFamily_RefreshNoLongerWorks()
    {
        var client = Client();
        var (_, cookie, _) = await RegisterAndLoginAsync(client, "logout@nexora.test");

        var logout = new HttpRequestMessage(HttpMethod.Post, "/api/auth/logout");
        logout.Headers.Add("Cookie", cookie);
        Assert.Equal(HttpStatusCode.NoContent, (await client.SendAsync(logout)).StatusCode);

        var refresh = new HttpRequestMessage(HttpMethod.Post, "/api/auth/refresh");
        refresh.Headers.Add("Cookie", cookie);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(refresh)).StatusCode);
    }

    // ── Educator approval workflow (Z3) ────────────────────────────────────

    [Fact]
    public async Task EducatorFlow_RegisterPending_AdminApproves_StatusBecomesApproved()
    {
        var client = Client();

        // educator self-registers → Pending
        var (_, _, educator) = await RegisterAndLoginAsync(client, "edu@nexora.test", role: "Educator");
        Assert.Equal("Pending", educator.GetProperty("educatorStatus").GetString());
        var educatorId = educator.GetProperty("id").GetGuid();

        // admin approves
        var (adminEmail, adminPassword) = await _factory.SeedAdminAsync();
        var adminLogin = await client.PostAsync("/api/auth/login",
            Json(new { email = adminEmail, password = adminPassword }));
        var adminAccess = (await adminLogin.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("accessToken").GetString();

        var approve = new HttpRequestMessage(HttpMethod.Post, $"/api/auth/admin/educators/{educatorId}/approve");
        approve.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminAccess);
        Assert.Equal(HttpStatusCode.NoContent, (await client.SendAsync(approve)).StatusCode);

        // educator's next login carries Approved
        var relogin = await client.PostAsync("/api/auth/login",
            Json(new { email = "edu@nexora.test", password = "Passw0rd-1!" }));
        var body = await relogin.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Approved", body.GetProperty("user").GetProperty("educatorStatus").GetString());
    }
}
