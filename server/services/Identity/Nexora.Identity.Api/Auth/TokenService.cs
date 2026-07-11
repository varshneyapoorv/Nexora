using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Microsoft.IdentityModel.Tokens;
using Nexora.Identity.Domain;
using Nexora.Identity.Infrastructure;

namespace Nexora.Identity.Api.Auth;

/// <summary>Issues the short-lived RS256 access JWT (SECURITY.md A3/A6).
/// Role and educator status are CLAIMS from the server's own data — never
/// echoed from any client input (Z1).</summary>
public sealed class TokenService(RsaKeyService keys, IConfiguration config)
{
    public const string RoleClaim = "role";
    public const string EducatorStatusClaim = "educator_status";

    public (string Token, int ExpiresInSeconds) CreateAccessToken(AppUser user, EducatorProfile? educatorProfile)
    {
        var issuer = config["Jwt:Issuer"] ?? "nexora.identity";
        var audience = config["Jwt:Audience"] ?? "nexora.api";
        var minutes = config.GetValue("Jwt:AccessTokenMinutes", 15);
        var now = DateTime.UtcNow;

        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, user.Id.ToString()),
            new(JwtRegisteredClaimNames.Email, user.Email!),
            new(JwtRegisteredClaimNames.Name, user.DisplayName),
            new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString("N")),
            new(RoleClaim, user.Role.ToString()),
        };
        if (user.Role == UserRole.Educator && educatorProfile is not null)
            claims.Add(new Claim(EducatorStatusClaim, educatorProfile.ApprovalStatus.ToString()));

        var jwt = new JwtSecurityToken(
            issuer: issuer,
            audience: audience,
            claims: claims,
            notBefore: now,
            expires: now.AddMinutes(minutes),
            signingCredentials: new SigningCredentials(keys.SigningKey, SecurityAlgorithms.RsaSha256));

        return (new JwtSecurityTokenHandler().WriteToken(jwt), minutes * 60);
    }
}
