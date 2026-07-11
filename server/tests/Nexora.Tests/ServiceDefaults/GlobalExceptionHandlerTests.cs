using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Nexora.Tests.ServiceDefaults;

/// <summary>The platform safety net (api-design-rules.md "Errors"): an unhandled
/// exception becomes a consistent RFC-7807 500 with a correlation id and NO
/// stack-trace/message leak. Exercised through a real ASP.NET pipeline wired the
/// same way AddServiceDefaults wires it, so it tests the actual handler.</summary>
public class GlobalExceptionHandlerTests
{
    private static async Task<HttpClient> ClientAsync()
    {
        var host = await new HostBuilder()
            .ConfigureWebHost(web => web
                .UseTestServer()
                .ConfigureServices(s =>
                {
                    s.AddProblemDetails(o => o.CustomizeProblemDetails = ctx =>
                        ctx.ProblemDetails.Extensions["correlationId"] =
                            System.Diagnostics.Activity.Current?.TraceId.ToString() ?? ctx.HttpContext.TraceIdentifier);
                    s.AddExceptionHandler<GlobalExceptionHandler>();
                })
                .Configure(app =>
                {
                    app.UseExceptionHandler();
                    app.Run(ctx => throw new InvalidOperationException(
                        "SECRET-DB-PASSWORD-leak-canary")); // must never reach the client
                }))
            .StartAsync();
        return host.GetTestClient();
    }

    private static async Task<HttpClient> ClientThatThrowsAsync(Exception toThrow)
    {
        var host = await new HostBuilder()
            .ConfigureWebHost(web => web
                .UseTestServer()
                .ConfigureServices(s =>
                {
                    s.AddProblemDetails();
                    s.AddExceptionHandler<GlobalExceptionHandler>();
                })
                .Configure(app =>
                {
                    app.UseExceptionHandler();
                    app.Run(_ => throw toThrow);
                }))
            .StartAsync();
        return host.GetTestClient();
    }

    [Fact]
    public async Task Oversized_request_maps_to_413_not_500()
    {
        // Kestrel throws BadHttpRequestException(413) when the body exceeds the cap (S5).
        var client = await ClientThatThrowsAsync(new BadHttpRequestException("too large", StatusCodes.Status413PayloadTooLarge));
        var res = await client.GetAsync("/x");
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, res.StatusCode); // 413, not a masked 500
    }

    [Fact]
    public async Task Unhandled_exception_becomes_a_500_problem_details_with_correlation_id_and_no_leak()
    {
        var client = await ClientAsync();

        var res = await client.GetAsync("/anything");

        Assert.Equal(HttpStatusCode.InternalServerError, res.StatusCode);
        Assert.Equal("application/problem+json", res.Content.Headers.ContentType?.MediaType);

        var body = await res.Content.ReadAsStringAsync();
        // The exception message / stack must NEVER reach the client (no secret leak).
        Assert.DoesNotContain("SECRET-DB-PASSWORD-leak-canary", body);
        Assert.DoesNotContain("InvalidOperationException", body);
        Assert.DoesNotContain("at ", body); // no stack frames

        using var doc = JsonDocument.Parse(body);
        var root = doc.RootElement;
        Assert.Equal(500, root.GetProperty("status").GetInt32());
        Assert.Equal("An unexpected error occurred.", root.GetProperty("title").GetString());
        // Correlation id present so a client can quote it and support can find the log.
        Assert.False(string.IsNullOrWhiteSpace(root.GetProperty("correlationId").GetString()));
    }
}
