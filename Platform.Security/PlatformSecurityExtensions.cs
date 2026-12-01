using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;

namespace Platform.Security;

public static class PlatformSecurityExtensions
{
    public const string AuthenticatedPolicy = "authenticated";

    /// <summary>
    /// Підключає автентифікацію (JwtBearer) і авторизацію за режимом <c>Auth:Mode</c>.
    /// <paramref name="audience"/> — очікувана аудиторія токена (ApiResource в IdentityServer, client id Resource Server-а в Keycloak);
    /// для режиму Jwt аудиторія спільна (<c>Jwt:Audience</c>), для Gateway її перевірку вимикають (<paramref name="validateAudience"/> = false).
    /// </summary>
    public static WebApplicationBuilder AddPlatformSecurity(this WebApplicationBuilder builder, string? audience = null, bool validateAudience = true)
    {
        var options = PlatformAuthOptions.From(builder.Configuration);
        builder.Services.AddSingleton(options);

        builder.Services.AddAuthorization(o =>
        {
            o.AddPolicy(AuthenticatedPolicy, p => p.RequireAuthenticatedUser());
            foreach (var permission in Permissions.All)
                o.AddPolicy(permission, p => p.AddRequirements(new PermissionRequirement(permission)));
        });

        if (options.Mode == AuthMode.None)
        {
            builder.Services.AddSingleton<Microsoft.AspNetCore.Authorization.IAuthorizationHandler, AllowAllAuthorizationHandler>();
            return builder;
        }

        builder.Services.AddSingleton<Microsoft.AspNetCore.Authorization.IAuthorizationHandler, PermissionAuthorizationHandler>();
        builder.Services
            .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer(o => ConfigureJwtBearer(o, options, audience, validateAudience));

        return builder;
    }

    /// <summary>Порядок важливий: автентифікація → авторизація, обидві — після маршрутизації й перед контролерами/проксі.</summary>
    public static WebApplication UsePlatformSecurity(this WebApplication app)
    {
        app.UseAuthentication();
        app.UseAuthorization();
        return app;
    }

    private static void ConfigureJwtBearer(JwtBearerOptions o, PlatformAuthOptions options, string? audience, bool validateAudience)
    {
        // Імена claims лишаються як у токені (sub, role, scope, authorization), без перейменування у ClaimTypes.*.
        o.MapInboundClaims = false;
        o.TokenValidationParameters.RoleClaimType = PermissionResolver.RoleClaim;
        o.TokenValidationParameters.NameClaimType = "name";
        o.TokenValidationParameters.ClockSkew = TimeSpan.FromSeconds(30);

        switch (options.Mode)
        {
            case AuthMode.Jwt:
                if (string.IsNullOrWhiteSpace(options.JwtSecretKey) || options.JwtSecretKey.Length < 32)
                    throw new InvalidOperationException("Jwt:SecretKey (мінімум 32 символи) обов'язковий у режимі Auth:Mode=Jwt. AppHost передає його всім сервісам.");

                o.TokenValidationParameters.ValidateIssuer = true;
                o.TokenValidationParameters.ValidIssuer = options.JwtIssuer;
                o.TokenValidationParameters.ValidateAudience = true;
                o.TokenValidationParameters.ValidAudience = options.JwtAudience;
                o.TokenValidationParameters.ValidateIssuerSigningKey = true;
                o.TokenValidationParameters.IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(options.JwtSecretKey));
                break;

            case AuthMode.IdentityServer:
            case AuthMode.Keycloak:
                // Ключі підпису завантажуються автоматично з /.well-known/openid-configuration (JWKS) і кешуються.
                o.Authority = options.Authority;
                o.RequireHttpsMetadata = options.Authority.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
                o.TokenValidationParameters.ValidateAudience = validateAudience && !string.IsNullOrEmpty(audience);
                if (o.TokenValidationParameters.ValidateAudience) o.Audience = audience;
                break;
        }
    }

    /// <summary>Ідентифікатор користувача з claim <c>sub</c> (або <c>nameidentifier</c>).</summary>
    public static string? GetUserId(this ClaimsPrincipal user) =>
        user.FindFirstValue("sub") ?? user.FindFirstValue(ClaimTypes.NameIdentifier);

    public static bool HasRole(this ClaimsPrincipal user, string role) =>
        PermissionResolver.Roles(user).Contains(role, StringComparer.OrdinalIgnoreCase);
}
