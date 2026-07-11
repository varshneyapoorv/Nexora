using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Nexora.Payments.Domain;
using Nexora.Payments.Infrastructure;

namespace Nexora.Payments.Api.Controllers;

public sealed record AdminRevenueResponse(
    string Currency,
    int VerifiedOrders,
    decimal Gmv,                 // gross merchandise value — total captured
    decimal PlatformCommission,  // the platform's cut of all splits
    decimal EducatorPayouts,     // educators' cut of all splits
    int FailedTransfers,         // P5 — money owed to educators, stuck (surface as alerts)
    int Refunds);

/// <summary>Platform-wide money view (M8, Admin only). Role enforced here AND at
/// the gateway. Aggregates across all services' orders — Payments owns this data.</summary>
[ApiController]
[Route("api/payments/admin")]
[Authorize(Roles = "Admin")]
public class AdminRevenueController(PaymentsDbContext db) : ControllerBase
{
    // GET /api/payments/admin/revenue
    [HttpGet("revenue")]
    public async Task<ActionResult<AdminRevenueResponse>> Revenue(CancellationToken ct)
    {
        // Aggregate IN SQL — never materialize the whole verified-order set into the
        // API process (review #13). Guard SumAsync's null (no rows) with ?? 0.
        var verified = db.Orders.AsNoTracking().Where(o => o.Status == OrderStatus.Verified);

        var count = await verified.CountAsync(ct);
        var gmv = await verified.SumAsync(o => (long?)o.AmountSnapshotPaise, ct) ?? 0;
        var commission = await verified.SumAsync(o => (long?)o.Split!.PlatformCommissionPaise, ct) ?? 0;
        var payouts = await verified.SumAsync(o => (long?)o.Split!.EducatorSharePaise, ct) ?? 0;
        var currency = await verified.Select(o => o.Currency).FirstOrDefaultAsync(ct) ?? "INR";
        var failedTransfers = await db.Splits.AsNoTracking().CountAsync(s => s.TransferStatus == TransferStatus.Failed, ct);
        var refunds = await db.Orders.AsNoTracking().CountAsync(o => o.Status == OrderStatus.Refunded, ct);

        return new AdminRevenueResponse(
            currency, count,
            Money.ToRupees(gmv), Money.ToRupees(commission), Money.ToRupees(payouts),
            failedTransfers, refunds);
    }
}
