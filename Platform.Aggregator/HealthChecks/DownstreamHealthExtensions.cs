#pragma warning disable EXTEXP0001   // RemoveAllResilienceHandlers: health check не має повторів і circuit breaker
using Grpc.Health.V1;
using Grpc.Net.ClientFactory;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Platform.Aggregator.HealthChecks;

public static class DownstreamHealthExtensions
{
    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(2);

    /// <summary>
    /// Реєструє перевірки трьох downstream-сервісів (тег "ready"). Для кожного — окремий gRPC Health-клієнт
    /// без resilience-обробника: health check має показувати реальний стан сервісу негайно, а не результат повторів
    /// чи розімкненого circuit breaker (їхній стан видно в метриках Polly).
    /// </summary>
    public static IServiceCollection AddDownstreamHealthChecks(this IServiceCollection services)
    {
        var health = services.AddHealthChecks();
        Add(services, health, "catalog-api", "http://_grpc.catalog-api", HealthStatus.Unhealthy);    // критичний: без нього відповіді немає
        Add(services, health, "userskills-api", "http://_grpc.userskills-api", HealthStatus.Degraded); // некритичний: часткова відповідь
        Add(services, health, "matching-api", "http://_grpc.matching-api", HealthStatus.Degraded);
        return services;
    }

    private static void Add(IServiceCollection services, IHealthChecksBuilder health,
        string name, string address, HealthStatus failureStatus)
    {
        var clientName = $"{name}-health";
        services.AddGrpcClient<Health.HealthClient>(clientName, o => o.Address = new Uri(address))
            .RemoveAllResilienceHandlers();

        health.Add(new HealthCheckRegistration(
            name,
            sp => new GrpcDependencyHealthCheck(
                name,
                sp.GetRequiredService<GrpcClientFactory>().CreateClient<Health.HealthClient>(clientName),
                Deadline,
                sp.GetRequiredService<ILogger<GrpcDependencyHealthCheck>>()),
            failureStatus,
            tags: ["grpc", "downstream", "ready"],
            timeout: TimeSpan.FromSeconds(3)));
    }
}
