using Grpc.Core;
using Grpc.Health.V1;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Platform.Aggregator.HealthChecks;
using Platform.Aggregator.Services;
using Platform.ServiceDefaults.Health;

namespace Platform.Tests;

public class DownstreamHealthCheckTests
{
    private static HealthCheckContext Context(HealthStatus failureStatus) => new()
    {
        Registration = new HealthCheckRegistration("catalog-api", _ => null!, failureStatus, null)
    };

    private static Health.HealthClient ClientReturning(HealthCheckResponse.Types.ServingStatus status)
    {
        var client = Substitute.For<Health.HealthClient>();
        client.CheckAsync(Arg.Any<HealthCheckRequest>(), Arg.Any<Metadata>(), Arg.Any<DateTime?>(), Arg.Any<CancellationToken>())
            .Returns(new AsyncUnaryCall<HealthCheckResponse>(
                Task.FromResult(new HealthCheckResponse { Status = status }),
                Task.FromResult(new Metadata()), () => Status.DefaultSuccess, () => new Metadata(), () => { }));
        return client;
    }

    private static GrpcDependencyHealthCheck Check(Health.HealthClient client) =>
        new("catalog-api", client, TimeSpan.FromSeconds(2), NullLogger<GrpcDependencyHealthCheck>.Instance);

    [Fact]
    public async Task Serving_IsHealthy()
    {
        var result = await Check(ClientReturning(HealthCheckResponse.Types.ServingStatus.Serving))
            .CheckHealthAsync(Context(HealthStatus.Unhealthy));
        Assert.Equal(HealthStatus.Healthy, result.Status);
    }

    [Theory]
    [InlineData(HealthStatus.Unhealthy)]   // критичний Каталог
    [InlineData(HealthStatus.Degraded)]    // некритичні UserSkills / Matching
    public async Task NotServing_UsesRegisteredFailureStatus(HealthStatus failureStatus)
    {
        var result = await Check(ClientReturning(HealthCheckResponse.Types.ServingStatus.NotServing))
            .CheckHealthAsync(Context(failureStatus));
        Assert.Equal(failureStatus, result.Status);
    }

    [Theory]
    [InlineData(HealthStatus.Unhealthy)]
    [InlineData(HealthStatus.Degraded)]
    public async Task RpcException_IsConvertedToFailureStatus(HealthStatus failureStatus)
    {
        var client = Substitute.For<Health.HealthClient>();
        client.CheckAsync(Arg.Any<HealthCheckRequest>(), Arg.Any<Metadata>(), Arg.Any<DateTime?>(), Arg.Any<CancellationToken>())
            .Returns<AsyncUnaryCall<HealthCheckResponse>>(_ => throw new RpcException(new Status(StatusCode.Unavailable, "down")));

        var result = await Check(client).CheckHealthAsync(Context(failureStatus));

        Assert.Equal(failureStatus, result.Status);
        Assert.IsType<RpcException>(result.Exception);
    }

    [Fact]
    public async Task StartupCheck_IsUnhealthyUntilApplicationStarted()
    {
        using var started = new CancellationTokenSource();
        var lifetime = Substitute.For<IHostApplicationLifetime>();
        lifetime.ApplicationStarted.Returns(started.Token);
        var check = new StartupHealthCheck(lifetime);

        Assert.Equal(HealthStatus.Unhealthy, (await check.CheckHealthAsync(new HealthCheckContext())).Status);
        started.Cancel();
        Assert.Equal(HealthStatus.Healthy, (await check.CheckHealthAsync(new HealthCheckContext())).Status);
    }

    [Fact]
    public void AggregatorMetrics_CountRequestsByResultAndDownstreamFailuresByService()
    {
        using var factory = new TestMeterFactory();
        var metrics = new AggregatorMetrics(factory);
        using var requests = new MetricCollector<long>(factory, "Platform.Aggregator", "aggregator.skill.requests");
        using var failures = new MetricCollector<long>(factory, "Platform.Aggregator", "aggregator.downstream.failures");

        metrics.SkillRequest("partial", cacheHit: false);
        metrics.SkillRequest("full", cacheHit: true);
        metrics.DownstreamFailed("matching-api");

        var snapshot = requests.GetMeasurementSnapshot();
        Assert.Equal(2, snapshot.Count);
        Assert.Contains(snapshot, m => (string?)m.Tags["result"] == "partial" && (bool?)m.Tags["cache.hit"] == false);
        Assert.Equal("matching-api", failures.LastMeasurement!.Tags["service"]);
    }
}
