using Microsoft.Extensions.Configuration;

namespace Platform.Security;

/// <summary>Налаштування секцій <c>Auth</c> та <c>Jwt</c>; значення за замовчуванням відповідають локальному запуску через AppHost.</summary>
public sealed class PlatformAuthOptions
{
    public const string DefaultIdentityServerAuthority = "http://localhost:5100";
    public const string DefaultKeycloakAuthority = "http://localhost:8080/realms/DevRealmDrivers";

    public AuthMode Mode { get; init; } = AuthMode.None;

    /// <summary>Authority (issuer) для IdentityServer і Keycloak; для Jwt не використовується.</summary>
    public string Authority { get; init; } = "";

    /// <summary>Параметри власного JWT (режим Jwt): однакові для Auth Service і всіх мікросервісів.</summary>
    public string JwtIssuer { get; init; } = "qpq-auth";
    public string JwtAudience { get; init; } = "qpq-platform";
    public string? JwtSecretKey { get; init; }

    public static PlatformAuthOptions From(IConfiguration configuration)
    {
        var modeText = configuration["Auth:Mode"];
        var mode = Enum.TryParse<AuthMode>(modeText, ignoreCase: true, out var parsed) ? parsed : AuthMode.None;

        var authority = configuration["Auth:Authority"];
        if (string.IsNullOrWhiteSpace(authority))
            authority = mode switch
            {
                AuthMode.IdentityServer => DefaultIdentityServerAuthority,
                AuthMode.Keycloak => DefaultKeycloakAuthority,
                _ => ""
            };

        return new PlatformAuthOptions
        {
            Mode = mode,
            Authority = authority.TrimEnd('/'),
            JwtIssuer = configuration["Jwt:Issuer"] ?? "qpq-auth",
            JwtAudience = configuration["Jwt:Audience"] ?? "qpq-platform",
            JwtSecretKey = configuration["Jwt:SecretKey"]
        };
    }
}
