using System.Diagnostics;
using Platform.Security.Authentication;
using Platform.ServiceDefaults;
using Yarp.ReverseProxy.Model;

var builder = WebApplication.CreateBuilder(args);
builder.AddServiceDefaults();

// The gateway validates the JWT before proxying: every route has AuthorizationPolicy "default" (authenticated user)
// except the public /auth endpoints ("anonymous"). The Authorization header goes on to the service, which checks
// the permission itself.
builder.Services.AddAuthentication(SecuritySchemes.MultiIssuer)
    .AddIssuerSelector()
    .AddAuthServiceJwtBearer(
        issuer: "qpq-auth-service",
        audience: "qpq-platform",
        signingKey: builder.Configuration["Jwt:SigningKey"])
    .AddIdentityServerJwtBearer(
        authority: builder.Configuration["IdentityServer:Authority"] ?? "https://localhost:5005",
        audience: ["swaps_api", "sessions_api", "messages_api", "payments_api"])
    .AddKeycloakJwtBearer(
        serviceName: "keycloak",
        realm: "QpqRealm",
        authenticationScheme: SecuritySchemes.Keycloak,
        configureOptions: options =>
        {
            options.TokenValidationParameters.ValidAudiences = ["swaps-api", "sessions-api", "messages-api", "payments-api"];
            if (builder.Environment.IsDevelopment())
                options.RequireHttpsMetadata = false;
        });
builder.Services.AddAuthorization();
builder.Services.AddProblemDetails();

builder.Services.AddReverseProxy()
    .LoadFromConfig(builder.Configuration.GetSection("ReverseProxy"))
    .AddServiceDiscoveryDestinationResolver();

var app = builder.Build();

app.UseMiddleware<CorrelationIdMiddleware>();

app.Use(async (ctx, next) =>
{
    var sw = Stopwatch.StartNew();
    try
    {
        await next();
    }
    catch (Exception ex)
    {
        app.Logger.LogError(ex, "Gateway error {Method} {Path}", ctx.Request.Method, ctx.Request.Path);
        throw;
    }

    // A request rejected by authentication or authorization never reaches the proxy and has no proxy feature.
    var route = ctx.Features.Get<IReverseProxyFeature>()?.Route.Config.RouteId;
    app.Logger.LogInformation("{Method} {Path} from {ClientIp} -> route {Route}: {StatusCode} in {Elapsed} ms",
        ctx.Request.Method, ctx.Request.Path, ctx.Connection.RemoteIpAddress, route,
        ctx.Response.StatusCode, sw.ElapsedMilliseconds);
});

// 401/403 from the route policies get a ProblemDetails body.
app.UseStatusCodePages();
app.UseAuthentication();
app.UseAuthorization();

app.MapReverseProxy();
app.MapDefaultEndpoints();

app.Run();
