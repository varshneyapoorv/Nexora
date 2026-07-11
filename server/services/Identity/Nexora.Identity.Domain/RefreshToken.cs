namespace Nexora.Identity.Domain;

/// <summary>
/// One rotation-family refresh token (SECURITY.md A4). Only the SHA-256 hash is
/// stored. Rotation: using a token revokes it and issues a successor in the same
/// family; presenting an already-rotated/revoked token is REUSE → the whole
/// family is revoked (stolen-token detector).
/// </summary>
public class RefreshToken
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }

    /// <summary>SHA-256 of the raw token. The raw value never touches the database.</summary>
    public string TokenHash { get; set; } = null!;

    /// <summary>All tokens descending from one login share a family.</summary>
    public Guid FamilyId { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? RevokedAt { get; set; }

    /// <summary>Hash of the successor token, set when this one is rotated.</summary>
    public string? ReplacedByTokenHash { get; set; }

    public bool IsActive => RevokedAt is null && DateTimeOffset.UtcNow < ExpiresAt;

    /// <summary>Rotated or revoked — presenting it again is a reuse signal.</summary>
    public bool IsUsedOrRevoked => RevokedAt is not null || ReplacedByTokenHash is not null;
}
