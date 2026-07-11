using FluentValidation;

namespace Nexora.Payments.Api.Contracts;

// ── Requests (client sends IDs and the Razorpay callback values ONLY — price,
//    commission, educator all come from server-side reads/config; Z1) ─────────

public sealed record CreateCheckoutRequest(Guid CourseId);

public sealed record VerifyPaymentRequest(
    string RazorpayOrderId,
    string RazorpayPaymentId,
    string RazorpaySignature);

// ── Responses ────────────────────────────────────────────────────────────────

/// <summary>Everything Razorpay Checkout JS needs. Amount is in paise (Razorpay's unit).</summary>
public sealed record CheckoutResponse(
    Guid OrderId,
    string RazorpayOrderId,
    string KeyId,
    long AmountPaise,
    string Currency,
    string CourseTitle);

public sealed record OrderResponse(
    Guid Id,
    Guid CourseId,
    string CourseTitle,
    decimal Amount,
    string Currency,
    string Status,
    DateTimeOffset CreatedAt);

// ── Validators ───────────────────────────────────────────────────────────────

public sealed class CreateCheckoutRequestValidator : AbstractValidator<CreateCheckoutRequest>
{
    public CreateCheckoutRequestValidator() =>
        RuleFor(x => x.CourseId).NotEmpty();
}

public sealed class VerifyPaymentRequestValidator : AbstractValidator<VerifyPaymentRequest>
{
    public VerifyPaymentRequestValidator()
    {
        RuleFor(x => x.RazorpayOrderId).NotEmpty().MaximumLength(100);
        RuleFor(x => x.RazorpayPaymentId).NotEmpty().MaximumLength(100);
        RuleFor(x => x.RazorpaySignature).NotEmpty().MaximumLength(200);
    }
}
