using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;

namespace Platform.Tests;

/// <summary>
/// Контрольні точки Лаб. 07 на справжніх endpoints ServiceDefaults: «зупинено SQL Server — /health/live відповідає 200,
/// а /health/ready ні; зупинено Redis — /health/ready показує Degraded», а також startup-перевірка.
/// База й Redis замінені перевірками з потрібним статусом (так само, як AddSqlServer / AddRedis зі своїм failureStatus).
/// </summary>
public class HealthEndpointTests
{
    private static async Task<HttpClient> StartAsync(HealthStatus dbStatus, HealthStatus redisStatus)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.AddDefaultHealthChecks();                                    // self (live) + startup
        builder.Services.AddHealthChecks()
            .AddCheck("orders-db", () => new HealthCheckResult(dbStatus, "db"), ["database", "ready"])
            .AddCheck("redis-cache", () => new HealthCheckResult(redisStatus, "cache"), ["cache", "ready"]);

        var app = builder.Build();
        app.MapDefaultEndpoints();
        await app.StartAsync();
        return app.GetTestClient();
    }

    private static async Task<JsonElement> ReadAsync(HttpResponseMessage response) =>
        JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;

    [Fact]
    public async Task DatabaseDown_LiveIsOk_ReadyIsUnavailable()
    {
        var client = await StartAsync(HealthStatus.Unhealthy, HealthStatus.Healthy);

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health/live")).StatusCode);

        var ready = await client.GetAsync("/health/ready");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, ready.StatusCode);
        var json = await ReadAsync(ready);
        Assert.Equal("Unhealthy", json.GetProperty("status").GetString());
        var checks = json.GetProperty("checks").EnumerateArray().ToDictionary(c => c.GetProperty("name").GetString()!);
        Assert.Equal("Unhealthy", checks["orders-db"].GetProperty("status").GetString());   // деталі кожної перевірки
        Assert.Equal("Healthy", checks["redis-cache"].GetProperty("status").GetString());
    }

    [Fact]
    public async Task RedisDown_ReadyIsDegraded_ButStillServes()
    {
        var client = await StartAsync(HealthStatus.Healthy, HealthStatus.Degraded);

        var ready = await client.GetAsync("/health/ready");

        Assert.Equal(HttpStatusCode.OK, ready.StatusCode);                  // Degraded -> 200: сервіс працює без кешу
        Assert.Equal("Degraded", (await ReadAsync(ready)).GetProperty("status").GetString());
    }

    [Fact]
    public async Task Live_DoesNotCheckDependencies()
    {
        var client = await StartAsync(HealthStatus.Unhealthy, HealthStatus.Unhealthy);

        var live = await client.GetAsync("/health/live");

        Assert.Equal(HttpStatusCode.OK, live.StatusCode);
        Assert.Equal("Healthy", await live.Content.ReadAsStringAsync());     // лише процес: жодних залежностей
    }

    [Fact]
    public async Task Startup_IsHealthy_OnceTheApplicationHasStarted()
    {
        var client = await StartAsync(HealthStatus.Unhealthy, HealthStatus.Unhealthy);

        var startup = await client.GetAsync("/health/startup");

        Assert.Equal(HttpStatusCode.OK, startup.StatusCode);
        Assert.Equal("Healthy", (await ReadAsync(startup)).GetProperty("status").GetString());
    }
}
