using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Catalog.Api.HealthChecks;

/// <summary>Health checks сервісу (Лаб. 07): залежності з тегом "ready" збирає /health/ready;
/// gRPC Health Checking Protocol віддає той самий стан для Aggregator (порт gRPC).</summary>
public static class CatalogHealthChecks
{
    public static IServiceCollection AddCatalogHealthChecks(this IServiceCollection services, string connectionString)
    {
        // База — Unhealthy (без неї сервіс не працює); короткий таймаут — швидке виявлення збою.
        services.AddHealthChecks()
            .AddSqlServer(connectionString, name: "catalog-db", failureStatus: HealthStatus.Unhealthy,
                tags: ["database", "sql", "ready"], timeout: TimeSpan.FromSeconds(5));
        services.AddGrpcHealthChecks(o => o.Services.Map("", r => r.Tags.Contains("ready")));
        return services;
    }
}
