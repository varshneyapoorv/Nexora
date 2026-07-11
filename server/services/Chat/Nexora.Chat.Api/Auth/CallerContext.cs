using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;

namespace Nexora.Chat.Api.Auth;

/// <summary>User id from the signed JWT only (Z1). Guid.Empty = unusable token.</summary>
public static class CallerContext
{
    public static Guid GetUserId(this ClaimsPrincipal user)
    {
        var sub = user.FindFirstValue(JwtRegisteredClaimNames.Sub)
                  ?? user.FindFirstValue(ClaimTypes.NameIdentifier);
        return Guid.TryParse(sub, out var id) ? id : Guid.Empty;
    }
}
