using Messages.WebApi.Security;
using Microsoft.AspNetCore.Authorization;
using Platform.Security.Authentication;
using Platform.Security.Authorization;
using System.Text.Json.Serialization;
using MediatR;
using Messages.WebApi.HealthChecks;
using Messages.WebApi.IntegrationEvents;
using Platform.EventBus;
using Messages.WebApi.Metrics;
using Microsoft.OpenApi.Models;
using Platform.ServiceDefaults;
using Platform.ServiceDefaults.Grpc;
using Messages.Application;
using Messages.Infrastructure;
using Messages.WebApi.Grpc;
using Messages.WebApi.Middleware;
using Messages.WebApi.Services;

var builder = WebApplication.CreateBuilder(args);
builder.AddServiceDefaults();

builder.Services
    .AddApplication(builder.Configuration)
    .AddInfrastructure(builder.Configuration);

builder.Services.AddMessagesHealthChecks();

// Our own broker check (tagged ready, Degraded) and tracing spans replace the integration's ones.
builder.AddRabbitMQClient("messaging", settings =>
{
    settings.DisableHealthChecks = true;
    settings.DisableTracing = true;
});
builder.Services.AddEventBus();
builder.Services.AddSwapEventsConsumer();
builder.Services.AddHostedService<SwapEventsConsumer>();

builder.Services.AddSingleton<MessageMetrics>();
builder.Services.AddTransient(typeof(IPipelineBehavior<,>), typeof(MessageMetricsBehavior<,>));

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
        audience: "messages_api")
    .AddKeycloakJwtBearer(
        serviceName: "keycloak",
        realm: "QpqRealm",
        authenticationScheme: SecuritySchemes.Keycloak,
        configureOptions: options =>
        {
            options.Audience = "messages-api";
            if (builder.Environment.IsDevelopment())
                options.RequireHttpsMetadata = false;
        });

// Authorization: one policy per permission ([RequirePermission]) and the IdentityServer scope policies.
builder.Services.AddAuthorization(options =>
{
    options.AddPermissionPolicy(MessagesPolicies.Read, Permissions.Messages.Read);
    options.AddPermissionPolicy(MessagesPolicies.Write, Permissions.Messages.Write);
});
builder.Services.AddSingleton<IAuthorizationHandler, PermissionAuthorizationHandler>();

builder.Services.AddControllers()
    .AddJsonOptions(o => o.JsonSerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull);

builder.Services.AddGrpc(o => o.Interceptors.Add<GrpcLoggingInterceptor>());
// grpc.health.v1 for the aggregator: serving as long as the database answers.
builder.Services.AddGrpcHealthChecks(o => o.Services.Map("", check => check.Tags.Contains("database")));

builder.Services.AddProblemDetails(o => o.CustomizeProblemDetails = ctx =>
    ctx.ProblemDetails.Extensions["traceId"] = ctx.HttpContext.TraceIdentifier);
builder.Services.AddExceptionHandler<ApiExceptionHandler>();

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new OpenApiInfo
    {
        Title = "QPQ Messages API",
        Version = "v1",
        Description = "Swaps subdomain: conversations of accepted swaps, messages and attachments (Clean Architecture, CQRS, MongoDB)."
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
                    ["messages.read"] = "Read",
                    ["messages.write"] = "Change"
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
            ["openid", "profile", "messages.read", "messages.write"]
        }
    });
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
        ui.OAuthScopes("openid", "profile", "messages.read", "messages.write");
    });
}

app.UseAuthentication();
app.UseMiddleware<LogContextMiddleware>();
app.UseAuthorization();

app.MapControllers();
app.MapGrpcService<MessagesGrpcService>();
app.MapGrpcHealthChecksService();
app.MapDefaultEndpoints();

await app.RunAsync();
