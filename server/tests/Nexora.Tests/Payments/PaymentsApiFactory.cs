using MassTransit;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Nexora.Contracts;
using Nexora.Payments.Api.Clients;
using Nexora.Payments.Api.Razorpay;
using Nexora.Payments.Infrastructure;
using Nexora.Tests.Catalog;

namespace Nexora.Tests.Payments;

/// <summary>Payments through the real pipeline: Sqlite in-memory, header-driven
/// Test auth, MassTransit test harness (captures published events), and fakes at
/// the two external seams (Razorpay API, internal Catalog/Identity reads). The
/// saga logic under test — HMAC, snapshot compare, split math, idempotency,
/// webhook dedup — is entirely ours and runs for real.</summary>
public class PaymentsApiFactory : WebApplicationFactory<PaymentsApiMarker>
{
    public const string KeySecret = "test_key_secret";
    public const string WebhookSecret = "test_webhook_secret";

    private readonly SqliteConnection _connection = new("DataSource=:memory:");

    public FakeRazorpayGateway Razorpay { get; } = new();
    public FakeCatalogClient Catalog { get; } = new();
    public FakeIdentityClient Identity { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing"); // skips Npgsql, RabbitMQ bus, retry loop, migrate

        builder.UseSetting("Razorpay:KeyId", "rzp_test_fake");
        builder.UseSetting("Razorpay:KeySecret", KeySecret);
        builder.UseSetting("Razorpay:WebhookSecret", WebhookSecret);
        builder.UseSetting("Razorpay:CommissionPct", "0.5");

        builder.ConfigureServices(services =>
        {
            _connection.Open();
            services.AddDbContext<PaymentsDbContext>(o => o.UseSqlite(_connection));

            using var sp = services.BuildServiceProvider();
            using var scope = sp.CreateScope();
            scope.ServiceProvider.GetRequiredService<PaymentsDbContext>().Database.EnsureCreated();
        });

        builder.ConfigureTestServices(services =>
        {
            // In-memory bus that records everything published (no RabbitMQ).
            services.AddMassTransitTestHarness(ConfigureBus);

            services.AddSingleton<IRazorpayGateway>(Razorpay);
            services.AddSingleton<CatalogClient>(Catalog);
            services.AddSingleton<IdentityClient>(Identity);

            services.Configure<AuthenticationOptions>(o =>
            {
                o.DefaultAuthenticateScheme = TestAuthHandler.Scheme;
                o.DefaultChallengeScheme = TestAuthHandler.Scheme;
                o.DefaultScheme = TestAuthHandler.Scheme;
            });
            services.AddAuthentication()
                .AddScheme<AuthenticationSchemeOptions, TestAuthHandler>(TestAuthHandler.Scheme, _ => { });
        });
    }

    /// <summary>Override to add outbox/consumers to the harness (see OutboxTests).</summary>
    protected virtual void ConfigureBus(IBusRegistrationConfigurator bus) { }

    /// <summary>The signature Razorpay's checkout would produce for our test secret.</summary>
    public static string Sign(string razorpayOrderId, string razorpayPaymentId) =>
        RazorpaySignature.Hmac($"{razorpayOrderId}|{razorpayPaymentId}", KeySecret);

    /// <summary>A webhook body signed the way Razorpay signs deliveries.</summary>
    public static string SignWebhook(string rawBody) =>
        RazorpaySignature.Hmac(rawBody, WebhookSecret);

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        _connection.Dispose();
    }
}

/// <summary>Controllable Razorpay: orders auto-succeed; payments are whatever the
/// test registers (amount tampering, wrong status…); transfers can be told to fail.</summary>
public sealed class FakeRazorpayGateway : IRazorpayGateway
{
    private int _seq;
    public Dictionary<string, RazorpayPayment> Payments { get; } = [];
    public List<(string Id, string PaymentId, string Account, long AmountPaise)> Transfers { get; } = [];
    public bool FailTransfers { get; set; }
    /// <summary>Razorpay ACCEPTS the transfer but the HTTP response is lost —
    /// the double-payout shape from the external review.</summary>
    public bool LoseResponseAfterCreate { get; set; }

    public Task<string> CreateOrderAsync(long amountPaise, string currency, string receipt, CancellationToken ct) =>
        Task.FromResult($"order_test_{Interlocked.Increment(ref _seq)}");

    public Task<RazorpayPayment> GetPaymentAsync(string paymentId, CancellationToken ct) =>
        Payments.TryGetValue(paymentId, out var p)
            ? Task.FromResult(p)
            : throw new RazorpayApiException($"payment {paymentId} not found");

    public Task<string> CreateTransferAsync(string paymentId, string linkedAccountId, long amountPaise, string currency, CancellationToken ct)
    {
        if (FailTransfers)
            throw new RazorpayApiException("simulated transfer failure (KYC lapsed)");
        var id = $"trf_test_{Interlocked.Increment(ref _seq)}";
        Transfers.Add((id, paymentId, linkedAccountId, amountPaise));
        if (LoseResponseAfterCreate)
            throw new RazorpayApiException("simulated network timeout AFTER Razorpay accepted the transfer");
        return Task.FromResult(id);
    }

    public Task<IReadOnlyList<RazorpayTransfer>> GetTransfersAsync(string paymentId, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<RazorpayTransfer>>(
            [.. Transfers.Where(t => t.PaymentId == paymentId)
                .Select(t => new RazorpayTransfer(t.Id, t.AmountPaise, "processed"))]);

    /// <summary>Registers the captured payment a test's /verify call will look up.</summary>
    public string CapturePayment(string razorpayOrderId, long amountPaise, string currency = "INR", string status = "captured")
    {
        var id = $"pay_test_{Interlocked.Increment(ref _seq)}";
        Payments[id] = new RazorpayPayment(id, razorpayOrderId, amountPaise, status, currency);
        return id;
    }
}

public sealed class FakeCatalogClient() : CatalogClient(new HttpClient())
{
    public Dictionary<Guid, CoursePurchaseInfo> Courses { get; } = [];

    public override Task<CoursePurchaseInfo?> GetCourseAsync(Guid courseId, CancellationToken ct) =>
        Task.FromResult(Courses.GetValueOrDefault(courseId));
}

public sealed class FakeIdentityClient() : IdentityClient(new HttpClient())
{
    public Dictionary<Guid, EducatorPayoutInfo> Educators { get; } = [];
    public bool ThrowOnLookup { get; set; } // simulates Identity being down

    public override Task<EducatorPayoutInfo?> GetEducatorPayoutAsync(Guid educatorId, CancellationToken ct) =>
        ThrowOnLookup
            ? throw new HttpRequestException("identity unreachable (simulated outage)")
            : Task.FromResult(Educators.GetValueOrDefault(educatorId));
}
