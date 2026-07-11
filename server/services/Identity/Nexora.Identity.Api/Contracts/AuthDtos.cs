using FluentValidation;
using Nexora.Identity.Domain;

namespace Nexora.Identity.Api.Contracts;

// ── Requests ────────────────────────────────────────────────────────────────
// Note: role is constrained to Student|Educator — Admin can NEVER be requested
// from the client (SECURITY.md Z1); the validator enforces it.

public sealed record RegisterRequest(string Email, string Password, string DisplayName, string? Role);

public sealed record LoginRequest(string Email, string Password);

// ── Responses ───────────────────────────────────────────────────────────────

public sealed record UserResponse(Guid Id, string Email, string DisplayName, string Role, string? EducatorStatus);

public sealed record AuthResponse(string AccessToken, int ExpiresInSeconds, UserResponse User);

public sealed record EducatorSummaryResponse(
    Guid UserId, string Email, string DisplayName, string ApprovalStatus, DateTimeOffset CreatedAt);

// ── Validators (FluentValidation on every inbound DTO — api-design-rules) ──

public sealed class RegisterRequestValidator : AbstractValidator<RegisterRequest>
{
    public RegisterRequestValidator()
    {
        RuleFor(x => x.Email).NotEmpty().EmailAddress().MaximumLength(256);
        RuleFor(x => x.Password).NotEmpty().MinimumLength(8).MaximumLength(128);
        RuleFor(x => x.DisplayName).NotEmpty().MinimumLength(2).MaximumLength(100);
        RuleFor(x => x.Role)
            .Must(r => r is null || r.Equals("Student", StringComparison.OrdinalIgnoreCase)
                                 || r.Equals("Educator", StringComparison.OrdinalIgnoreCase))
            .WithMessage("Role must be 'Student' or 'Educator'.");
    }
}

public sealed class LoginRequestValidator : AbstractValidator<LoginRequest>
{
    public LoginRequestValidator()
    {
        RuleFor(x => x.Email).NotEmpty().EmailAddress();
        RuleFor(x => x.Password).NotEmpty();
    }
}
