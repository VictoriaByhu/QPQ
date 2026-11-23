using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;
using OpenTelemetry;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;
using Platform.ServiceDefaults.Correlation;
using Platform.ServiceDefaults.Health;
using Serilog;
using Serilog.Events;
using Serilog.Enrichers.Span;
using Serilog.Formatting.Compact;
using Microsoft.Extensions.Configuration;

namespace Microsoft.Extensions.Hosting;

/// <summary>
/// Спільні налаштування платформи: Serilog (структуровані логи), OpenTelemetry (трасування й метрики),
/// health checks, service discovery, resilience для HttpClient і CorrelationId.
/// Підключається в кожному сервісі двома викликами: AddServiceDefaults() і MapDefaultEndpoints().
/// </summary>
public static class Extensions
{
    private const string HealthEndpointPath = "/health";
    private const string AlivenessEndpointPath = "/alive";

    public static TBuilder AddServiceDefaults<TBuilder>(this TBuilder builder) where TBuilder : IHostApplicationBuilder
    {
        builder.AddSerilogDefaults();
        builder.ConfigureOpenTelemetry();
        builder.AddDefaultHealthChecks();

        builder.Services.AddServiceDiscovery();
        builder.Services.AddHttpContextAccessor();
        builder.Services.AddTransient<CorrelationIdHandler>();

        builder.Services.ConfigureHttpClientDefaults(http =>
        {
            // Standard Resilience Handler (rate limiter, загальний таймаут, retry, circuit breaker, таймаут спроби) зі стандартними
            // значеннями Microsoft — для всіх клієнтів без власного профілю. Критичність конкретного клієнта задає
            // AddPlatformResilience (спершу видаляє цей обробник, щоб обробники не нашаровувалися).
            http.AddStandardResilienceHandler();
            http.AddServiceDiscovery();                        // http://orders-api -> реальна адреса від Aspire
            http.AddHttpMessageHandler<CorrelationIdHandler>(); // CorrelationId у вихідних запитах
        });

        return builder;
    }

    /// <summary>Serilog як основний провайдер: enrichers, LogContext, JSON у консоль і передача в OpenTelemetry.</summary>
    public static TBuilder AddSerilogDefaults<TBuilder>(this TBuilder builder) where TBuilder : IHostApplicationBuilder
    {
        var isDevelopment = builder.Environment.IsDevelopment();
        var serviceName = builder.Environment.ApplicationName;

        builder.Logging.ClearProviders();                  // єдиний вивід — Serilog (без дубля стандартного консольного логера)

        builder.Services.AddSerilog((services, cfg) => cfg
                .MinimumLevel.Is(isDevelopment ? LogEventLevel.Debug : LogEventLevel.Information)
                .MinimumLevel.Override("Microsoft", LogEventLevel.Information)
                .MinimumLevel.Override("Microsoft.AspNetCore", LogEventLevel.Warning)
                .MinimumLevel.Override("Microsoft.EntityFrameworkCore", LogEventLevel.Warning)
                .MinimumLevel.Override("System.Net.Http.HttpClient", LogEventLevel.Warning)
                .MinimumLevel.Override("Polly", LogEventLevel.Information)   // події resilience: повтори, розмикання та повернення ланцюга
                // Дрібні налаштування конкретного сервісу (наприклад, SQL-команди EF Core) можуть
                // перевизначити рівні в секції Serilog його appsettings — вони читаються останніми.
                .ReadFrom.Configuration(builder.Configuration)
                .ReadFrom.Services(services)
                .Enrich.FromLogContext()                       // CorrelationId та інші властивості запиту
                .Enrich.WithProperty("ServiceName", serviceName)
                .Enrich.WithEnvironmentName()
                .Enrich.WithMachineName()
                .Enrich.WithThreadId()
                .Enrich.WithSpan()                             // TraceId, SpanId, ParentId
                .WriteTo.Console(new CompactJsonFormatter()),
            writeToProviders: true);                           // -> OpenTelemetry -> Structured logs у Dashboard

        return builder;
    }

    public static TBuilder ConfigureOpenTelemetry<TBuilder>(this TBuilder builder) where TBuilder : IHostApplicationBuilder
    {
        builder.Logging.AddOpenTelemetry(o =>
        {
            o.IncludeFormattedMessage = true;
            o.IncludeScopes = true;
        });

        builder.Services.AddOpenTelemetry()
            .WithMetrics(m => m
                .AddAspNetCoreInstrumentation()
                .AddHttpClientInstrumentation()
                .AddRuntimeInstrumentation()
                .AddMeter("Catalog.Api", "UserSkills.Api", "Matching.Api", "Platform.Aggregator")   // власні бізнес-метрики сервісів (Лаб. 07)
                .AddMeter("Polly")                                          // resilience.polly.strategy.events, attempt.duration, pipeline.duration
                .AddMeter("Grpc.AspNetCore.Server", "Grpc.Net.Client")   // вбудовані метрики gRPC (виклики, тривалість)
                .AddMeter("Catalog.Cache", "UserSkills.Cache", "Matching.Cache", "Aggregator.Cache")           // власні метрики кешу: hits/misses, розмір, інвалідації
                .AddMeter("Platform.Messaging"))                                                                // Лаб. 08: опубліковані/оброблені події, глибина DLQ
            .WithTracing(t =>
            {
                // 100 % у Development, налаштований відсоток у Production (Telemetry:SamplingRatio).
                var ratio = builder.Environment.IsDevelopment() ? 1.0 : builder.Configuration.GetValue("Telemetry:SamplingRatio", 0.1);
                t.SetSampler(new ParentBasedSampler(new TraceIdRatioBasedSampler(ratio)));

                t.AddSource(builder.Environment.ApplicationName)                // власні spans (Activity API)
                    .AddSource("Platform.Messaging")                               // Лаб. 08: publish/process spans подій (контекст іде через брокер)
                    .AddSource("MongoDB.Driver.Core.Extensions.DiagnosticSources") // MongoDB
                    .AddAspNetCoreInstrumentation(o => o.Filter = ctx =>
                        !ctx.Request.Path.StartsWithSegments(HealthEndpointPath) &&
                        !ctx.Request.Path.StartsWithSegments(AlivenessEndpointPath))
                    .AddHttpClientInstrumentation()
                    .AddSqlClientInstrumentation();                              // Dapper і EF Core
            });

        // OTLP-адресу задає Aspire (OTEL_EXPORTER_OTLP_ENDPOINT); без неї експорт вимкнено.
        if (!string.IsNullOrWhiteSpace(builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"]))
            builder.Services.AddOpenTelemetry().UseOtlpExporter();

        return builder;
    }

    public static TBuilder AddDefaultHealthChecks<TBuilder>(this TBuilder builder) where TBuilder : IHostApplicationBuilder
    {
        // Теги визначають, до якого endpoint потрапляє перевірка: live — лише сам процес (без залежностей),
        // ready — залежності, потрібні для обслуговування трафіку (бази, Redis, downstream-сервіси), startup — завершення запуску.
        builder.Services.AddHealthChecks()
            .AddCheck("self", () => HealthCheckResult.Healthy("Process is running"), ["live"])
            .AddCheck<StartupHealthCheck>("startup", tags: ["startup"]);

        return builder;
    }

    /// <summary>
    /// Службові endpoints: /health (усі перевірки — для Aspire Dashboard), /alive (liveness, сумісність із шаблоном),
    /// /health/live (процес живий; збій -> оркестратор перезапускає), /health/ready (залежності доступні; збій -> тимчасово
    /// виключається з балансування, JSON із деталями кожної перевірки) і /health/startup (запуск завершено).
    /// Degraded повертає HTTP 200 (сервіс працює, але в обмеженому режимі), Unhealthy — 503.
    /// </summary>
    public static WebApplication MapDefaultEndpoints(this WebApplication app)
    {
        app.MapHealthChecks(HealthEndpointPath);
        app.MapHealthChecks(AlivenessEndpointPath, new HealthCheckOptions { Predicate = r => r.Tags.Contains("live") });
        app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = r => r.Tags.Contains("live") });
        app.MapHealthChecks("/health/ready", new HealthCheckOptions
        {
            Predicate = r => r.Tags.Contains("ready"),
            ResponseWriter = HealthResponseWriter.WriteJsonAsync
        });
        app.MapHealthChecks("/health/startup", new HealthCheckOptions
        {
            Predicate = r => r.Tags.Contains("startup"),
            ResponseWriter = HealthResponseWriter.WriteJsonAsync
        });
        return app;
    }
}
