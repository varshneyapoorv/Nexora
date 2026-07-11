using Microsoft.EntityFrameworkCore;
using Nexora.Payments.Api.Clients;
using Nexora.Payments.Api.Razorpay;
using Nexora.Payments.Domain;
using Nexora.Payments.Infrastructure;

namespace Nexora.Payments.Api.Services;

/// <summary>Executes the Route transfer leg (hardened §1.5). Runs AFTER the
/// verify transaction commits — a transfer failure must never un-verify a
/// captured payment or block enrollment; it parks the split in Failed for
/// retry + reconciliation instead.</summary>
public sealed class TransferService(
    PaymentsDbContext db,
    IRazorpayGateway razorpay,
    IdentityClient identity,
    ILogger<TransferService> logger)
{
    public const int MaxAttempts = 5;

    /// <summary>Attempts the Route transfer for a Pending/Failed split.
    /// Terminal state (Transferred) is set by webhook reconciliation, but we
    /// optimistically mark Transferred on API success; the webhook confirms/corrects.</summary>
    public async Task AttemptTransferAsync(Guid orderId, CancellationToken ct)
    {
        var order = await db.Orders.Include(o => o.Split)
            .SingleOrDefaultAsync(o => o.Id == orderId, ct);
        if (order?.Split is not { TransferStatus: TransferStatus.Pending or TransferStatus.Failed } split)
            return; // nothing to do (already transferred/reversed) — idempotent

        if (split.TransferAttempts >= MaxAttempts)
            return; // parked for Admin (alerted below on the attempt that hit the cap)

        split.TransferAttempts++;

        try
        {
            // OUTBOUND idempotency (external review, 2026-07-04): if a previous
            // attempt's HTTP response was lost AFTER Razorpay accepted the transfer,
            // re-creating would pay the educator twice. One payment carries at most
            // OUR one transfer — if any exists, adopt it instead of creating.
            var existing = await razorpay.GetTransfersAsync(order.RazorpayPaymentId!, ct);
            if (existing.Count > 0)
            {
                split.RouteTransferId = existing[0].Id;
                logger.LogWarning("Adopted existing Route transfer {TransferId} for order {OrderId} (lost response on a previous attempt)",
                    existing[0].Id, order.Id);
            }
            else
            {
                var payout = await identity.GetEducatorPayoutAsync(order.EducatorId, ct);
                if (string.IsNullOrEmpty(payout?.RouteLinkedAccountId))
                {
                    await MarkFailedAsync(order, split, "Educator has no Route linked account (KYC/onboarding incomplete).", ct);
                    return;
                }

                split.RouteTransferId = await razorpay.CreateTransferAsync(
                    order.RazorpayPaymentId!, payout.RouteLinkedAccountId,
                    split.EducatorSharePaise, order.Currency, ct);
            }
            split.TransferStatus = TransferStatus.Transferred;
            split.FailureReason = null;
            split.SettledAt = DateTimeOffset.UtcNow;

            // Ledger Credit: Pending → Settled (educator is only "paid" now — §1.5).
            await SettleLedgerCreditAsync(order.Id, ct);
            await db.SaveChangesAsync(ct);

            logger.LogInformation("Route transfer {TransferId} for order {OrderId}: {Paise} paise to educator {EducatorId}",
                split.RouteTransferId, order.Id, split.EducatorSharePaise, order.EducatorId);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // ANY failure (Razorpay, Identity outage, …) must land in Failed —
            // a split stuck in Pending is invisible to retries and alerts (P5).
            await MarkFailedAsync(order, split, ex.Message, ct);
        }
    }

    private async Task MarkFailedAsync(Order order, Split split, string reason, CancellationToken ct)
    {
        split.TransferStatus = TransferStatus.Failed;
        split.FailureReason = reason.Length > 500 ? reason[..500] : reason;
        await db.SaveChangesAsync(ct);

        // "Admin alert" = ERROR log until the M8 dashboard; money owed is never silent.
        logger.LogError("Route transfer FAILED for order {OrderId} (attempt {Attempt}/{Max}): {Reason}",
            order.Id, split.TransferAttempts, MaxAttempts, reason);
    }

    private async Task SettleLedgerCreditAsync(Guid orderId, CancellationToken ct)
    {
        var credit = await db.Ledger.SingleOrDefaultAsync(
            l => l.OrderId == orderId && l.Type == LedgerType.Credit, ct);
        if (credit is { State: LedgerState.Pending })
            credit.State = LedgerState.Settled;
    }
}

/// <summary>Retry loop for Failed splits (backoff by interval, capped attempts) —
/// the "retry N× + reconcile" box in §1.5. Skipped under Testing.</summary>
public sealed class TransferRetryService(IServiceScopeFactory scopes, ILogger<TransferRetryService> logger)
    : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(5);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(Interval, stoppingToken);

                using var scope = scopes.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<PaymentsDbContext>();
                var transfers = scope.ServiceProvider.GetRequiredService<TransferService>();

                // Failed splits, plus Pending ones that never got their first attempt
                // (process crashed between the verify commit and the transfer call).
                var staleCutoff = DateTimeOffset.UtcNow.AddMinutes(-10);
                var retryable = await db.Splits
                    .Where(s => (s.TransferStatus == TransferStatus.Failed
                                 || (s.TransferStatus == TransferStatus.Pending && s.CreatedAt < staleCutoff))
                                && s.TransferAttempts < TransferService.MaxAttempts)
                    .Select(s => s.OrderId)
                    .Take(20)
                    .ToListAsync(stoppingToken);

                foreach (var orderId in retryable)
                    await transfers.AttemptTransferAsync(orderId, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Transfer retry sweep failed; next sweep in {Interval}.", Interval);
            }
        }
    }
}
