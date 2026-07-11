using System.Net;
using System.Net.Http.Json;
using System.Text;
using MassTransit.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Nexora.Contracts;
using Nexora.Payments.Domain;
using Nexora.Payments.Infrastructure;
using Nexora.Tests.Catalog;

namespace Nexora.Tests.Payments;

/// <summary>The §12 / hardened-§3 payment battery: signature, snapshot, split,
/// idempotency, transfer state machine, webhook dedup, refund revocation.</summary>
public class PaymentSagaTests : IClassFixture<PaymentsApiFactory>
{
    private readonly PaymentsApiFactory _factory;
    private readonly Guid _educatorId = Guid.NewGuid();

    public PaymentSagaTests(PaymentsApiFactory factory)
    {
        _factory = factory;
        _factory.Identity.Educators[_educatorId] =
            new EducatorPayoutInfo(_educatorId, "acc_test_route", "Approved");
    }

    private Guid AddCourse(decimal price = 499m)
    {
        var id = Guid.NewGuid();
        _factory.Catalog.Courses[id] = new CoursePurchaseInfo(
            id, _educatorId, "Seed Educator", "Test Course", price, "INR", IsPublished: true);
        return id;
    }

    private record CheckoutDto(Guid OrderId, string RazorpayOrderId, string KeyId, long AmountPaise, string Currency, string CourseTitle);

    private async Task<CheckoutDto> CheckoutAsync(HttpClient client, Guid courseId)
    {
        var res = await client.PostAsJsonAsync("/api/payments/checkout", new { courseId });
        res.EnsureSuccessStatusCode();
        return (await res.Content.ReadFromJsonAsync<CheckoutDto>())!;
    }

    // ── checkout ─────────────────────────────────────────────────────────────

    [Fact]
    public async Task Checkout_without_token_is_401()
    {
        var res = await _factory.CreateClient()
            .PostAsJsonAsync("/api/payments/checkout", new { courseId = Guid.NewGuid() });
        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
    }

    [Fact]
    public async Task Checkout_snapshots_price_and_creates_razorpay_order()
    {
        var courseId = AddCourse(price: 799m);
        var client = _factory.CreateClient().AsUser(Guid.NewGuid(), role: "Student");

        var checkout = await CheckoutAsync(client, courseId);

        Assert.Equal(79900, checkout.AmountPaise); // paise snapshot
        Assert.StartsWith("order_test_", checkout.RazorpayOrderId);

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PaymentsDbContext>();
        var order = await db.Orders.SingleAsync(o => o.Id == checkout.OrderId);
        Assert.Equal(79900, order.AmountSnapshotPaise);
        Assert.Equal(0.5m, order.CommissionPct); // server config, not client input
    }

    // ── verify: signature (P2) ───────────────────────────────────────────────

    [Fact]
    public async Task Verify_with_tampered_signature_is_401_and_changes_nothing()
    {
        var courseId = AddCourse();
        var client = _factory.CreateClient().AsUser(Guid.NewGuid(), role: "Student");
        var checkout = await CheckoutAsync(client, courseId);
        var paymentId = _factory.Razorpay.CapturePayment(checkout.RazorpayOrderId, checkout.AmountPaise);

        var res = await client.PostAsJsonAsync("/api/payments/verify", new
        {
            razorpayOrderId = checkout.RazorpayOrderId,
            razorpayPaymentId = paymentId,
            razorpaySignature = "deadbeef" + PaymentsApiFactory.Sign(checkout.RazorpayOrderId, paymentId)[8..],
        });

        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PaymentsDbContext>();
        var order = await db.Orders.SingleAsync(o => o.Id == checkout.OrderId);
        Assert.Equal(OrderStatus.Created, order.Status);
        Assert.False(await db.Splits.AnyAsync(s => s.OrderId == checkout.OrderId));
    }

    // ── verify: amount vs snapshot (P1) ─────────────────────────────────────

    [Fact]
    public async Task Verify_with_captured_amount_not_matching_snapshot_is_409()
    {
        var courseId = AddCourse(price: 499m);
        var client = _factory.CreateClient().AsUser(Guid.NewGuid(), role: "Student");
        var checkout = await CheckoutAsync(client, courseId);
        // Attacker paid 1 rupee, not the snapshot.
        var paymentId = _factory.Razorpay.CapturePayment(checkout.RazorpayOrderId, 100);

        var res = await client.PostAsJsonAsync("/api/payments/verify", new
        {
            razorpayOrderId = checkout.RazorpayOrderId,
            razorpayPaymentId = paymentId,
            razorpaySignature = PaymentsApiFactory.Sign(checkout.RazorpayOrderId, paymentId),
        });

        Assert.Equal(HttpStatusCode.Conflict, res.StatusCode);
    }

    [Fact]
    public async Task Price_edit_after_order_creation_does_not_affect_verify()
    {
        var courseId = AddCourse(price: 499m);
        var client = _factory.CreateClient().AsUser(Guid.NewGuid(), role: "Student");
        var checkout = await CheckoutAsync(client, courseId);

        // Educator doubles the price AFTER the order exists.
        _factory.Catalog.Courses[courseId] = _factory.Catalog.Courses[courseId] with { Price = 999m };

        // The student captured the SNAPSHOT amount — verify must succeed against it.
        var paymentId = _factory.Razorpay.CapturePayment(checkout.RazorpayOrderId, checkout.AmountPaise);
        var res = await client.PostAsJsonAsync("/api/payments/verify", new
        {
            razorpayOrderId = checkout.RazorpayOrderId,
            razorpayPaymentId = paymentId,
            razorpaySignature = PaymentsApiFactory.Sign(checkout.RazorpayOrderId, paymentId),
        });

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
    }

    // ── verify: split + ledger + event + transfer (P5/P6, §1.4) ─────────────

    [Fact]
    public async Task Valid_verify_splits_50_50_settles_transfer_and_publishes_PaymentVerified_once()
    {
        var courseId = AddCourse(price: 499m);
        var userId = Guid.NewGuid();
        var client = _factory.CreateClient().AsUser(userId, role: "Student");
        var checkout = await CheckoutAsync(client, courseId);
        var paymentId = _factory.Razorpay.CapturePayment(checkout.RazorpayOrderId, checkout.AmountPaise);

        var verify = new
        {
            razorpayOrderId = checkout.RazorpayOrderId,
            razorpayPaymentId = paymentId,
            razorpaySignature = PaymentsApiFactory.Sign(checkout.RazorpayOrderId, paymentId),
        };
        var res = await client.PostAsJsonAsync("/api/payments/verify", verify);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);

        // Idempotent replay — same result, no double work (§1.4).
        var replay = await client.PostAsJsonAsync("/api/payments/verify", verify);
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PaymentsDbContext>();

        var split = await db.Splits.SingleAsync(s => s.OrderId == checkout.OrderId); // Single = exactly one
        Assert.Equal(24950, split.EducatorSharePaise);
        Assert.Equal(24950, split.PlatformCommissionPaise);
        Assert.Equal(checkout.AmountPaise, split.EducatorSharePaise + split.PlatformCommissionPaise); // P6
        Assert.Equal(TransferStatus.Transferred, split.TransferStatus);

        var credit = await db.Ledger.SingleAsync(l => l.OrderId == checkout.OrderId && l.Type == LedgerType.Credit);
        Assert.Equal(LedgerState.Settled, credit.State); // settled because transfer succeeded

        Assert.Single(_factory.Razorpay.Transfers.Where(t => t.PaymentId == paymentId));

        var harness = _factory.Services.GetRequiredService<ITestHarness>();
        var events = await harness.Published.SelectAsync<PaymentVerified>(
            e => e.Context.Message.OrderId == checkout.OrderId).ToListAsync();
        var evt = Assert.Single(events).Context.Message; // exactly one despite the replay
        Assert.Equal(userId, evt.UserId);
        Assert.Equal(499m, evt.Amount);
    }

    // ── transfer failure decoupled from verification (§1.1/§1.5) ────────────

    [Fact]
    public async Task Transfer_failure_parks_split_as_Failed_but_verify_still_succeeds()
    {
        var courseId = AddCourse();
        var client = _factory.CreateClient().AsUser(Guid.NewGuid(), role: "Student");
        var checkout = await CheckoutAsync(client, courseId);
        var paymentId = _factory.Razorpay.CapturePayment(checkout.RazorpayOrderId, checkout.AmountPaise);

        _factory.Razorpay.FailTransfers = true;
        try
        {
            var res = await client.PostAsJsonAsync("/api/payments/verify", new
            {
                razorpayOrderId = checkout.RazorpayOrderId,
                razorpayPaymentId = paymentId,
                razorpaySignature = PaymentsApiFactory.Sign(checkout.RazorpayOrderId, paymentId),
            });

            Assert.Equal(HttpStatusCode.OK, res.StatusCode); // enrollment is NOT blocked

            using var scope = _factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<PaymentsDbContext>();
            var split = await db.Splits.SingleAsync(s => s.OrderId == checkout.OrderId);
            Assert.Equal(TransferStatus.Failed, split.TransferStatus);
            Assert.NotNull(split.FailureReason);

            var credit = await db.Ledger.SingleAsync(l => l.OrderId == checkout.OrderId && l.Type == LedgerType.Credit);
            Assert.Equal(LedgerState.Pending, credit.State); // never reported as paid
        }
        finally
        {
            _factory.Razorpay.FailTransfers = false;
        }
    }

    // ── webhooks: signature + dedup (P4) + refund (P7) ───────────────────────

    [Fact]
    public async Task Webhook_with_invalid_signature_is_401()
    {
        var body = """{"event":"refund.processed","payload":{}}""";
        var req = new HttpRequestMessage(HttpMethod.Post, "/api/payments/webhook")
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        };
        req.Headers.Add("X-Razorpay-Signature", "not-a-real-signature");
        req.Headers.Add("X-Razorpay-Event-Id", $"evt_{Guid.NewGuid():N}");

        var res = await _factory.CreateClient().SendAsync(req);
        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
    }

    [Fact]
    public async Task Refund_webhook_revokes_publishes_Unenrolled_and_dedupes_duplicates()
    {
        // A fully verified order first.
        var courseId = AddCourse(price: 300m);
        var userId = Guid.NewGuid();
        var client = _factory.CreateClient().AsUser(userId, role: "Student");
        var checkout = await CheckoutAsync(client, courseId);
        var paymentId = _factory.Razorpay.CapturePayment(checkout.RazorpayOrderId, checkout.AmountPaise);
        (await client.PostAsJsonAsync("/api/payments/verify", new
        {
            razorpayOrderId = checkout.RazorpayOrderId,
            razorpayPaymentId = paymentId,
            razorpaySignature = PaymentsApiFactory.Sign(checkout.RazorpayOrderId, paymentId),
        })).EnsureSuccessStatusCode();

        var body = System.Text.Json.JsonSerializer.Serialize(new
        {
            @event = "refund.processed",
            payload = new { refund = new { entity = new { id = "rfnd_1", payment_id = paymentId, amount = 30000 } } }, // FULL refund
        });
        var eventId = $"evt_{Guid.NewGuid():N}";

        async Task<HttpResponseMessage> DeliverAsync()
        {
            var req = new HttpRequestMessage(HttpMethod.Post, "/api/payments/webhook")
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json"),
            };
            req.Headers.Add("X-Razorpay-Signature", PaymentsApiFactory.SignWebhook(body));
            req.Headers.Add("X-Razorpay-Event-Id", eventId); // SAME id → duplicate delivery
            return await _factory.CreateClient().SendAsync(req);
        }

        (await DeliverAsync()).EnsureSuccessStatusCode();
        (await DeliverAsync()).EnsureSuccessStatusCode(); // at-least-once replay

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PaymentsDbContext>();
        var order = await db.Orders.SingleAsync(o => o.Id == checkout.OrderId);
        Assert.Equal(OrderStatus.Refunded, order.Status);

        // Deduped: exactly ONE debit despite two deliveries (unique EventId held).
        var debit = await db.Ledger.SingleAsync(l => l.OrderId == checkout.OrderId && l.Type == LedgerType.Debit);
        Assert.Equal(15000, debit.AmountPaise); // the educator share of ₹300 (50%)
        var split = await db.Splits.SingleAsync(s => s.OrderId == checkout.OrderId);
        Assert.Equal(TransferStatus.Reversed, split.TransferStatus);

        var harness = _factory.Services.GetRequiredService<ITestHarness>();
        var events = await harness.Published.SelectAsync<Unenrolled>(
            e => e.Context.Message.OrderId == checkout.OrderId).ToListAsync();
        var evt = Assert.Single(events).Context.Message;
        Assert.Equal(userId, evt.UserId);
        Assert.Equal(courseId, evt.CourseId);
    }

    // ── qa-agent regression fixes (M5 review findings 1–3) ──────────────────

    [Fact]
    public async Task Identity_outage_during_transfer_parks_split_as_Failed_not_Pending()
    {
        var courseId = AddCourse();
        var client = _factory.CreateClient().AsUser(Guid.NewGuid(), role: "Student");
        var checkout = await CheckoutAsync(client, courseId);
        var paymentId = _factory.Razorpay.CapturePayment(checkout.RazorpayOrderId, checkout.AmountPaise);

        _factory.Identity.ThrowOnLookup = true; // NOT a RazorpayApiException path
        try
        {
            var res = await client.PostAsJsonAsync("/api/payments/verify", new
            {
                razorpayOrderId = checkout.RazorpayOrderId,
                razorpayPaymentId = paymentId,
                razorpaySignature = PaymentsApiFactory.Sign(checkout.RazorpayOrderId, paymentId),
            });

            Assert.Equal(HttpStatusCode.OK, res.StatusCode); // never a 500 after money moved

            using var scope = _factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<PaymentsDbContext>();
            var split = await db.Splits.SingleAsync(s => s.OrderId == checkout.OrderId);
            // Failed (visible to retry sweep + alert), NOT silently stranded Pending.
            Assert.Equal(TransferStatus.Failed, split.TransferStatus);
        }
        finally
        {
            _factory.Identity.ThrowOnLookup = false;
        }
    }

    [Fact]
    public async Task Transfer_failed_webhook_reverts_the_optimistically_settled_credit()
    {
        // Fully verified order — fake transfer succeeded, credit optimistically Settled.
        var courseId = AddCourse(price: 200m);
        var client = _factory.CreateClient().AsUser(Guid.NewGuid(), role: "Student");
        var checkout = await CheckoutAsync(client, courseId);
        var paymentId = _factory.Razorpay.CapturePayment(checkout.RazorpayOrderId, checkout.AmountPaise);
        (await client.PostAsJsonAsync("/api/payments/verify", new
        {
            razorpayOrderId = checkout.RazorpayOrderId,
            razorpayPaymentId = paymentId,
            razorpaySignature = PaymentsApiFactory.Sign(checkout.RazorpayOrderId, paymentId),
        })).EnsureSuccessStatusCode();

        // Razorpay reconciles: the transfer actually FAILED.
        var body = System.Text.Json.JsonSerializer.Serialize(new
        {
            @event = "transfer.failed",
            payload = new { transfer = new { entity = new { id = "trf_x", source = paymentId } } },
        });
        var req = new HttpRequestMessage(HttpMethod.Post, "/api/payments/webhook")
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        };
        req.Headers.Add("X-Razorpay-Signature", PaymentsApiFactory.SignWebhook(body));
        req.Headers.Add("X-Razorpay-Event-Id", $"evt_{Guid.NewGuid():N}");
        (await _factory.CreateClient().SendAsync(req)).EnsureSuccessStatusCode();

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PaymentsDbContext>();
        var split = await db.Splits.SingleAsync(s => s.OrderId == checkout.OrderId);
        Assert.Equal(TransferStatus.Failed, split.TransferStatus);
        var credit = await db.Ledger.SingleAsync(l => l.OrderId == checkout.OrderId && l.Type == LedgerType.Credit);
        Assert.Equal(LedgerState.Pending, credit.State); // educator NOT reported as paid
    }

    [Fact]
    public async Task Second_payment_for_the_same_course_is_409_not_a_double_charge()
    {
        var courseId = AddCourse();
        var userId = Guid.NewGuid();
        var client = _factory.CreateClient().AsUser(userId, role: "Student");

        // Two tabs: two Created orders before either verify.
        var first = await CheckoutAsync(client, courseId);
        var second = await CheckoutAsync(client, courseId);

        var pay1 = _factory.Razorpay.CapturePayment(first.RazorpayOrderId, first.AmountPaise);
        (await client.PostAsJsonAsync("/api/payments/verify", new
        {
            razorpayOrderId = first.RazorpayOrderId,
            razorpayPaymentId = pay1,
            razorpaySignature = PaymentsApiFactory.Sign(first.RazorpayOrderId, pay1),
        })).EnsureSuccessStatusCode();

        var pay2 = _factory.Razorpay.CapturePayment(second.RazorpayOrderId, second.AmountPaise);
        var res = await client.PostAsJsonAsync("/api/payments/verify", new
        {
            razorpayOrderId = second.RazorpayOrderId,
            razorpayPaymentId = pay2,
            razorpaySignature = PaymentsApiFactory.Sign(second.RazorpayOrderId, pay2),
        });

        Assert.Equal(HttpStatusCode.Conflict, res.StatusCode); // no second split/transfer
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PaymentsDbContext>();
        Assert.False(await db.Splits.AnyAsync(s => s.OrderId == second.OrderId));
    }

    [Fact]
    public async Task Lost_transfer_response_is_adopted_on_retry_not_paid_twice()
    {
        var courseId = AddCourse();
        var client = _factory.CreateClient().AsUser(Guid.NewGuid(), role: "Student");
        var checkout = await CheckoutAsync(client, courseId);
        var paymentId = _factory.Razorpay.CapturePayment(checkout.RazorpayOrderId, checkout.AmountPaise);

        // Attempt 1: Razorpay ACCEPTS the transfer but our response is lost.
        _factory.Razorpay.LoseResponseAfterCreate = true;
        try
        {
            (await client.PostAsJsonAsync("/api/payments/verify", new
            {
                razorpayOrderId = checkout.RazorpayOrderId,
                razorpayPaymentId = paymentId,
                razorpaySignature = PaymentsApiFactory.Sign(checkout.RazorpayOrderId, paymentId),
            })).EnsureSuccessStatusCode();
        }
        finally
        {
            _factory.Razorpay.LoseResponseAfterCreate = false;
        }

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PaymentsDbContext>();
            var parked = await db.Splits.SingleAsync(s => s.OrderId == checkout.OrderId);
            Assert.Equal(TransferStatus.Failed, parked.TransferStatus); // parked for retry

            // Attempt 2 (what the retry sweep runs): must ADOPT, not re-create.
            var transfers = scope.ServiceProvider.GetRequiredService<Nexora.Payments.Api.Services.TransferService>();
            await transfers.AttemptTransferAsync(checkout.OrderId, CancellationToken.None);
        }

        using var verifyScope = _factory.Services.CreateScope();
        var db2 = verifyScope.ServiceProvider.GetRequiredService<PaymentsDbContext>();
        var split = await db2.Splits.SingleAsync(s => s.OrderId == checkout.OrderId);
        Assert.Equal(TransferStatus.Transferred, split.TransferStatus);
        Assert.NotNull(split.RouteTransferId);
        // The educator was paid exactly ONCE.
        Assert.Single(_factory.Razorpay.Transfers.Where(t => t.PaymentId == paymentId));
    }

    [Fact]
    public async Task Database_rejects_a_second_Verified_order_for_the_same_user_and_course()
    {
        // The partial unique index is the backstop for the read-then-act race the
        // 409 guard can't close (external review finding, 2026-07-04).
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PaymentsDbContext>();
        var (userId, courseId) = (Guid.NewGuid(), Guid.NewGuid());

        Order NewVerified() => new()
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            CourseId = courseId,
            EducatorId = _educatorId,
            AmountSnapshotPaise = 49900,
            CommissionPct = 0.5m,
            RazorpayOrderId = $"order_dbtest_{Guid.NewGuid():N}",
            Status = OrderStatus.Verified,
            CreatedAt = DateTimeOffset.UtcNow,
        };

        db.Orders.Add(NewVerified());
        await db.SaveChangesAsync();

        db.Orders.Add(NewVerified());
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }

    [Fact]
    public async Task Cannot_checkout_a_suspended_educators_course()
    {
        // review #7 — suspension must stop new monetization.
        var suspendedEducator = Guid.NewGuid();
        _factory.Identity.Educators[suspendedEducator] =
            new EducatorPayoutInfo(suspendedEducator, "acc_x", "Suspended");
        var courseId = Guid.NewGuid();
        _factory.Catalog.Courses[courseId] = new CoursePurchaseInfo(
            courseId, suspendedEducator, "Suspended Edu", "Course", 499m, "INR", IsPublished: true);

        var res = await _factory.CreateClient().AsUser(Guid.NewGuid(), role: "Student")
            .PostAsJsonAsync("/api/payments/checkout", new { courseId });

        Assert.Equal(HttpStatusCode.Conflict, res.StatusCode);
    }

    [Fact]
    public async Task Cannot_verify_someone_elses_order()
    {
        var courseId = AddCourse();
        var owner = _factory.CreateClient().AsUser(Guid.NewGuid(), role: "Student");
        var checkout = await CheckoutAsync(owner, courseId);
        var paymentId = _factory.Razorpay.CapturePayment(checkout.RazorpayOrderId, checkout.AmountPaise);

        var attacker = _factory.CreateClient().AsUser(Guid.NewGuid(), role: "Student");
        var res = await attacker.PostAsJsonAsync("/api/payments/verify", new
        {
            razorpayOrderId = checkout.RazorpayOrderId,
            razorpayPaymentId = paymentId,
            razorpaySignature = PaymentsApiFactory.Sign(checkout.RazorpayOrderId, paymentId),
        });

        Assert.Equal(HttpStatusCode.NotFound, res.StatusCode); // no oracle
    }
}
