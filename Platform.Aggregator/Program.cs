using System.Text.Json.Serialization;
using Catalog.GrpcContracts;
using Grpc.Core;
using Matching.GrpcContracts;
using Platform.Aggregator.HealthChecks;
using Platform.Aggregator.Services;
using Platform.Caching;
using UserSkills.GrpcContracts;
using Platform.ServiceDefaults.Correlation;
using Platform.ServiceDefaults.Grpc;
using Platform.ServiceDefaults.Resilience;
using Serilog;

var builder = WebApplication.CreateBuilder(args);

// Логування, трасування, health checks, service discovery, CorrelationIdHandler для HttpClient.
builder.AddServiceDefaults();
builder.Services.AddOpenTelemetry().WithTracing(t => t.AddSource("Platform.Aggregator"));

// Типізовані gRPC-клієнти (Лаб. 06). Адреса — логічне ім'я сервісу, реальну адресу підставляє service discovery;
// "_grpc." вибирає іменований endpoint "grpc" (HTTP/2) з AppHost, а не звичайний REST-endpoint.
// Клієнти створює та сама фабрика HttpClient, тому ServiceDefaults (service discovery, CorrelationId у метаданих) діють і для gRPC.
// Лаб. 07: політики resilience підібрані за критичністю сервісу (профілі — Platform.ServiceDefaults/Resilience):
//   • catalog-api — критичний: без довідника картку навички не зібрати -> більше повторів, чутливіший circuit breaker;
//   • userskills-api — некритичний: без нього відповідь часткова -> менше повторів, коротші таймаути, вища толерантність;
//   • matching-api — «за можливості» (лише статистика) -> один повтор і найкоротші таймаути.
// Обґрунтування кожного значення — у README (розділ «Лаб. 07»). AddResilientGrpcClient спершу прибирає стандартний
// обробник з ServiceDefaults (щоб не нашаровувався), додає власний і вмикає retry каналу за gRPC-статусами.
builder.Services.AddResilientGrpcClient<CatalogService.CatalogServiceClient>(
    new Uri("http://_grpc.catalog-api"), ResilienceProfile.Critical,
    new GrpcRetrySettings(3, TimeSpan.FromMilliseconds(200), TimeSpan.FromSeconds(2),
        StatusCode.Unavailable, StatusCode.ResourceExhausted));
builder.Services.AddResilientGrpcClient<UserSkillsService.UserSkillsServiceClient>(
    new Uri("http://_grpc.userskills-api"), ResilienceProfile.NonCritical,
    new GrpcRetrySettings(2, TimeSpan.FromMilliseconds(200), TimeSpan.FromSeconds(1), StatusCode.Unavailable));
builder.Services.AddResilientGrpcClient<MatchingService.MatchingServiceClient>(
    new Uri("http://_grpc.matching-api"), ResilienceProfile.BestEffort,
    new GrpcRetrySettings(2, TimeSpan.FromMilliseconds(100), TimeSpan.FromMilliseconds(500), StatusCode.Unavailable));

// Redis (ресурс "redis" з AppHost) — кеш зібраних відповідей. Без нього (запуск поза Aspire) — кеш у пам'яті процесу.
builder.AddRedisCache();                     // Redis + health check зі статусом Degraded; без ConnectionStrings:redis — кеш у пам'яті
builder.Services.AddDownstreamHealthChecks();   // Лаб. 07: /health/ready перевіряє gRPC Health сервісів, від яких залежить Aggregator
builder.Services.AddSingleton<AggregatorMetrics>();   // Лаб. 07: Meter "Platform.Aggregator"
builder.Services.AddSingleton<AggregateCache>();
builder.Services.AddScoped<ISkillAggregationService, SkillAggregationService>();

builder.Services.AddControllers().AddJsonOptions(o =>
    o.JsonSerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull);  // camelCase, без null
builder.Services.AddProblemDetails();

var app = builder.Build();

app.UseMiddleware<CorrelationIdMiddleware>();
app.UseSerilogRequestLogging();
app.UseExceptionHandler();
app.UseStatusCodePages();

app.MapControllers();
app.MapDefaultEndpoints();

app.Run();
