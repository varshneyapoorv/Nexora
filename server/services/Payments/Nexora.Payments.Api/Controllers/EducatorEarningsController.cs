using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Nexora.Payments.Api.Auth;
using Nexora.Payments.Domain;
using Nexora.Payments.Infrastructure;

namespace Nexora.Payments.Api.Controllers;

public sealed record CourseEarningLine(Guid CourseId, string CourseTitle, int Students, decimal Gross);

public sealed record EducatorDashboardResponse(
    string Currency,
    int TotalStudents,          // DISTINCT buyers across the educator's courses (true reach)
    int TotalEnrolments,        // verified sales (a buyer in 2 courses counts twice)
    decimal GrossEarned,        // educator's share of all verified sales
    decimal PendingPayout,      // share not yet Transferred (Pending/Failed) — money still owed
    decimal SettledPayout,      // share confirmed Transferred to the Route account
    int FailedTransfers,        // splits stuck in Failed (needs attention / Admin)
    IReadOnlyList<CourseEarningLine> Courses);

/// <summary>Educator's own money + reach (M8). Everything is scoped to the caller's
/// `EducatorId` from the JWT (Z1/Z2) — an educator can only ever see their own
/// orders/splits. Derived entirely from Payments' own data (each order carries
/// EducatorId), so no cross-service call is needed.</summary>
[ApiController]
[Route("api/payments/educator")]
[Authorize(Roles = "Educator,Admin")]
public class EducatorEarningsController(PaymentsDbContext db) : ControllerBase
{
    // GET /api/payments/educator/dashboard
    [HttpGet("dashboard")]
    public async Task<ActionResult<EducatorDashboardResponse>> Dashboard(CancellationToken ct)
    {
        var educatorId = User.GetUserId();
        if (educatorId == Guid.Empty) return Forbid();

        // Verified orders only — refunded ones (Status=Refunded, split Reversed) drop out.
        var orders = await db.Orders.AsNoTracking()
            .Where(o => o.EducatorId == educatorId && o.Status == OrderStatus.Verified)
            .Select(o => new
            {
                o.UserId,
                o.CourseId,
                o.CourseTitle,
                o.Currency,
                Share = o.Split!.EducatorSharePaise,
                Transfer = o.Split.TransferStatus,
            })
            .ToListAsync(ct);

        var currency = orders.Count > 0 ? orders[0].Currency : "INR";

        var courses = orders
            .GroupBy(o => new { o.CourseId, o.CourseTitle })
            .Select(g => new CourseEarningLine(
                g.Key.CourseId, g.Key.CourseTitle, g.Count(),
                Money.ToRupees(g.Sum(x => x.Share))))
            .OrderByDescending(c => c.Gross)
            .ToList();

        var settledPaise = orders.Where(o => o.Transfer == TransferStatus.Transferred).Sum(o => o.Share);
        var pendingPaise = orders.Where(o => o.Transfer is TransferStatus.Pending or TransferStatus.Failed).Sum(o => o.Share);
        var failed = orders.Count(o => o.Transfer == TransferStatus.Failed);

        return new EducatorDashboardResponse(
            currency,
            orders.Select(o => o.UserId).Distinct().Count(), // true reach
            orders.Count,                                     // enrolments (sales)
            Money.ToRupees(orders.Sum(o => o.Share)),
            Money.ToRupees(pendingPaise),
            Money.ToRupees(settledPaise),
            failed,
            courses);
    }
}
