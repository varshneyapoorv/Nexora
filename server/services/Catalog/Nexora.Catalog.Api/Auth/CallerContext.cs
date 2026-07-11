using System.Security.Claims;

namespace Nexora.Catalog.Api.Auth;

/// <summary>Reads the signed-JWT claims (minted by Identity). Claims are trusted
/// because the token is RS256-verified — but authz (ownership) is still enforced
/// server-side against catalog-db, never from a client-supplied field (invariant #3).</summary>
public static class CallerContext
{
    public static Guid GetUserId(this ClaimsPrincipal user) =>
        Guid.TryParse(user.FindFirstValue("sub"), out var id) ? id : Guid.Empty;

    public static string GetDisplayName(this ClaimsPrincipal user) =>
        user.FindFirstValue("name") ?? "Educator";

    public static bool IsAdmin(this ClaimsPrincipal user) => user.IsInRole("Admin");

    public static bool IsApprovedEducator(this ClaimsPrincipal user) =>
        user.FindFirstValue("educator_status") == "Approved";
}
