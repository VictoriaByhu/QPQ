using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Platform.ApiGateway;

/// <summary>Перевіряє готовність Aggregator (GET /health/ready) через service discovery; статус збою задає реєстрація (Degraded).</summary>
public sealed class AggregatorHealthCheck(IHttpClientFactory factory, ILogger<AggregatorHealthCheck> logger) : IHealthCheck
{
    public const string ClientName = "aggregator-health";

    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken ct = default)
    {
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(2));
            using var response = await factory.CreateClient(ClientName).GetAsync("/health/ready", timeout.Token);
            return response.IsSuccessStatusCode
                ? HealthCheckResult.Healthy("aggregator is ready")
                : new HealthCheckResult(context.Registration.FailureStatus, $"aggregator returned {(int)response.StatusCode}");
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException && !ct.IsCancellationRequested)
        {
            logger.LogWarning(ex, "aggregator health check failed");
            return new HealthCheckResult(context.Registration.FailureStatus, "aggregator is unavailable", ex);
        }
    }
}
