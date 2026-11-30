using Duende.AccessTokenManagement;
using System.Text.Json;
using System.Text.Json.Serialization;
using Messages.Grpc;
using Platform.Aggregator.Caching;
using Platform.Aggregator.Clients;
using Platform.Aggregator.HealthChecks;
using Platform.Aggregator.Resilience;
using Platform.Aggregator.Services;
using Platform.Security.Authentication;
using Platform.ServiceDefaults;
using Sessions.Grpc;
using Swaps.Grpc;

var builder = WebApplication.CreateBuilder(args);
builder.AddServiceDefaults();
// The integration's own Redis check reports Unhealthy; ours reports Degraded, since Redis is only a cache.
builder.AddRedisDistributedCache("redis", settings => settings.DisableHealthChecks = true);

// gRPC addresses are logical service names. Locally they resolve through service discovery over TLS; in Kubernetes
// there is no TLS, so the AppHost publishes Grpc__* = http://<service>:8081, the services' HTTP/2-only (h2c) port.
var grpcAddresses = new Dictionary<string, string>
{
    ["swaps-api"] = builder.Configuration["Grpc:Swaps"] ?? "https://swaps-api",
    ["sessions-api"] = builder.Configuration["Grpc:Sessions"] ?? "https://sessions-api",
    ["messages-api"] = builder.Configuration["Grpc:Messages"] ?? "https://messages-api"
};

var redisConnectionString = builder.Configuration.GetConnectionString("redis")
    ?? throw new InvalidOperationException("Connection string 'redis' is missing");
builder.Services.AddAggregatorHealthChecks(redisConnectionString, grpcAddresses);

builder.Services.AddSingleton<AggregatorCacheMetrics>();
builder.Services.AddSingleton<FullSwapCache>();

// Incoming: the user's access token, passed on by the gateway. The aggregator only needs to know who the user is;
// each service checks its own permission on the downstream call.
builder.Services.AddAuthentication(SecuritySchemes.MultiIssuer)
    .AddIssuerSelector()
    .AddAuthServiceJwtBearer(
        issuer: "qpq-auth-service",
        audience: "qpq-platform",
        signingKey: builder.Configuration["Jwt:SigningKey"])
    .AddIdentityServerJwtBearer(
        authority: builder.Configuration["IdentityServer:Authority"] ?? "https://localhost:5005",
        audience: ["swaps_api", "sessions_api", "messages_api"])
    .AddKeycloakJwtBearer(
        serviceName: "keycloak",
        realm: "QpqRealm",
        authenticationScheme: SecuritySchemes.Keycloak,
        configureOptions: options =>
        {
            options.TokenValidationParameters.ValidAudiences = ["swaps-api", "sessions-api", "messages-api"];
            if (builder.Environment.IsDevelopment())
                options.RequireHttpsMetadata = false;
        });
builder.Services.AddAuthorization();

// Outgoing: the aggregator calls the services with its own Client Credentials token from IdentityServer
// (client aggregator_service, read scopes only; no 'sub'). The token is cached and renewed before it expires.
// The user goes along in x-user-id, which the services accept only from such a service token.
var identityServerAuthority = builder.Configuration["IdentityServer:Authority"] ?? "https://localhost:5005";
var identityServerClient = ClientCredentialsClientName.Parse("identityserver");
builder.Services.AddClientCredentialsTokenManagement()
    .AddClient(identityServerClient, client =>
    {
        client.TokenEndpoint = new Uri($"{identityServerAuthority.TrimEnd('/')}/connect/token");
        client.ClientId = ClientId.Parse("aggregator_service");
        client.ClientSecret = ClientSecret.Parse(builder.Configuration["IdentityServer:ClientSecret"]
            ?? throw new InvalidOperationException("IdentityServer:ClientSecret is not set (AppHost parameter identityserver-aggregator-secret)."));
        client.Scope = Scope.Parse("swaps.read sessions.read messages.read");
    });

builder.Services.AddTransient<UserIdForwardingHandler>();

builder.Services.AddGrpcClient<SwapsService.SwapsServiceClient>(o => o.Address = new Uri(grpcAddresses["swaps-api"]))
    .AddClientCredentialsTokenHandler(identityServerClient)
    .AddHttpMessageHandler<UserIdForwardingHandler>()
    .WithResilience(ResiliencePolicies.Swaps)
    .WithGrpcRetry(ResiliencePolicies.Swaps);
builder.Services.AddGrpcClient<SessionsService.SessionsServiceClient>(o => o.Address = new Uri(grpcAddresses["sessions-api"]))
    .AddClientCredentialsTokenHandler(identityServerClient)
    .AddHttpMessageHandler<UserIdForwardingHandler>()
    .WithResilience(ResiliencePolicies.Sessions)
    .WithGrpcRetry(ResiliencePolicies.Sessions);
builder.Services.AddGrpcClient<MessagesService.MessagesServiceClient>(o => o.Address = new Uri(grpcAddresses["messages-api"]))
    .AddClientCredentialsTokenHandler(identityServerClient)
    .AddHttpMessageHandler<UserIdForwardingHandler>()
    .WithResilience(ResiliencePolicies.Messages)
    .WithGrpcRetry(ResiliencePolicies.Messages);

builder.Services.AddScoped<FullSwapService>();

builder.Services.AddControllers()
    .AddJsonOptions(o =>
    {
        o.JsonSerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
        o.JsonSerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull;
    });

builder.Services.AddProblemDetails();
builder.Services.AddOpenApi();

var app = builder.Build();

app.UseMiddleware<CorrelationIdMiddleware>();
app.UseExceptionHandler();
app.UseStatusCodePages();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();
app.MapDefaultEndpoints();

app.Run();
