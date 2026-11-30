using Platform.Security;
using Serilog.Context;

namespace Messages.WebApi.Middleware;

/// <summary>Adds CorrelationId, UserId and RequestPath to the log context. Runs after authentication, so the user is known.</summary>
public sealed class LogContextMiddleware(RequestDelegate next)
{
    public const string CorrelationIdHeader = "X-Correlation-Id";

    public async Task InvokeAsync(HttpContext context)
    {
        var correlationId = context.Request.Headers[CorrelationIdHeader].FirstOrDefault();
        if (string.IsNullOrWhiteSpace(correlationId) || correlationId.Length > 64)
            correlationId = context.TraceIdentifier;
        context.Response.Headers[CorrelationIdHeader] = correlationId;

        var userId = ForwardedUser.Find(context)?.ToString("D") ?? "anonymous";

        using (LogContext.PushProperty("CorrelationId", correlationId))
        using (LogContext.PushProperty("UserId", userId))
        using (LogContext.PushProperty("RequestPath", context.Request.Path.Value))
        {
            await next(context);
        }
    }
}
