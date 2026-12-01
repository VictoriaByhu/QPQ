using Platform.Security;
using Platform.Caching;
using Platform.EventBus;
using Platform.EventBus.Events;
using System.Reflection;
using Matching.Application;
using Matching.Infrastructure;
using Matching.WebApi.IntegrationEvents;
using Matching.WebApi.Grpc;
using Matching.WebApi.HealthChecks;
using Matching.WebApi.Metrics;
using Matching.WebApi.Mapping;
using Matching.WebApi.Middleware;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.OpenApi.Models;
using MongoDB.Driver;
using Platform.ServiceDefaults.Correlation;
using Platform.ServiceDefaults.Grpc;
using Serilog;

var builder = WebApplication.CreateBuilder(args);

// Логування (Serilog), трасування (OpenTelemetry), health checks і service discovery — зі спільного ServiceDefaults.
builder.AddServiceDefaults();

// Лаб. 09: автентифікація (JwtBearer за Auth:Mode) і авторизація за permissions; рішення про доступ приймає сам сервіс.
builder.AddPlatformSecurity(Permissions.Matching.Resource);

// gRPC-сервер (Лаб. 06): AddGrpc + LoggingInterceptor і окремий HTTP/2-endpoint, порт якого дає AppHost (GRPC_PORT).
builder.AddGrpcServerDefaults();

// Кешування (Лаб. 06): L1 IMemoryCache + L2 Redis зі спільної бібліотеки Platform.Caching; запити кешує CachingBehavior у MediatR.
builder.AddTwoLevelCache("Matching");

// Метрики (Лаб. 07): behavior реєструється ДО AddApplication, тож він найзовнішній у конвеєрі MediatR і міряє весь запит.
builder.Services.AddSingleton<MatchingMetrics>();
builder.Services.AddScoped(typeof(MediatR.IPipelineBehavior<,>), typeof(MetricsBehavior<,>));

// Кожен шар надає власний метод розширення.
builder.Services
    .AddApplication(builder.Configuration)         // MediatR, behaviors, валідатори
    .AddInfrastructure(builder.Configuration);     // MongoDB, репозиторії, індекси, сідінг

// Брокер повідомлень (Лаб. 08): споживач SkillChanged оновлює skillName у userSkillIndex і skillStats. Рядок підключення
// "messaging" передає Aspire; без нього споживач не запускається й сервіс працює як раніше.
builder.AddEventConsumer(
    MessagingTopology.Queues.MatchingCatalogSync, MessagingTopology.RoutingKeys.AllSkillEvents,
    routes => routes.Handle<SkillChangedEvent, SkillChangedHandler>());

builder.Services.AddAutoMapper(cfg =>
{
    var licenseKey = builder.Configuration["AutoMapper:LicenseKey"];
    if (!string.IsNullOrWhiteSpace(licenseKey))
        cfg.LicenseKey = licenseKey;
    cfg.AddProfile<MatchingProfile>();
});

builder.Services.AddControllers();
builder.Services.AddProblemDetails(o => o.CustomizeProblemDetails = ctx =>
    ctx.ProblemDetails.Extensions["traceId"] = ctx.HttpContext.TraceIdentifier);
builder.Services.AddExceptionHandler<GlobalExceptionHandler>();

// Health checks (Лаб. 07): MongoDB (команда ping через зареєстрований IMongoClient) — Unhealthy; теги "ready" збирає /health/ready;
// gRPC Health Checking Protocol віддає той самий стан для Aggregator (порт gRPC).
builder.Services.AddMatchingHealthChecks();                    // MongoDB + gRPC Health (HealthChecks/)

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new OpenApiInfo
    {
        Title = "QPQ Matching API",
        Version = "v1",
        Description = "Skills subdomain: pair matching read model on MongoDB (Clean Architecture, CQRS, MediatR, Lab 04)."
    });
    options.IncludeXmlComments(Path.Combine(AppContext.BaseDirectory, $"{Assembly.GetExecutingAssembly().GetName().Name}.xml"));
});

var app = builder.Build();

app.UseMiddleware<CorrelationIdMiddleware>();
app.UseSerilogRequestLogging();
app.UseExceptionHandler();
app.UseStatusCodePages();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UsePlatformSecurity();
app.MapControllers();
app.MapGrpcService<MatchingGrpcService>();
app.MapGrpcHealthChecksService();                // grpc.health.v1.Health/Check — стан сервісу для Aggregator       // gRPC (HTTP/2) для Aggregator; REST лишається для зовнішніх клієнтів
app.MapDefaultEndpoints();
app.MapCacheHealth();                            // GET /health/cache: hits/misses/hitRatio за рівнями

app.Run();

// Потрібно інтеграційним тестам (WebApplicationFactory<Program>).
public partial class Program;
