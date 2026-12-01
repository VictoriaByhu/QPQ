#pragma warning disable EXTEXP0001   // RemoveAllResilienceHandlers для клієнта health check
using System.Diagnostics;
using System.Diagnostics.Metrics;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Platform.ApiGateway;
using Platform.Security;
using Platform.ServiceDefaults.Correlation;
using Serilog;
using Yarp.ReverseProxy.Forwarder;
using Yarp.ReverseProxy.Model;
using Yarp.ReverseProxy.Transforms;

var builder = WebApplication.CreateBuilder(args);

// Логування, трасування, health checks, service discovery — зі спільного ServiceDefaults.
builder.AddServiceDefaults();

// Лаб. 09: Gateway валідує токен ПЕРЕД проксіюванням (підпис, issuer, строк дії). Аудиторію не перевіряє: токен призначений сервісам,
// а permission на конкретний endpoint перевіряє кожен сервіс сам. Маршрути вказують політику в appsettings (AuthorizationPolicy).
builder.AddPlatformSecurity(validateAudience: false);

// YARP: маршрути й кластери — у секції ReverseProxy (appsettings.json), адреси — логічні імена сервісів.
builder.Services.AddReverseProxy()
    .LoadFromConfig(builder.Configuration.GetSection("ReverseProxy"))
    .AddServiceDiscoveryDestinationResolver()      // http://catalog-api -> реальна адреса від Aspire
    // X-Correlation-Id у відповіді ставить Gateway: перезаписуємо копію від сервісу, щоб заголовок не дублювався.
    .AddTransforms(t =>
    {
        // Варіант А з методички: Gateway валідує токен і передає сервісам заголовок X-User-Id з claim sub.
        // Заголовок від клієнта видаляється, щоб його не можна було підробити; Authorization форвардиться далі.
        t.AddRequestTransform(ctx =>
        {
            ctx.ProxyRequest.Headers.Remove("X-User-Id");
            if (ctx.HttpContext.User.GetUserId() is { Length: > 0 } userId)
                ctx.ProxyRequest.Headers.TryAddWithoutValidation("X-User-Id", userId);
            return ValueTask.CompletedTask;
        });

        t.AddResponseTransform(ctx =>
    {
        var response = ctx.HttpContext.Response.Headers;
        response[CorrelationIdMiddleware.HeaderName] = ctx.HttpContext.Request.Headers[CorrelationIdMiddleware.HeaderName];
        return ValueTask.CompletedTask;
        });
    });

// Власні метрики Gateway: запити, помилки, тривалість (запити за секунду / середній час / частка помилок).
// Meter створюється через IMeterFactory з DI (після Build), а тут лише підписується OpenTelemetry.
const string MeterName = "Platform.ApiGateway";
builder.Services.AddOpenTelemetry().WithMetrics(m => m.AddMeter(MeterName));

// Лаб. 07: готовність Gateway враховує Aggregator (його /health/ready). Збій -> Degraded: прямі маршрути до
// сервісів працюють і без Aggregator. Клієнт без resilience-обробника — перевірка має показувати реальний стан.
builder.Services.AddHttpClient(AggregatorHealthCheck.ClientName, c => c.BaseAddress = new Uri("http://aggregator"))
    .RemoveAllResilienceHandlers();
builder.Services.AddHealthChecks().AddCheck<AggregatorHealthCheck>("aggregator", HealthStatus.Degraded, ["http", "downstream", "ready"]);

var app = builder.Build();

var meter = app.Services.GetRequiredService<IMeterFactory>().Create(MeterName);
var requests = meter.CreateCounter<long>("gateway.requests", description: "Кількість запитів через Gateway");
var errors = meter.CreateCounter<long>("gateway.errors", description: "Запити зі статусом 5xx або помилкою проксування");
var duration = meter.CreateHistogram<double>("gateway.request.duration", "ms", "Тривалість проксування");

// CorrelationId генерується тут першим (до YARP): якщо клієнт надіслав X-Correlation-Id — зберігається.
app.UseMiddleware<CorrelationIdMiddleware>();
app.UseSerilogRequestLogging(o =>
    o.EnrichDiagnosticContext = (diag, http) => diag.Set("ClientIp", http.Connection.RemoteIpAddress?.ToString()));

app.UsePlatformSecurity();

app.MapReverseProxy(proxy =>
{
    // Виконується в конвеєрі YARP — тут уже відомі маршрут, кластер і призначення.
    proxy.Use(async (context, next) =>
    {
        var logger = context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("Gateway.Routing");
        var sw = Stopwatch.StartNew();
        await next();
        sw.Stop();

        var feature = context.GetReverseProxyFeature();
        var route = context.GetRouteModel()?.Config.RouteId ?? "unknown";
        var cluster = feature.Cluster.Config.ClusterId;
        var destination = feature.ProxiedDestination?.Model.Config.Address ?? "n/a";
        var error = context.Features.Get<IForwarderErrorFeature>();
        var status = context.Response.StatusCode;
        var tags = new KeyValuePair<string, object?>[] { new("route", route), new("cluster", cluster) };

        requests.Add(1, tags);
        duration.Record(sw.Elapsed.TotalMilliseconds, tags);

        if (error is not null)
        {
            errors.Add(1, tags);
            logger.LogError(error.Exception,
                "{Method} {Path} -> route {Route}, cluster {Cluster} failed: {ForwarderError} (status {StatusCode}) in {Elapsed} ms",
                context.Request.Method, context.Request.Path, route, cluster, error.Error, status, sw.ElapsedMilliseconds);
        }
        else
        {
            if (status >= 500) errors.Add(1, tags);
            logger.LogInformation(
                "{Method} {Path} -> route {Route}, cluster {Cluster}, destination {Destination}: {StatusCode}, {ResponseSize} bytes in {Elapsed} ms",
                context.Request.Method, context.Request.Path, route, cluster, destination,
                status, context.Response.ContentLength ?? -1, sw.ElapsedMilliseconds);
        }
    });
});
app.MapDefaultEndpoints();

app.Run();
