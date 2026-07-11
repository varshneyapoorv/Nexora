using Microsoft.AspNetCore.Authorization;
using Nexora.Catalog.Domain;

namespace Nexora.Catalog.Api.Auth;

/// <summary>
/// Resource-based ownership authorization (SECURITY.md Z2) — a single reusable
/// handler, NOT ad-hoc per-controller checks. An educator may act only on courses
/// where <c>Course.EducatorId == caller.sub</c>; Admin bypasses.
/// Usage: <c>await authz.AuthorizeAsync(User, course, CourseOwnerRequirement.Policy)</c>.
/// </summary>
public sealed class CourseOwnerRequirement : IAuthorizationRequirement
{
    public const string Policy = "CourseOwner";
}

public sealed class CourseOwnerHandler : AuthorizationHandler<CourseOwnerRequirement, Course>
{
    protected override Task HandleRequirementAsync(
        AuthorizationHandlerContext context, CourseOwnerRequirement requirement, Course resource)
    {
        var userId = context.User.GetUserId();
        // Guid.Empty means a token without a valid `sub` — never treat that as ownership.
        if (context.User.IsAdmin() || (userId != Guid.Empty && resource.EducatorId == userId))
            context.Succeed(requirement);

        return Task.CompletedTask;
    }
}
