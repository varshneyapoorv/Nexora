using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Nexora.Identity.Domain;
using Nexora.Identity.Infrastructure;

namespace Nexora.Identity.Api.Auth;

public enum RefreshOutcome
{
    Success = 0,
    Invalid = 1,          // unknown/expired token
    ReuseDetected = 2,    // rotated/revoked token presented again → family revoked
}

public sealed record RefreshResult(RefreshOutcome Outcome, Guid UserId, string? NewRawToken);

/// <summary>
/// Rotating refresh tokens with reuse detection (SECURITY.md A4/A7).
/// Raw token: 64 random bytes, base64url — only its SHA-256 is stored.
/// </summary>
public sealed class RefreshTokenService(NexoraIdentityDbContext db, IConfiguration config, ILogger<RefreshTokenService> logger)
{
    private int LifetimeDays => config.GetValue("Jwt:RefreshTokenDays", 14);

    public static string Hash(string raw) =>
        Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(raw)));

    private static string NewRawToken() =>
        Convert.ToBase64String(RandomNumberGenerator.GetBytes(64))
            .Replace('+', '-').Replace('/', '_').TrimEnd('=');

    /// <summary>New family on login.</summary>
    public async Task<string> IssueAsync(Guid userId, CancellationToken ct)
    {
        var raw = NewRawToken();
        db.RefreshTokens.Add(new RefreshToken
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            TokenHash = Hash(raw),
            FamilyId = Guid.NewGuid(),
            CreatedAt = DateTimeOffset.UtcNow,
            ExpiresAt = DateTimeOffset.UtcNow.AddDays(LifetimeDays),
        });
        await db.SaveChangesAsync(ct);
        return raw;
    }

    /// <summary>Rotate: revoke the presented token, issue a successor in the same
    /// family. A rotated/revoked token presented again revokes the WHOLE family.
    /// The revocation is a CONDITIONAL update — two concurrent uses of the same
    /// token can't both win, so a concurrent thief triggers reuse detection
    /// instead of silently obtaining a second live token (A4, TOCTOU-safe).</summary>
    public async Task<RefreshResult> ValidateAndRotateAsync(string rawToken, CancellationToken ct)
    {
        var hash = Hash(rawToken);
        var token = await db.RefreshTokens.AsNoTracking()
            .SingleOrDefaultAsync(t => t.TokenHash == hash, ct);

        if (token is null)
            return new RefreshResult(RefreshOutcome.Invalid, Guid.Empty, null);

        if (token.IsUsedOrRevoked)
        {
            // REUSE — stolen or replayed. Kill every token in the family (A4).
            logger.LogWarning("Refresh token REUSE detected for user {UserId}, family {FamilyId} — revoking family",
                token.UserId, token.FamilyId);
            await RevokeFamilyAsync(token.FamilyId, ct);
            return new RefreshResult(RefreshOutcome.ReuseDetected, token.UserId, null);
        }

        if (!token.IsActive)
            return new RefreshResult(RefreshOutcome.Invalid, token.UserId, null);

        var raw = NewRawToken();
        var successorHash = Hash(raw);

        // Atomic claim: only the request that flips RevokedAt from NULL wins.
        var claimed = await db.RefreshTokens
            .Where(t => t.Id == token.Id && t.RevokedAt == null && t.ReplacedByTokenHash == null)
            .ExecuteUpdateAsync(s => s
                .SetProperty(t => t.RevokedAt, DateTimeOffset.UtcNow)
                .SetProperty(t => t.ReplacedByTokenHash, successorHash), ct);

        if (claimed == 0)
        {
            // Lost the race → concurrent use of one token → treat as reuse.
            logger.LogWarning("Concurrent refresh detected for user {UserId}, family {FamilyId} — revoking family",
                token.UserId, token.FamilyId);
            await RevokeFamilyAsync(token.FamilyId, ct);
            return new RefreshResult(RefreshOutcome.ReuseDetected, token.UserId, null);
        }

        db.RefreshTokens.Add(new RefreshToken
        {
            Id = Guid.NewGuid(),
            UserId = token.UserId,
            TokenHash = successorHash,
            FamilyId = token.FamilyId,
            CreatedAt = DateTimeOffset.UtcNow,
            ExpiresAt = DateTimeOffset.UtcNow.AddDays(LifetimeDays),
        });
        await db.SaveChangesAsync(ct);

        return new RefreshResult(RefreshOutcome.Success, token.UserId, raw);
    }

    /// <summary>Logout: revoke the family of the presented token (server-side, A7).</summary>
    public async Task RevokeByRawTokenAsync(string rawToken, CancellationToken ct)
    {
        var token = await db.RefreshTokens
            .SingleOrDefaultAsync(t => t.TokenHash == Hash(rawToken), ct);
        if (token is not null)
            await RevokeFamilyAsync(token.FamilyId, ct);
    }

    public async Task RevokeFamilyAsync(Guid familyId, CancellationToken ct) =>
        await db.RefreshTokens
            .Where(t => t.FamilyId == familyId && t.RevokedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAt, DateTimeOffset.UtcNow), ct);

    /// <summary>Suspension/admin action: force re-login everywhere.</summary>
    public async Task RevokeAllForUserAsync(Guid userId, CancellationToken ct) =>
        await db.RefreshTokens
            .Where(t => t.UserId == userId && t.RevokedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAt, DateTimeOffset.UtcNow), ct);
}
