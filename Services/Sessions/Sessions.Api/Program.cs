using Microsoft.AspNetCore.Authorization;
using Platform.Security.Authentication;
using Platform.Security.Authorization;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Microsoft.OpenApi.Models;
using Platform.ServiceDefaults;
using Platform.ServiceDefaults.Grpc;
using Sessions.Api.Grpc;
using Platform.EventBus;
using Sessions.Api.HealthChecks;
using Sessions.Api.IntegrationEvents;
using Sessions.Api.Metrics;
using Sessions.Api.Middleware;
using Sessions.Api.Services;
using Sessions.Bll.Mapping;
using Sessions.Bll.Services;
using Sessions.Bll.Validation;
using Sessions.Dal;
using Sessions.Dal.Interfaces;

var builder = WebApplication.CreateBuilder(args);
builder.AddServiceDefaults();

var connectionString = builder.Configuration.GetConnectionString("SessionsDb")
    ?? throw new InvalidOperationException("Connection string 'SessionsDb' is missing");

builder.Services.AddDbContext<SessionsDbContext>(options =>
{
    options.UseSqlServer(connectionString);
    if (builder.Environment.IsDevelopment())
        options.EnableSensitiveDataLogging();
});

builder.Services.AddSessionsHealthChecks(connectionString);

// Our own broker check (tagged ready, Degraded) and tracing spans replace the integration's ones.
builder.AddRabbitMQClient("messaging", settings =>
{
    settings.DisableHealthChecks = true;
    settings.DisableTracing = true;
});
builder.Services.AddEventBus();
builder.Services.AddSwapEventsConsumer();
builder.Services.AddHostedService<SwapEventsConsumer>();

builder.Services.AddScoped<IUnitOfWork, UnitOfWork>();
builder.Services.AddSingleton<SessionMetrics>();
builder.Services.AddScoped<SessionService>();
builder.Services.AddScoped<ISessionService, MeteredSessionService>();
builder.Services.AddScoped<IAcceptedSwapService, AcceptedSwapService>();
builder.Services.AddScoped<ISkillService, SkillService>();

builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICurrentUser, HttpContextCurrentUser>();

// Authentication: one policy scheme picks the issuer scheme by the token's iss (see Platform.Security).
builder.Services.AddAuthentication(SecuritySchemes.MultiIssuer)
    .AddIssuerSelector()
    .AddAuthServiceJwtBearer(
        issuer: "qpq-auth-service",
        audience: "qpq-platform",
        signingKey: builder.Configuration["Jwt:SigningKey"])
    .AddIdentityServerJwtBearer(
        authority: builder.Configuration["IdentityServer:Authority"] ?? "https://localhost:5005",
        audience: "sessions_api")
    .AddKeycloakJwtBearer(
        serviceName: "keycloak",
        realm: "QpqRealm",
        authenticationScheme: SecuritySchemes.Keycloak,
        configureOptions: options =>
        {
            options.Audience = "sessions-api";
            if (builder.Environment.IsDevelopment())
                options.RequireHttpsMetadata = false;
        });

// Authorization: one policy per permission ([RequirePermission]) and the IdentityServer scope policies.
builder.Services.AddAuthorization(options =>
{
    options.AddPermissionPolicies(Permissions.Sessions.All);
    options.AddScopePolicies("sessions.read", "sessions.write");
});
builder.Services.AddSingleton<IAuthorizationHandler, PermissionAuthorizationHandler>();

builder.Services.AddValidatorsFromAssemblyContaining<CreateSessionDtoValidator>();

builder.Services.AddAutoMapper(cfg =>
{
    var licenseKey = builder.Configuration["AutoMapper:LicenseKey"];
    if (!string.IsNullOrWhiteSpace(licenseKey))
        cfg.LicenseKey = licenseKey;
    cfg.AddProfile<SessionProfile>();
});

builder.Services.AddControllers();
builder.Services.AddGrpc(o => o.Interceptors.Add<GrpcLoggingInterceptor>());
// grpc.health.v1 for the aggregator: serving as long as the database answers.
builder.Services.AddGrpcHealthChecks(o => o.Services.Map("", check => check.Tags.Contains("database")));

builder.Services.AddProblemDetails(o => o.CustomizeProblemDetails = ctx =>
    ctx.ProblemDetails.Extensions["traceId"] = ctx.HttpContext.TraceIdentifier);
builder.Services.AddExceptionHandler<DomainExceptionHandler>();

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new OpenApiInfo
    {
        Title = "QPQ Sessions API",
        Version = "v1",
        Description = "Swaps subdomain: sessions of accepted swaps, their skills and outcomes (EF Core)."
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
            new OpenApiSecurityScheme
            {
                Reference = new OpenApiReference { Type = ReferenceType.SecurityScheme, Id = "Bearer" }
            },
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
                    ["sessions.read"] = "Read",
                    ["sessions.write"] = "Change"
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
            ["openid", "profile", "sessions.read", "sessions.write"]
        }
    });
});

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<SessionsDbContext>();
    await db.Database.MigrateAsync();
    if (!app.Environment.IsProduction())
        await DbInitializer.SeedAsync(db);
}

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
        ui.OAuthScopes("openid", "profile", "sessions.read", "sessions.write");
    });
}

app.UseAuthentication();
app.UseMiddleware<LogContextMiddleware>();
app.UseAuthorization();

app.MapControllers();
app.MapGrpcService<SessionsGrpcService>();
app.MapGrpcHealthChecksService();
app.MapDefaultEndpoints();

await app.RunAsync();
