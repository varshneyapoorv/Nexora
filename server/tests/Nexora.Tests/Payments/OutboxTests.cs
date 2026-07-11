using System.Net;
using System.Net.Http.Json;
using MassTransit;
using MassTransit.EntityFrameworkCoreIntegration;
using MassTransit.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Nexora.Contracts;
using Nexora.Payments.Infrastructure;
using Nexora.Tests.Catalog;

namespace Nexora.Tests.Payments;

/// <summary>Same factory, but with the EF transactional outbox wired exactly like
/// production (AddEntityFrameworkOutbox + UseBusOutbox) and the DELIVERY SERVICE
/// DISABLED — the "broker is down" scenario. If the bus-outbox decoration were
/// not attached, publishes would go straight to the in-memory bus and this
/// factory's tests would catch it.</summary>
public class PaymentsOutboxApiFactory : PaymentsApiFactory
{
    protected override void ConfigureBus(IBusRegistrationConfigurator bus) =>
        bus.AddEntityFrameworkOutbox<PaymentsDbContext>(o =>
        {
            o.UseSqlite();
            o.UseBusOutbox(b => b.DisableDeliveryService()); // broker "down": stage only
        });
}

/// <summary>The dual-write-hole test (external review, 2026-07-04): with the broker
/// unavailable, /verify must still COMMIT — and the event must be durably parked
/// in the outbox table, not lost and not published directly.</summary>
public class OutboxTests(PaymentsOutboxApiFactory factory) : IClassFixture<PaymentsOutboxApiFactory>
{
    [Fact]
    public async Task Verify_with_broker_down_commits_state_and_parks_PaymentVerified_in_the_outbox()
    {
        var educatorId = Guid.NewGuid();
        factory.Identity.Educators[educatorId] = new EducatorPayoutInfo(educatorId, "acc_route", "Approved");
        var courseId = Guid.NewGuid();
        factory.Catalog.Courses[courseId] = new CoursePurchaseInfo(
            courseId, educatorId, "Educator", "Outbox Course", 499m, "INR", IsPublished: true);

        var client = factory.CreateClient().AsUser(Guid.NewGuid(), role: "Student");
        var checkoutRes = await client.PostAsJsonAsync("/api/payments/checkout", new { courseId });
        checkoutRes.EnsureSuccessStatusCode();
        var checkout = (await checkoutRes.Content.ReadFromJsonAsync<CheckoutDto>())!;
        var paymentId = factory.Razorpay.CapturePayment(checkout.RazorpayOrderId, checkout.AmountPaise);

        var res = await client.PostAsJsonAsync("/api/payments/verify", new
        {
            razorpayOrderId = checkout.RazorpayOrderId,
            razorpayPaymentId = paymentId,
            razorpaySignature = PaymentsApiFactory.Sign(checkout.RazorpayOrderId, paymentId),
        });

        // The commit must succeed even though nothing can be delivered.
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PaymentsDbContext>();

        // State change and the event are in the SAME database, atomically:
        var order = await db.Orders.SingleAsync(o => o.Id == checkout.OrderId);
        Assert.Equal(Nexora.Payments.Domain.OrderStatus.Verified, order.Status);

        var outboxRows = await db.Set<OutboxMessage>().ToListAsync();
        var row = Assert.Single(outboxRows);
        Assert.Contains(nameof(PaymentVerified), row.MessageType);
        Assert.Contains(checkout.OrderId.ToString(), row.Body); // it's OUR event

        // And nothing bypassed the outbox to reach the bus directly.
        var harness = factory.Services.GetRequiredService<ITestHarness>();
        Assert.False(await harness.Published.Any<PaymentVerified>());
    }

    private record CheckoutDto(Guid OrderId, string RazorpayOrderId, string KeyId, long AmountPaise, string Currency, string CourseTitle);
}
