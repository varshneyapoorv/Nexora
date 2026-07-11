using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Nexora.Payments.Domain;
using Nexora.Payments.Infrastructure;
using Nexora.Tests.Catalog;

namespace Nexora.Tests.Payments;

/// <summary>M8 dashboards: educator earnings are JWT-scoped (an educator only ever
/// sees their own), admin revenue aggregates everything, and the role gates hold.</summary>
public class DashboardTests(PaymentsApiFactory factory) : IClassFixture<PaymentsApiFactory>
{
    private record CourseLine(Guid CourseId, string CourseTitle, int Students, decimal Gross);
    private record EducatorDashboard(string Currency, int TotalStudents, int TotalEnrolments, decimal GrossEarned,
        decimal PendingPayout, decimal SettledPayout, int FailedTransfers, List<CourseLine> Courses);
    private record AdminRevenue(string Currency, int VerifiedOrders, decimal Gmv, decimal PlatformCommission,
        decimal EducatorPayouts, int FailedTransfers, int Refunds);

    private async Task SeedVerifiedOrderAsync(Guid educatorId, Guid courseId, string title,
        long sharePaise, long commissionPaise, TransferStatus transfer,
        OrderStatus status = OrderStatus.Verified, Guid? buyerId = null)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PaymentsDbContext>();
        var orderId = Guid.NewGuid();
        db.Orders.Add(new Order
        {
            Id = orderId, UserId = buyerId ?? Guid.NewGuid(), CourseId = courseId, EducatorId = educatorId,
            AmountSnapshotPaise = sharePaise + commissionPaise, Currency = "INR", CommissionPct = 0.5m,
            CourseTitle = title, RazorpayOrderId = $"order_{Guid.NewGuid():N}", Status = status,
            CreatedAt = DateTimeOffset.UtcNow,
            Split = new Split
            {
                Id = Guid.NewGuid(), OrderId = orderId,
                PlatformCommissionPaise = commissionPaise, EducatorSharePaise = sharePaise,
                TransferStatus = transfer, CreatedAt = DateTimeOffset.UtcNow,
            },
        });
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task Educator_dashboard_is_scoped_to_the_caller_and_totals_are_correct()
    {
        var me = Guid.NewGuid();
        var other = Guid.NewGuid();
        var courseA = Guid.NewGuid();
        var courseB = Guid.NewGuid();

        // Two buyers: U1 buys course A (settled) AND course B (failed); U2 buys course A (pending).
        var u1 = Guid.NewGuid();
        var u2 = Guid.NewGuid();
        await SeedVerifiedOrderAsync(me, courseA, "Course A", 24950, 24950, TransferStatus.Transferred, buyerId: u1);
        await SeedVerifiedOrderAsync(me, courseA, "Course A", 24950, 24950, TransferStatus.Pending, buyerId: u2);
        await SeedVerifiedOrderAsync(me, courseB, "Course B", 10000, 10000, TransferStatus.Failed, buyerId: u1);
        // Another educator's sale must NOT appear in my dashboard.
        await SeedVerifiedOrderAsync(other, Guid.NewGuid(), "Not Mine", 99999, 1, TransferStatus.Transferred);

        var client = factory.CreateClient().AsUser(me, role: "Educator", educatorStatus: "Approved");
        var dash = await client.GetFromJsonAsync<EducatorDashboard>("/api/payments/educator/dashboard");

        Assert.Equal(2, dash!.TotalStudents);                        // DISTINCT buyers {u1, u2}
        Assert.Equal(3, dash.TotalEnrolments);                       // 3 sales
        Assert.Equal(599.00m, dash.GrossEarned);                     // (24950+24950+10000)/100
        Assert.Equal(349.50m, dash.PendingPayout);                   // pending 24950 + failed 10000
        Assert.Equal(249.50m, dash.SettledPayout);                   // transferred 24950
        Assert.Equal(1, dash.FailedTransfers);
        Assert.Equal(2, dash.Courses.Count);
        Assert.Equal(2, dash.Courses.Single(c => c.CourseId == courseA).Students);
        Assert.DoesNotContain(dash.Courses, c => c.CourseTitle == "Not Mine"); // scoping
    }

    [Fact]
    public async Task A_fresh_educator_sees_zero_not_someone_elses_numbers()
    {
        var dash = await factory.CreateClient().AsUser(Guid.NewGuid(), role: "Educator", educatorStatus: "Approved")
            .GetFromJsonAsync<EducatorDashboard>("/api/payments/educator/dashboard");
        Assert.Equal(0, dash!.TotalStudents);
        Assert.Empty(dash.Courses);
    }

    [Fact]
    public async Task Student_is_forbidden_from_the_educator_dashboard()
    {
        var res = await factory.CreateClient().AsUser(Guid.NewGuid(), role: "Student")
            .GetAsync("/api/payments/educator/dashboard");
        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
    }

    [Fact]
    public async Task Admin_revenue_is_admin_only_and_aggregates_across_educators()
    {
        await SeedVerifiedOrderAsync(Guid.NewGuid(), Guid.NewGuid(), "X", 30000, 30000, TransferStatus.Transferred);
        await SeedVerifiedOrderAsync(Guid.NewGuid(), Guid.NewGuid(), "Y", 20000, 20000, TransferStatus.Failed);
        await SeedVerifiedOrderAsync(Guid.NewGuid(), Guid.NewGuid(), "R", 5000, 5000, TransferStatus.Reversed, OrderStatus.Refunded);

        // Gates: anonymous 401, student/educator 403.
        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.CreateClient().GetAsync("/api/payments/admin/revenue")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await factory.CreateClient().AsUser(Guid.NewGuid(), role: "Educator", educatorStatus: "Approved").GetAsync("/api/payments/admin/revenue")).StatusCode);

        var rev = await factory.CreateClient().AsUser(Guid.NewGuid(), role: "Admin")
            .GetFromJsonAsync<AdminRevenue>("/api/payments/admin/revenue");

        // Refunded order excluded from verified aggregates; counted as a refund.
        Assert.True(rev!.VerifiedOrders >= 2);
        Assert.True(rev.FailedTransfers >= 1);
        Assert.True(rev.Refunds >= 1);
        Assert.True(rev.Gmv >= 1000.00m); // 60000 + 40000 paise from the two verified above
    }
}
