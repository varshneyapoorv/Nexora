using Microsoft.AspNetCore.Identity;
using Nexora.Identity.Domain;

namespace Nexora.Identity.Infrastructure;

/// <summary>Platform user. ASP.NET Identity supplies hashing (PBKDF2), lockout,
/// and email uniqueness; role is a plain column (see UserRole).</summary>
public class AppUser : IdentityUser<Guid>
{
    public string DisplayName { get; set; } = null!;
    public UserRole Role { get; set; } = UserRole.Student;
    public DateTimeOffset CreatedAt { get; set; }
}
