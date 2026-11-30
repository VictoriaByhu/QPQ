using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Platform.Security.Authentication;

/// <summary>
/// Picks the issuer scheme from the <c>iss</c> of the bearer token, read without validating it; the chosen scheme
/// then validates the token for real. Auth Service tokens carry its configured issuer, Keycloak tokens a
/// <c>…/realms/{realm}</c> issuer, anything else goes to IdentityServer.
/// </summary>
public static class IssuerSchemeSelector
{
    private static readonly JsonWebTokenHandler TokenHandler = new();

    public static string? Select(HttpContext context)
    {
        var token = ReadBearerToken(context);
        if (token is null)
            return Registered(context, SecuritySchemes.AuthService);

        string? issuer;
        try
        {
            issuer = TokenHandler.CanReadToken(token) ? TokenHandler.ReadJsonWebToken(token).Issuer : null;
        }
        catch (Exception ex) when (ex is ArgumentException or SecurityTokenException)
        {
            // A malformed token goes to the default scheme, which rejects it with 401.
            issuer = null;
        }

        var authServiceIssuer = context.RequestServices
            .GetRequiredService<IOptionsMonitor<JwtBearerOptions>>()
            .Get(SecuritySchemes.AuthService).TokenValidationParameters.ValidIssuer;

        var scheme = issuer switch
        {
            null => SecuritySchemes.AuthService,
            _ when string.Equals(issuer, authServiceIssuer, StringComparison.Ordinal) => SecuritySchemes.AuthService,
            _ when issuer.Contains("/realms/", StringComparison.Ordinal) => SecuritySchemes.Keycloak,
            _ => SecuritySchemes.IdentityServer
        };

        return Registered(context, scheme);
    }

    private static string? ReadBearerToken(HttpContext context)
    {
        string? header = context.Request.Headers.Authorization;
        const string prefix = "Bearer ";
        return header is not null && header.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            ? header[prefix.Length..].Trim()
            : null;
    }

    // A host that has not registered a scheme yet (e.g. no Keycloak) falls back to the Auth Service one, which answers 401.
    private static string Registered(HttpContext context, string scheme)
    {
        var schemes = context.RequestServices.GetRequiredService<IAuthenticationSchemeProvider>();
        return schemes.GetSchemeAsync(scheme).GetAwaiter().GetResult() is not null ? scheme : SecuritySchemes.AuthService;
    }
}
