using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;

namespace Platform.ServiceDefaults.Health;

/// <summary>
/// Startup-перевірка: Unhealthy, доки застосунок не завершив запуск (міграції, сідінг, hosted services), далі Healthy.
/// Оркестратор (Kubernetes startupProbe) не вмикає liveness/readiness, поки ця перевірка не пройде, тож повільний
/// старт не призводить до зайвих перезапусків.
/// </summary>
public sealed class StartupHealthCheck : IHealthCheck
{
    private volatile bool _started;

    public StartupHealthCheck(IHostApplicationLifetime lifetime) =>
        lifetime.ApplicationStarted.Register(() => _started = true);

    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken ct = default) =>
        Task.FromResult(_started
            ? HealthCheckResult.Healthy("Application has started")
            : HealthCheckResult.Unhealthy("Application is still starting (migrations, seeding, hosted services)"));
}
