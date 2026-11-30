using System.Text;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace Platform.Security.Authentication;

public static class AuthenticationBuilderExtensions
{
    /// <summary>
    /// Registers the <see cref="SecuritySchemes.MultiIssuer"/> policy scheme that forwards to the issuer scheme
    /// chosen by <see cref="IssuerSchemeSelector"/>, and the settings every issuer scheme shares.
    /// </summary>
    public static AuthenticationBuilder AddIssuerSelector(this AuthenticationBuilder builder)
    {
        builder.Services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IPostConfigureOptions<JwtBearerOptions>, IssuerJwtBearerPostConfigure>());

        return builder.AddPolicyScheme(SecuritySchemes.MultiIssuer, "JWT of Auth Service, IdentityServer or Keycloak",
            options => options.ForwardDefaultSelector = IssuerSchemeSelector.Select);
    }

    /// <summary>Auth Service tokens: HMAC-SHA256 with a shared key, a fixed issuer and audience.</summary>
    public static AuthenticationBuilder AddAuthServiceJwtBearer(
        this AuthenticationBuilder builder, string issuer, string audience, string? signingKey)
        => builder.AddJwtBearer(SecuritySchemes.AuthService, options =>
        {
            options.TokenValidationParameters = new TokenValidationParameters
            {
                ValidateIssuer = true,
                ValidIssuer = issuer,
                ValidateAudience = true,
                ValidAudience = audience,
                ValidateIssuerSigningKey = true,
                IssuerSigningKey = CreateSigningKey(signingKey),
                ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
                ValidateLifetime = true,
                ClockSkew = TimeSpan.FromSeconds(30)
            };
        });

    /// <summary>
    /// IdentityServer tokens: signing keys and issuer from the discovery document of <paramref name="authority"/>;
    /// the audience is the API resource name (e.g. <c>swaps_api</c>). Several audiences suit the gateway and the aggregator.
    /// </summary>
    public static AuthenticationBuilder AddIdentityServerJwtBearer(
        this AuthenticationBuilder builder, string authority, params string[] audience)
        => builder.AddJwtBearer(SecuritySchemes.IdentityServer, options =>
        {
            options.Authority = authority;
            options.RequireHttpsMetadata = authority.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
            options.TokenValidationParameters.ValidateAudience = true;
            options.TokenValidationParameters.ValidAudiences = audience;
            options.TokenValidationParameters.ValidTypes = ["at+jwt"];
            options.TokenValidationParameters.ClockSkew = TimeSpan.FromSeconds(30);
        });

    public static SymmetricSecurityKey CreateSigningKey(string? signingKey)
    {
        if (string.IsNullOrWhiteSpace(signingKey))
            throw new InvalidOperationException(
                "Jwt:SigningKey is not set. It comes from the AppHost parameter 'jwt-signing-key' (user-secrets).");

        var bytes = Encoding.UTF8.GetBytes(signingKey);
        if (bytes.Length < 32)
            throw new InvalidOperationException("Jwt:SigningKey must be at least 32 bytes long for HMAC-SHA256.");

        return new SymmetricSecurityKey(bytes);
    }
}

/// <summary>
/// Settings shared by the three issuer schemes: claims keep their JWT names (<c>sub</c>, <c>role</c>, <c>scope</c>),
/// and the identity's authentication type is the scheme name, which tells the permission handler where a token comes from.
/// </summary>
internal sealed class IssuerJwtBearerPostConfigure : IPostConfigureOptions<JwtBearerOptions>
{
    public void PostConfigure(string? name, JwtBearerOptions options)
    {
        if (name is null || !SecuritySchemes.Issuers.Contains(name))
            return;

        options.MapInboundClaims = false;
        options.TokenValidationParameters.AuthenticationType = name;
        options.TokenValidationParameters.NameClaimType = PlatformClaims.Subject;
        options.TokenValidationParameters.RoleClaimType = PlatformClaims.Role;
    }
}
