using Grpc.Core;
using Grpc.Health.V1;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Platform.Aggregator.HealthChecks;

/// <summary>
/// Перевірка downstream-сервісу за стандартним gRPC Health Checking Protocol (метод Check). Aggregator залежить
/// від Catalog, UserSkills і Matching, тож його готовність (readiness) — це готовність цих сервісів.
/// Статус збою задає реєстрація: для критичного Каталогу — Unhealthy, для некритичних — Degraded
/// (Aggregator все ще повертає часткові відповіді). RpcException перетворюється на статус збою й логується.
/// Перевірка ідемпотентна й не має побічних ефектів у сервісі, який перевіряє.
/// </summary>
public sealed class GrpcDependencyHealthCheck(
    string service, Health.HealthClient client, TimeSpan deadline, ILogger<GrpcDependencyHealthCheck> logger) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken ct = default)
    {
        try
        {
            var reply = await client.CheckAsync(new HealthCheckRequest(),
                deadline: DateTime.UtcNow.Add(deadline), cancellationToken: ct);

            return reply.Status == HealthCheckResponse.Types.ServingStatus.Serving
                ? HealthCheckResult.Healthy($"{service} is serving")
                : new HealthCheckResult(context.Registration.FailureStatus, $"{service} status: {reply.Status}");
        }
        catch (RpcException ex)
        {
            logger.LogWarning(ex, "{Service} health check failed with {StatusCode}", service, ex.StatusCode);
            return new HealthCheckResult(context.Registration.FailureStatus, $"{service} is unavailable ({ex.StatusCode})", ex);
        }
    }
}
