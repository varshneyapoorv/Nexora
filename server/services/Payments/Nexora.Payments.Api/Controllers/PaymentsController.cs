using MassTransit;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Nexora.Contracts;
using Nexora.Payments.Api.Auth;
using Nexora.Payments.Api.Clients;
using Nexora.Payments.Api.Contracts;
using Nexora.Payments.Api.Razorpay;
using Nexora.Payments.Api.Services;
using Nexora.Payments.Domain;
using Nexora.Payments.Infrastructure;

namespace Nexora.Payments.Api.Controllers;

[ApiController]
[Route("api/payments")]
[Authorize]
public class PaymentsController(
    PaymentsDbContext db,
    CatalogClient catalog,
    IdentityClient identity,
    IRazorpayGateway razorpay,
    IPublishEndpoint publish,
    IOptions<RazorpayOptions> options,
    ILogger<PaymentsController> logger) : ControllerBase
{
    // ── POST /api/payments/checkout — order + PRICE SNAPSHOT (§1.3) ─────────
    [HttpPost("checkout")]
    public async Task<ActionResult<CheckoutResponse>> Checkout(CreateCheckoutRequest request, CancellationToken ct)
    {
        var userId = User.GetUserId();
        if (userId == Guid.Empty) return Forbid();

        // The ONE live Catalog read; everything below uses the frozen copy.
        var course = await catalog.GetCourseAsync(request.CourseId, ct);
        if (course is null || !course.IsPublished)
            return NotFound(new ProblemDetails { Title = "Course not found." });
        if (course.EducatorId == userId)
            return Conflict(new ProblemDetails { Title = "You can't buy your own course." });
        if (course.Price <= 0)
            return Conflict(new ProblemDetails { Title = "This course is free — no checkout needed." });

        // A SUSPENDED educator must not keep earning (review #7): block new purchases
        // of their courses. Fail OPEN on an Identity outage — availability beats the
        // rare suspended-during-outage sale, and the transfer leg still won't pay a
        // gone linked account.
        try
        {
            var payout = await identity.GetEducatorPayoutAsync(course.EducatorId, ct);
            if (payout?.ApprovalStatus == "Suspended")
                return Conflict(new ProblemDetails { Title = "This course is not currently available for purchase." });
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Educator approval check failed at checkout for {EducatorId} — allowing (fail-open)", course.EducatorId);
        }

        // Re-buying: an existing verified order means already enrolled.
        var alreadyVerified = await db.Orders.AnyAsync(
            o => o.UserId == userId && o.CourseId == course.Id && o.Status == OrderStatus.Verified, ct);
        if (alreadyVerified)
            return Conflict(new ProblemDetails { Title = "Already enrolled in this course." });

        var order = new Order
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            CourseId = course.Id,
            EducatorId = course.EducatorId,
            AmountSnapshotPaise = Money.ToPaise(course.Price),   // frozen HERE (P1)
            Currency = course.Currency,
            CommissionPct = options.Value.CommissionPct,          // server config (P6)
            CourseTitle = course.Title,
            Status = OrderStatus.Created,
            CreatedAt = DateTimeOffset.UtcNow,
        };

        try
        {
            order.RazorpayOrderId = await razorpay.CreateOrderAsync(
                order.AmountSnapshotPaise, order.Currency, order.Id.ToString(), ct);
        }
        catch (RazorpayApiException ex)
        {
            logger.LogError(ex, "Razorpay order creation failed for course {CourseId}", course.Id);
            return StatusCode(StatusCodes.Status502BadGateway,
                new ProblemDetails { Title = "Payment provider unavailable. Try again shortly." });
        }

        db.Orders.Add(order);
        // If this save fails, the just-created Razorpay order is orphaned — harmless:
        // it's unpaid, expires server-side at Razorpay, and no local state points to it.
        await db.SaveChangesAsync(ct);

        return new CheckoutResponse(order.Id, order.RazorpayOrderId, options.Value.KeyId,
            order.AmountSnapshotPaise, order.Currency, order.CourseTitle);
    }

    // ── POST /api/payments/verify — HMAC + amount==snapshot + split + outbox (§1.4) ──
    [HttpPost("verify")]
    public async Task<ActionResult<OrderResponse>> Verify(VerifyPaymentRequest request, [FromServices] TransferService transfers, CancellationToken ct)
    {
        var userId = User.GetUserId();
        if (userId == Guid.Empty) return Forbid();

        // P2 — server-side HMAC over orderId|paymentId with OUR key secret.
        if (!RazorpaySignature.VerifyPayment(
                request.RazorpayOrderId, request.RazorpayPaymentId,
                request.RazorpaySignature, options.Value.KeySecret))
        {
            logger.LogWarning("Tampered payment signature for razorpay order {RazorpayOrderId}", request.RazorpayOrderId);
            return Unauthorized(new ProblemDetails { Title = "Invalid payment signature." });
        }

        // Order must exist AND belong to the caller (someone else's ids → 404, no oracle).
        var order = await db.Orders.Include(o => o.Split).SingleOrDefaultAsync(
            o => o.RazorpayOrderId == request.RazorpayOrderId && o.UserId == userId, ct);
        if (order is null)
            return NotFound(new ProblemDetails { Title = "Order not found." });

        if (order.Status == OrderStatus.Verified)
            return ToResponse(order); // idempotent replay of /verify — no double work

        // Two-tabs double buy: another order for this course already verified —
        // don't verify a second charge into a second split/enrollment. The captured
        // duplicate payment needs a refund; surfaced loudly until M8 Admin tooling.
        var alreadyOwned = await db.Orders.AnyAsync(
            o => o.UserId == userId && o.CourseId == order.CourseId
                 && o.Status == OrderStatus.Verified, ct);
        if (alreadyOwned)
        {
            logger.LogError("Duplicate purchase: user {UserId} paid twice for course {CourseId} (order {OrderId}) — refund required",
                userId, order.CourseId, order.Id);
            return Conflict(new ProblemDetails
            {
                Title = "Already enrolled in this course. This duplicate payment will be refunded.",
            });
        }

        // P1 — compare the CAPTURED amount (fetched from Razorpay, not the client)
        // against the snapshot. A price edit after order creation changes nothing.
        var payment = await razorpay.GetPaymentAsync(request.RazorpayPaymentId, ct);
        if (payment.OrderId != order.RazorpayOrderId || payment.Status != "captured")
            return Conflict(new ProblemDetails { Title = "Payment not captured for this order." });
        if (payment.AmountPaise != order.AmountSnapshotPaise || payment.Currency != order.Currency)
        {
            logger.LogWarning("Amount mismatch on order {OrderId}: captured {Captured} vs snapshot {Snapshot}",
                order.Id, payment.AmountPaise, order.AmountSnapshotPaise);
            return Conflict(new ProblemDetails { Title = "Captured amount does not match the order." });
        }

        // Server-side split — integer paise; the two legs ALWAYS sum to the snapshot (P6).
        var (educatorShare, commission) = Money.Split(order.AmountSnapshotPaise, order.CommissionPct);

        order.Status = OrderStatus.Verified;
        order.RazorpayPaymentId = payment.Id;
        order.VerifiedAt = DateTimeOffset.UtcNow;
        db.Splits.Add(new Split
        {
            Id = Guid.NewGuid(),
            OrderId = order.Id,
            PlatformCommissionPaise = commission,
            EducatorSharePaise = educatorShare,
            TransferStatus = TransferStatus.Pending,             // §1.5 state machine
            CreatedAt = DateTimeOffset.UtcNow,
        });
        db.Ledger.Add(new LedgerEntry
        {
            Id = Guid.NewGuid(),
            EducatorId = order.EducatorId,
            OrderId = order.Id,
            AmountPaise = educatorShare,
            Type = LedgerType.Credit,
            State = LedgerState.Pending,                         // Settled only on transfer confirm
            CreatedAt = DateTimeOffset.UtcNow,
        });

        // Transactional outbox: the event row commits WITH the state change above —
        // no "payment verified but broker was down" dual-write hole (§1.4).
        await publish.Publish(new PaymentVerified(
            order.UserId, order.CourseId, order.EducatorId, order.Id,
            Money.ToRupees(order.AmountSnapshotPaise), order.Currency, order.CourseTitle), ct);

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // A concurrent /verify for the SAME order won the race — idempotent 200.
            var winner = await db.Orders.AsNoTracking()
                .SingleOrDefaultAsync(o => o.Id == order.Id && o.Status == OrderStatus.Verified, ct);
            if (winner is not null) return ToResponse(winner);

            // A concurrent /verify for a DIFFERENT order of the same course won —
            // the partial unique index (user+course WHERE Verified) blocked ours.
            // Same duplicate-payment outcome as the read-then-act guard above.
            var raceOwned = await db.Orders.AsNoTracking().AnyAsync(
                o => o.UserId == userId && o.CourseId == order.CourseId
                     && o.Status == OrderStatus.Verified, ct);
            if (raceOwned)
            {
                logger.LogError("Duplicate purchase (race): user {UserId} paid twice for course {CourseId} (order {OrderId}) — refund required",
                    userId, order.CourseId, order.Id);
                return Conflict(new ProblemDetails
                {
                    Title = "Already enrolled in this course. This duplicate payment will be refunded.",
                });
            }
            throw;
        }

        // Transfer AFTER the verify commit — its failure parks the split, never
        // blocks enrollment (money/access decoupling, §1.1). AttemptTransferAsync
        // swallows every failure into the split state machine; nothing here can
        // turn a committed verification into an error response.
        await transfers.AttemptTransferAsync(order.Id, ct);

        return ToResponse(order);
    }

    // ── GET /api/payments/orders/me ──────────────────────────────────────────
    [HttpGet("orders/me")]
    public async Task<ActionResult<List<OrderResponse>>> MyOrders(CancellationToken ct)
    {
        var userId = User.GetUserId();
        if (userId == Guid.Empty) return Forbid();

        return await db.Orders.AsNoTracking()
            .Where(o => o.UserId == userId)
            .OrderByDescending(o => o.CreatedAt)
            .Take(100)
            .Select(o => new OrderResponse(o.Id, o.CourseId, o.CourseTitle,
                o.AmountSnapshotPaise / 100m, o.Currency, o.Status.ToString(), o.CreatedAt))
            .ToListAsync(ct);
    }

    private static OrderResponse ToResponse(Order o) =>
        new(o.Id, o.CourseId, o.CourseTitle, Money.ToRupees(o.AmountSnapshotPaise),
            o.Currency, o.Status.ToString(), o.CreatedAt);
}
