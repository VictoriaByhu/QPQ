using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace UserSkills.Api.HealthChecks;

/// <summary>Health checks сервісу (Лаб. 07): залежності з тегом "ready" збирає /health/ready;
/// gRPC Health Checking Protocol віддає той самий стан для Aggregator (порт gRPC).</summary>
public static class UserSkillsHealthChecks
{
    public static IServiceCollection AddUserSkillsHealthChecks(this IServiceCollection services, string connectionString)
    {
        services.AddHealthChecks()
            .AddSqlServer(connectionString, name: "userskills-db", failureStatus: HealthStatus.Unhealthy,
                tags: ["database", "sql", "ready"], timeout: TimeSpan.FromSeconds(5));
        services.AddGrpcHealthChecks(o => o.Services.Map("", r => r.Tags.Contains("ready")));
        return services;
    }
}
