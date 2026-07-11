using System.Diagnostics;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace Microsoft.Extensions.Hosting;

/// <summary>
/// Platform-wide safety net (api-design-rules.md "Errors" contract): any exception
/// that escapes a controller becomes a consistent RFC-7807 ProblemDetails 500 —
/// never a bare 500 and never a stack trace / message leaked to the client. The
/// full exception is logged server-side with a correlation id (the trace id) so a
/// failed call is findable in logs/OTel without exposing anything to the caller.
///
/// Expected errors stay where they belong — controllers still return their own
/// 400/401/403/404/409/422 ProblemDetails. This only catches the unexpected.
/// </summary>
public sealed class GlobalExceptionHandler(
    IProblemDetailsService problemDetailsService,
    ILogger<GlobalExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken ct)
    {
        // Client went away mid-request — there's no one to respond to.
        if (exception is OperationCanceledException && httpContext.RequestAborted.IsCancellationRequested)
            return true;

        var correlationId = Activity.Current?.TraceId.ToString() ?? httpContext.TraceIdentifier;

        // Framework request errors (oversized body → 413, malformed → 400) carry
        // their own status — honor it instead of masking as a 500 (S5).
        var (status, title) = exception is BadHttpRequestException bad
            ? (bad.StatusCode, "Request rejected.")
            : (StatusCodes.Status500InternalServerError, "An unexpected error occurred.");

        // 5xx is a real fault (log loud); 4xx is caller error (log quietly).
        if (status >= 500)
            logger.LogError(exception, "Unhandled exception {CorrelationId} on {Method} {Path}",
                correlationId, httpContext.Request.Method, httpContext.Request.Path);
        else
            logger.LogWarning("Bad request {CorrelationId} on {Method} {Path}: {Status}",
                correlationId, httpContext.Request.Method, httpContext.Request.Path, status);

        httpContext.Response.StatusCode = status;

        // The client gets a generic shape + the correlation id to quote in a report —
        // never exception.Message or the stack (which can carry secrets/PII).
        return await problemDetailsService.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            ProblemDetails =
            {
                Status = status,
                Title = title,
                Type = $"https://httpstatuses.io/{status}",
            },
        });
    }
}
