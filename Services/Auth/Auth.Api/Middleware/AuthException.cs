using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;

namespace Auth.Api.Middleware;

/// <summary>Очікувана помилка Auth Service: перетворюється на ProblemDetails з відповідним статусом (не 500).</summary>
public sealed class AuthException(int statusCode, string title, string? detail = null, IDictionary<string, string[]>? errors = null)
    : Exception(detail ?? title)
{
    public int StatusCode { get; } = statusCode;
    public string Title { get; } = title;
    public string? Detail { get; } = detail;
    public IDictionary<string, string[]>? Errors { get; } = errors;

    public static AuthException FromIdentity(int statusCode, string title, IEnumerable<IdentityError> errors) =>
        new(statusCode, title, errors: errors
            .GroupBy(e => e.Code)
            .ToDictionary(g => g.Key, g => g.Select(e => e.Description).ToArray()));

    public static AuthException Unauthorized(string detail) => new(StatusCodes.Status401Unauthorized, "Unauthorized", detail);
    public static AuthException Forbidden(string detail) => new(StatusCodes.Status403Forbidden, "Forbidden", detail);
    public static AuthException NotFound(string detail) => new(StatusCodes.Status404NotFound, "Not found", detail);
    public static AuthException Conflict(string detail) => new(StatusCodes.Status409Conflict, "Conflict", detail);
}

public sealed class AuthExceptionHandler(IProblemDetailsService problemDetails) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception exception, CancellationToken ct)
    {
        if (exception is not AuthException ex) return false;

        context.Response.StatusCode = ex.StatusCode;
        ProblemDetails body = ex.Errors is null
            ? new ProblemDetails { Status = ex.StatusCode, Title = ex.Title, Detail = ex.Detail }
            : new ValidationProblemDetails(ex.Errors) { Status = ex.StatusCode, Title = ex.Title, Detail = ex.Detail };
        body.Extensions["traceId"] = context.TraceIdentifier;

        return await problemDetails.TryWriteAsync(new ProblemDetailsContext { HttpContext = context, ProblemDetails = body });
    }
}
