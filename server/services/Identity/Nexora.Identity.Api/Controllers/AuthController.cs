using System.IdentityModel.Tokens.Jwt;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Nexora.Identity.Api.Auth;
using Nexora.Identity.Api.Contracts;
using Nexora.Identity.Domain;
using Nexora.Identity.Infrastructure;

namespace Nexora.Identity.Api.Controllers;

[ApiController]
[Route("api/auth")]
public class AuthController(
    UserManager<AppUser> userManager,
    NexoraIdentityDbContext db,
    TokenService tokenService,
    RefreshTokenService refreshTokens,
    ILogger<AuthController> logger) : ControllerBase
{
    private const string RefreshCookieName = "nexora_refresh";

    // ── POST /api/auth/register ────────────────────────────────────────────
    [HttpPost("register")]
    public async Task<IActionResult> Register(RegisterRequest request, CancellationToken ct)
    {
        // Role from a constrained whitelist — Admin is not requestable (Z1).
        var role = request.Role?.Equals("Educator", StringComparison.OrdinalIgnoreCase) == true
            ? UserRole.Educator
            : UserRole.Student;

        var user = new AppUser
        {
            Id = Guid.NewGuid(),
            UserName = request.Email,
            Email = request.Email,
            DisplayName = request.DisplayName,
            Role = role,
            CreatedAt = DateTimeOffset.UtcNow,
        };

        var result = await userManager.CreateAsync(user, request.Password);
        if (!result.Succeeded)
            return ValidationProblem(new ValidationProblemDetails(
                result.Errors.GroupBy(e => e.Code)
                    .ToDictionary(g => g.Key, g => g.Select(e => e.Description).ToArray())));

        EducatorProfile? profile = null;
        if (role == UserRole.Educator)
        {
            // Self-register → Pending until Admin approves (Z3).
            profile = new EducatorProfile
            {
                Id = Guid.NewGuid(),
                UserId = user.Id,
                ApprovalStatus = EducatorApprovalStatus.Pending,
                CreatedAt = DateTimeOffset.UtcNow,
            };
            db.EducatorProfiles.Add(profile);
            await db.SaveChangesAsync(ct);
        }

        logger.LogInformation("User registered: {UserId} as {Role}", user.Id, role);
        return CreatedAtAction(nameof(Me), null, ToUserResponse(user, profile));
    }

    // ── POST /api/auth/login ───────────────────────────────────────────────
    [HttpPost("login")]
    public async Task<ActionResult<AuthResponse>> Login(LoginRequest request, CancellationToken ct)
    {
        var user = await userManager.FindByEmailAsync(request.Email);
        if (user is null)
            return Unauthorized(new ProblemDetails { Title = "Invalid credentials." });

        if (await userManager.IsLockedOutAsync(user))
            return Unauthorized(new ProblemDetails { Title = "Account temporarily locked. Try again later." });

        // CheckPassword + lockout accounting (A1).
        if (!await userManager.CheckPasswordAsync(user, request.Password))
        {
            await userManager.AccessFailedAsync(user);
            return Unauthorized(new ProblemDetails { Title = "Invalid credentials." });
        }
        await userManager.ResetAccessFailedCountAsync(user);

        var profile = await GetEducatorProfileAsync(user, ct);
        var (access, expiresIn) = tokenService.CreateAccessToken(user, profile);
        var rawRefresh = await refreshTokens.IssueAsync(user.Id, ct);
        SetRefreshCookie(rawRefresh);

        return new AuthResponse(access, expiresIn, ToUserResponse(user, profile));
    }

    // ── POST /api/auth/refresh (cookie-authenticated, rotating — A4) ──────
    [HttpPost("refresh")]
    public async Task<ActionResult<AuthResponse>> Refresh(CancellationToken ct)
    {
        if (!Request.Cookies.TryGetValue(RefreshCookieName, out var raw) || string.IsNullOrEmpty(raw))
            return Unauthorized(new ProblemDetails { Title = "No refresh token." });

        var result = await refreshTokens.ValidateAndRotateAsync(raw, ct);
        if (result.Outcome != RefreshOutcome.Success)
        {
            DeleteRefreshCookie();
            return Unauthorized(new ProblemDetails
            {
                Title = result.Outcome == RefreshOutcome.ReuseDetected
                    ? "Session revoked." // family killed; re-login required
                    : "Invalid refresh token.",
            });
        }

        var user = await userManager.FindByIdAsync(result.UserId.ToString());
        if (user is null)
            return Unauthorized(new ProblemDetails { Title = "Unknown user." });

        var profile = await GetEducatorProfileAsync(user, ct);
        var (access, expiresIn) = tokenService.CreateAccessToken(user, profile);
        SetRefreshCookie(result.NewRawToken!);

        return new AuthResponse(access, expiresIn, ToUserResponse(user, profile));
    }

    // ── POST /api/auth/logout — revokes the family server-side (A7) ───────
    [HttpPost("logout")]
    public async Task<IActionResult> Logout(CancellationToken ct)
    {
        if (Request.Cookies.TryGetValue(RefreshCookieName, out var raw) && !string.IsNullOrEmpty(raw))
            await refreshTokens.RevokeByRawTokenAsync(raw, ct);
        DeleteRefreshCookie();
        return NoContent();
    }

    // ── GET /api/auth/me ───────────────────────────────────────────────────
    [Authorize]
    [HttpGet("me")]
    public async Task<ActionResult<UserResponse>> Me(CancellationToken ct)
    {
        var sub = User.FindFirst(JwtRegisteredClaimNames.Sub)?.Value
                  ?? User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
        var user = await userManager.FindByIdAsync(sub!);
        if (user is null) return Unauthorized();

        var profile = await GetEducatorProfileAsync(user, ct);
        return ToUserResponse(user, profile);
    }

    // ── helpers ────────────────────────────────────────────────────────────

    private async Task<EducatorProfile?> GetEducatorProfileAsync(AppUser user, CancellationToken ct) =>
        user.Role == UserRole.Educator
            ? await db.EducatorProfiles.AsNoTracking().SingleOrDefaultAsync(p => p.UserId == user.Id, ct)
            : null;

    private static UserResponse ToUserResponse(AppUser user, EducatorProfile? profile) =>
        new(user.Id, user.Email!, user.DisplayName, user.Role.ToString(), profile?.ApprovalStatus.ToString());

    private void SetRefreshCookie(string rawToken) =>
        Response.Cookies.Append(RefreshCookieName, rawToken, new CookieOptions
        {
            HttpOnly = true,
            Secure = true,
            SameSite = SameSiteMode.Strict,
            Path = "/api/auth",              // only sent to auth routes (A5)
            MaxAge = TimeSpan.FromDays(14),
        });

    private void DeleteRefreshCookie() =>
        Response.Cookies.Delete(RefreshCookieName, new CookieOptions { Path = "/api/auth" });
}
