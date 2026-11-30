namespace Auth.Api.Services;

/// <summary>The refresh token cookie: HttpOnly, Secure, SameSite=Strict and sent only to <c>/auth</c>.</summary>
public static class RefreshCookie
{
    public const string Name = "qpq_refresh_token";
    public const string Path = "/auth";

    public static void Write(HttpResponse response, string token, DateTime expiresAt)
        => response.Cookies.Append(Name, token, Options(expiresAt));

    public static string? Read(HttpRequest request) => request.Cookies[Name];

    public static void Delete(HttpResponse response) => response.Cookies.Delete(Name, Options(null));

    private static CookieOptions Options(DateTime? expiresAt) => new()
    {
        HttpOnly = true,
        Secure = true,
        SameSite = SameSiteMode.Strict,
        Path = Path,
        Expires = expiresAt,
        IsEssential = true
    };
}

public static class HttpContextExtensions
{
    /// <summary>Client address; behind the gateway it is the first X-Forwarded-For entry.</summary>
    public static string? ClientIp(this HttpContext context)
    {
        var forwarded = context.Request.Headers["X-Forwarded-For"].FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(forwarded))
            return forwarded.Split(',')[0].Trim();

        return context.Connection.RemoteIpAddress?.ToString();
    }
}
