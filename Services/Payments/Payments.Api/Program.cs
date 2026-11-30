using System.Reflection;
using Microsoft.AspNetCore.Authorization;
using Microsoft.OpenApi.Models;
using Platform.Security.Authentication;
using Platform.Security.Authorization;
using Platform.ServiceDefaults;

var builder = WebApplication.CreateBuilder(args);
builder.AddServiceDefaults();

builder.Services.AddSingleton(TimeProvider.System);

// Authentication: one policy scheme picks the issuer scheme by the token's iss (see Platform.Security).
builder.Services.AddAuthentication(SecuritySchemes.MultiIssuer)
    .AddIssuerSelector()
    .AddAuthServiceJwtBearer(
        issuer: "qpq-auth-service",
        audience: "qpq-platform",
        signingKey: builder.Configuration["Jwt:SigningKey"])
    .AddIdentityServerJwtBearer(
        authority: builder.Configuration["IdentityServer:Authority"] ?? "https://localhost:5005",
        audience: "payments_api")
    .AddKeycloakJwtBearer(
        serviceName: "keycloak",
        realm: "QpqRealm",
        authenticationScheme: SecuritySchemes.Keycloak,
        configureOptions: options =>
        {
            options.Audience = "payments-api";
            if (builder.Environment.IsDevelopment())
                options.RequireHttpsMetadata = false;
        });

// Authorization: payments:read, payments:process, payments:refund, granted to admin only.
builder.Services.AddAuthorization(options =>
{
    options.AddPermissionPolicies(Permissions.Payments.All);
    options.AddScopePolicies("payments.read", "payments.write");
});
builder.Services.AddSingleton<IAuthorizationHandler, PermissionAuthorizationHandler>();

builder.Services.AddControllers();
builder.Services.AddProblemDetails(o => o.CustomizeProblemDetails = ctx =>
    ctx.ProblemDetails.Extensions["traceId"] = ctx.HttpContext.TraceIdentifier);

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new OpenApiInfo
    {
        Title = "QPQ Payments API",
        Version = "v1",
        Description = "Demo payments with stubs; admin only."
    });
    options.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Type = SecuritySchemeType.Http,
        Scheme = "bearer",
        BearerFormat = "JWT",
        Description = "Access token of Auth Service, IdentityServer or Keycloak (RPT)."
    });
    options.AddSecurityRequirement(new OpenApiSecurityRequirement
    {
        {
            new OpenApiSecurityScheme { Reference = new OpenApiReference { Type = ReferenceType.SecurityScheme, Id = "Bearer" } },
            Array.Empty<string>()
        }
    });
    // Swagger UI signs in at IdentityServer: Authorization Code with PKCE, public client "swagger".
    var swaggerAuthority = builder.Configuration["IdentityServer:Authority"] ?? "https://localhost:5005";
    options.AddSecurityDefinition("oauth2", new OpenApiSecurityScheme
    {
        Type = SecuritySchemeType.OAuth2,
        Flows = new OpenApiOAuthFlows
        {
            AuthorizationCode = new OpenApiOAuthFlow
            {
                AuthorizationUrl = new Uri($"{swaggerAuthority}/connect/authorize"),
                TokenUrl = new Uri($"{swaggerAuthority}/connect/token"),
                Scopes = new Dictionary<string, string>
                {
                    ["openid"] = "User id",
                    ["profile"] = "User profile",
                    ["payments.read"] = "Read",
                    ["payments.write"] = "Change"
                }
            }
        }
    });
    options.AddSecurityRequirement(new OpenApiSecurityRequirement
    {
        {
            new OpenApiSecurityScheme
            {
                Reference = new OpenApiReference { Type = ReferenceType.SecurityScheme, Id = "oauth2" }
            },
            ["openid", "profile", "payments.read", "payments.write"]
        }
    });
    options.IncludeXmlComments(Path.Combine(AppContext.BaseDirectory, $"{Assembly.GetExecutingAssembly().GetName().Name}.xml"));
});

var app = builder.Build();

app.UseMiddleware<CorrelationIdMiddleware>();
app.UseExceptionHandler();
app.UseStatusCodePages();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI(ui =>
    {
        ui.OAuthClientId("swagger");
        ui.OAuthUsePkce();
        ui.OAuthScopes("openid", "profile", "payments.read", "payments.write");
    });
}

app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();
app.MapDefaultEndpoints();

await app.RunAsync();
