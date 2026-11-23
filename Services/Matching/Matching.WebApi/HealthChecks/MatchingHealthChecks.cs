using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using MongoDB.Driver;

namespace Matching.WebApi.HealthChecks;

/// <summary>Health checks сервісу (Лаб. 07): залежності з тегом "ready" збирає /health/ready;
/// gRPC Health Checking Protocol віддає той самий стан для Aggregator (порт gRPC).</summary>
public static class MatchingHealthChecks
{
    public static IServiceCollection AddMatchingHealthChecks(this IServiceCollection services)
    {
        // MongoDB: команда ping через зареєстрований IMongoClient.
        services.AddHealthChecks()
            .AddMongoDb(sp => sp.GetRequiredService<IMongoClient>(), name: "matching-db", failureStatus: HealthStatus.Unhealthy,
                tags: ["database", "mongodb", "ready"], timeout: TimeSpan.FromSeconds(5));
        services.AddGrpcHealthChecks(o => o.Services.Map("", r => r.Tags.Contains("ready")));
        return services;
    }
}
