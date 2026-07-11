namespace Nexora.Identity.Domain;

/// <summary>The three platform roles (plan.md §3). Stored as a column — three
/// fixed roles don't justify the ASP.NET Identity role tables.</summary>
public enum UserRole
{
    Student = 0,
    Educator = 1,
    Admin = 2,
}
