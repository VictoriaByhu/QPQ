using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;

namespace Platform.Caching;

public static class CacheExtensions
{
    /// <summary>
    /// Підключає двохрівневий кеш сервісу. L1 — IMemoryCache з обмеженням розміру (кожен запис має Size, найстаріші
    /// витісняються за пріоритетом і терміном життя); L2 — Redis через Aspire (ресурс "redis" в AppHost ->
    /// ConnectionStrings:redis). Без рядка підключення (запуск поза Aspire, тести) L2 замінює IDistributedCache у пам'яті.
    /// </summary>
    public static IHostApplicationBuilder AddTwoLevelCache(
        this IHostApplicationBuilder builder, string service, int sizeLimit = 10_000)
    {
        builder.Services.AddMemoryCache(o =>
        {
            o.SizeLimit = sizeLimit;                // у «одиницях» Size записів
            o.TrackStatistics = true;               // для метрик розміру L1 і health check
        });
        builder.AddRedisCache();

        builder.Services.AddSingleton(new CacheOptions(service));
        builder.Services.AddSingleton<CacheMetrics>();
        builder.Services.AddSingleton<ITwoLevelCache, TwoLevelCache>();
        builder.Services.AddHealthChecks().AddCheck<CacheHealthCheck>("cache", tags: ["cache", "ready"]);   // статистика кешу
        return builder;
    }

    /// <summary>
    /// Підключає розподілений кеш Redis (ресурс "redis" з AppHost) і його health check. Кеш — необов'язкова залежність:
    /// недоступний Redis не ламає сервіс (читання йдуть з бази даних), тому перевірка має статус збою Degraded, а не Unhealthy,
    /// і /health/ready повертає HTTP 200 із позначкою Degraded. Вбудований health check Aspire-інтеграції вимкнено,
    /// бо він завжди Unhealthy; замість нього — AddRedis (команда PING, таймаут 3 с) з потрібним статусом.
    /// Без рядка підключення (запуск поза Aspire, тести) L2 замінює IDistributedCache у пам'яті.
    /// </summary>
    public static IHostApplicationBuilder AddRedisCache(this IHostApplicationBuilder builder)
    {
        var connectionString = builder.Configuration.GetConnectionString("redis");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            builder.Services.AddDistributedMemoryCache();
            return builder;
        }

        builder.AddRedisDistributedCache("redis", settings => settings.DisableHealthChecks = true);
        builder.Services.AddHealthChecks().AddRedis(
            connectionString,
            name: "redis-cache",
            failureStatus: HealthStatus.Degraded,                  // кеш необов'язковий (graceful degradation)
            tags: ["cache", "redis", "ready"],
            timeout: TimeSpan.FromSeconds(3));
        return builder;
    }

    /// <summary>
    /// Параметри запису L1: обов'язковий Size (бо заданий SizeLimit), absolute expiration (жорстка межа життя),
    /// sliding expiration (продовжується при читанні, лише для гарячих даних), пріоритет витіснення та колбек витіснення.
    /// </summary>
    public static MemoryCacheEntryOptions CreateEntryOptions(CachePolicy policy, Action<EvictionReason>? onEvicted = null)
    {
        var options = new MemoryCacheEntryOptions
        {
            Size = 1,                                              // кожен запис займає 1 «одиницю» з SizeLimit
            AbsoluteExpirationRelativeToNow = policy.L1Absolute,   // absolute expiration (коротша за L2)
            Priority = CacheItemPriority.Normal                    // порядок витіснення при досягненні SizeLimit
        };
        if (policy.L1Sliding is { } sliding) options.SlidingExpiration = sliding;   // sliding expiration
        if (onEvicted is not null)
            options.RegisterPostEvictionCallback((_, _, reason, _) => onEvicted(reason));
        return options;
    }

    /// <summary>GET /health/cache — JSON зі статистикою кешу (hits/misses/hitRatio за рівнями, доступність Redis).</summary>
    public static WebApplication MapCacheHealth(this WebApplication app)
    {
        app.MapHealthChecks("/health/cache", new HealthCheckOptions
        {
            Predicate = r => r.Name == "cache",
            ResponseWriter = CacheHealthCheck.WriteResponse
        });
        return app;
    }
}
