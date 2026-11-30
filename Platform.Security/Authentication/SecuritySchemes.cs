namespace Platform.Security.Authentication;

/// <summary>Names of the authentication schemes shared by the gateway, the aggregator and the services.</summary>
public static class SecuritySchemes
{
    /// <summary>Policy scheme that forwards to one of the issuer schemes below, chosen by the token's <c>iss</c>.</summary>
    public const string MultiIssuer = "Bearer";

    /// <summary>Tokens of Auth.Api (ASP.NET Identity + JWT, HMAC-SHA256).</summary>
    public const string AuthService = "AuthService";

    /// <summary>Tokens of Platform.IdentityServer (Duende, keys from discovery).</summary>
    public const string IdentityServer = "IdentityServer";

    /// <summary>Tokens of the Keycloak realm.</summary>
    public const string Keycloak = "Keycloak";

    public static readonly IReadOnlyList<string> Issuers = [AuthService, IdentityServer, Keycloak];
}
