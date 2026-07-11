using System.Text.Json;
using MassTransit;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Nexora.Contracts;
using Nexora.Payments.Api.Razorpay;
using Nexora.Payments.Domain;
using Nexora.Payments.Infrastructure;

namespace Nexora.Payments.Api.Controllers;

/// <summary>Razorpay webhooks: refund revocation (§1.7) + transfer reconciliation
/// (§1.5). Anonymous by design — authentication IS the HMAC signature over the
/// raw body; every event is deduped on its event id (P4).</summary>
[ApiController]
[Route("api/payments/webhook")]
[AllowAnonymous]
public class WebhookController(
    PaymentsDbContext db,
    IPublishEndpoint publish,
    IOptions<RazorpayOptions> options,
    ILogger<WebhookController> logger) : ControllerBase
{
    [HttpPost]
    [RequestSizeLimit(128 * 1024)] // Razorpay events are KBs; bounds HMAC work on unauthenticated input (S5)
    public async Task<IActionResult> Handle(CancellationToken ct)
    {
        // Raw body — the signature covers the exact bytes, not a re-serialization.
        using var reader = new StreamReader(Request.Body);
        var rawBody = await reader.ReadToEndAsync(ct);

        var signature = Request.Headers["X-Razorpay-Signature"].ToString();
        if (string.IsNullOrEmpty(signature)
            || !RazorpaySignature.VerifyWebhook(rawBody, signature, options.Value.WebhookSecret))
        {
            logger.LogWarning("Webhook with missing/invalid signature rejected");
            return Unauthorized();
        }

        var eventId = Request.Headers["X-Razorpay-Event-Id"].ToString();
        if (string.IsNullOrEmpty(eventId))
            return BadRequest(new ProblemDetails { Title = "Missing event id." });

        // P4 — dedup BEFORE acting; unique index backs this under concurrency.
        if (await db.WebhookEvents.AnyAsync(e => e.EventId == eventId, ct))
            return Ok(new { status = "already processed" });

        using var doc = JsonDocument.Parse(rawBody);
        var payload = doc.RootElement;
        var eventType = payload.GetProperty("event").GetString() ?? "";

        db.WebhookEvents.Add(new WebhookEvent
        {
            Id = Guid.NewGuid(),
            EventId = eventId,
            EventType = eventType,
            ProcessedAt = DateTimeOffset.UtcNow,
        });

        switch (eventType)
        {
            case "refund.processed":
                await HandleRefundAsync(payload, ct);
                break;
            case "transfer.processed":
                await HandleTransferProcessedAsync(payload, ct);
                break;
            case "transfer.failed":
                await HandleTransferFailedAsync(payload, ct);
                break;
            default:
                logger.LogInformation("Webhook {EventType} acknowledged without action", eventType);
                break;
        }

        try
        {
            // Dedup row + state changes + outbox events commit atomically.
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // Unique index on EventId held against a racing duplicate delivery.
            if (await db.WebhookEvents.AsNoTracking().AnyAsync(e => e.EventId == eventId, ct))
                return Ok(new { status = "already processed" });
            throw;
        }

        return Ok(new { status = "processed" });
    }

    // ── refund.processed → ledger Debit + split reversed + Unenrolled (§1.7) ──
    private async Task HandleRefundAsync(JsonElement payload, CancellationToken ct)
    {
        var refund = payload.GetProperty("payload").GetProperty("refund").GetProperty("entity");
        var paymentId = refund.GetProperty("payment_id").GetString();

        var order = await db.Orders.Include(o => o.Split)
            .SingleOrDefaultAsync(o => o.RazorpayPaymentId == paymentId, ct);
        if (order is null || order.Status != OrderStatus.Verified)
        {
            logger.LogWarning("Refund webhook for unknown/unverified payment {PaymentId}", paymentId);
            return;
        }

        // Razorpay refunds can be PARTIAL — only a full refund revokes access.
        // Partials are surfaced for manual handling (Admin tooling lands at M8).
        var refundPaise = refund.TryGetProperty("amount", out var amt) ? amt.GetInt64() : 0;
        if (refundPaise < order.AmountSnapshotPaise)
        {
            logger.LogError("PARTIAL refund ({Refund} of {Total} paise) on order {OrderId} — no automatic revocation; needs Admin review",
                refundPaise, order.AmountSnapshotPaise, order.Id);
            return;
        }

        order.Status = OrderStatus.Refunded;
        if (order.Split is not null)
            order.Split.TransferStatus = TransferStatus.Reversed;

        // Ledger: only debit money the educator actually RECEIVED (Credit Settled);
        // an unsettled credit is simply reversed — they never owed anything back.
        var credit = await db.Ledger.SingleOrDefaultAsync(
            l => l.OrderId == order.Id && l.Type == LedgerType.Credit, ct);
        if (credit is { State: LedgerState.Settled })
        {
            db.Ledger.Add(new LedgerEntry
            {
                Id = Guid.NewGuid(),
                EducatorId = order.EducatorId,
                OrderId = order.Id,
                AmountPaise = order.Split?.EducatorSharePaise ?? 0,
                Type = LedgerType.Debit,
                State = LedgerState.Settled,
                CreatedAt = DateTimeOffset.UtcNow,
            });
        }
        else if (credit is not null)
        {
            credit.State = LedgerState.Reversed;
        }

        // Learning removes the enrollment; Chat/Media react at M6/M9 (§1.7).
        await publish.Publish(new Unenrolled(order.UserId, order.CourseId, order.Id), ct);

        logger.LogInformation("Refund processed for order {OrderId}: enrollment revocation published", order.Id);
    }

    // ── transfer.processed → split Transferred + ledger Credit Settled (§1.5) ──
    private async Task HandleTransferProcessedAsync(JsonElement payload, CancellationToken ct)
    {
        var transfer = payload.GetProperty("payload").GetProperty("transfer").GetProperty("entity");
        var transferId = transfer.GetProperty("id").GetString();
        var paymentId = transfer.GetProperty("source").GetString();

        var order = await db.Orders.Include(o => o.Split)
            .SingleOrDefaultAsync(o => o.RazorpayPaymentId == paymentId, ct);
        if (order?.Split is not { } split) return;

        if (split.TransferStatus != TransferStatus.Reversed)
        {
            split.TransferStatus = TransferStatus.Transferred;
            split.RouteTransferId ??= transferId;
            split.FailureReason = null;
            split.SettledAt ??= DateTimeOffset.UtcNow;
        }

        var credit = await db.Ledger.SingleOrDefaultAsync(
            l => l.OrderId == order.Id && l.Type == LedgerType.Credit, ct);
        if (credit is { State: LedgerState.Pending })
            credit.State = LedgerState.Settled;
    }

    // ── transfer.failed → split Failed (retry loop + Admin alert pick it up) ──
    private async Task HandleTransferFailedAsync(JsonElement payload, CancellationToken ct)
    {
        var transfer = payload.GetProperty("payload").GetProperty("transfer").GetProperty("entity");
        var paymentId = transfer.GetProperty("source").GetString();

        var order = await db.Orders.Include(o => o.Split)
            .SingleOrDefaultAsync(o => o.RazorpayPaymentId == paymentId, ct);
        if (order?.Split is not { } split || split.TransferStatus == TransferStatus.Reversed)
            return;

        split.TransferStatus = TransferStatus.Failed;
        split.FailureReason = "Razorpay reported transfer.failed (reconciled via webhook).";
        split.SettledAt = null;

        // Correct the optimistic settle: the transfer creation was accepted but the
        // money never moved — the educator is NOT paid (§1.5 Settled gate).
        var credit = await db.Ledger.SingleOrDefaultAsync(
            l => l.OrderId == order.Id && l.Type == LedgerType.Credit, ct);
        if (credit is { State: LedgerState.Settled })
            credit.State = LedgerState.Pending;

        logger.LogError("Route transfer FAILED (webhook) for order {OrderId} — educator {EducatorId} is owed {Paise} paise",
            order.Id, order.EducatorId, split.EducatorSharePaise);
    }
}
