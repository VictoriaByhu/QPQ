using Matching.Application.Common.Behaviors;
using Matching.Application.Common.Exceptions;
using Matching.Application.Common.Models;
using Matching.Application.Matches.Commands.GenerateMatches;
using Matching.Application.Metrics;
using MediatR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;

namespace Matching.Tests;

public class MetricsBehaviorTests : IDisposable
{
    private readonly ServiceProvider _provider = new ServiceCollection().AddMetrics().BuildServiceProvider();

    public void Dispose() => _provider.Dispose();

    private System.Diagnostics.Metrics.IMeterFactory Factory => _provider.GetRequiredService<System.Diagnostics.Metrics.IMeterFactory>();

    [Fact]
    public async Task GenerateMatches_CountsMatchesByResult_AndRecordsDuration()
    {
        var behavior = new MetricsBehavior<GenerateMatchesCommand, GenerateMatchesResult>(new MatchingMetrics(Factory));
        using var generated = new MetricCollector<long>(Factory, "Matching.Api", "matching.matches.generated");
        using var duration = new MetricCollector<double>(Factory, "Matching.Api", "matching.operation.duration");

        await behavior.Handle(new GenerateMatchesCommand("u1"), _ => Task.FromResult(new GenerateMatchesResult(3, 1, 0)), default);

        var byResult = generated.GetMeasurementSnapshot().ToDictionary(m => (string)m.Tags["result"]!, m => m.Value);
        Assert.Equal(3, byResult["created"]);
        Assert.Equal(1, byResult["upgraded"]);
        Assert.False(byResult.ContainsKey("skipped"));                       // нульові значення не створюють зайвих рядів
        Assert.Equal("GenerateMatchesCommand", Assert.Single(duration.GetMeasurementSnapshot()).Tags["operation"]);
    }

    [Fact]
    public async Task NotFound_IsRejected_AndFailureDurationIsRecorded()
    {
        var behavior = new MetricsBehavior<GenerateMatchesCommand, GenerateMatchesResult>(new MatchingMetrics(Factory));
        using var rejected = new MetricCollector<long>(Factory, "Matching.Api", "matching.requests.rejected");
        using var duration = new MetricCollector<double>(Factory, "Matching.Api", "matching.operation.duration");

        await Assert.ThrowsAsync<NotFoundException>(() => behavior.Handle(
            new GenerateMatchesCommand("u1"), _ => throw new NotFoundException("Match", "1"), default));

        Assert.Equal("not_found", Assert.Single(rejected.GetMeasurementSnapshot()).Tags["result"]);
        Assert.Equal("failure", Assert.Single(duration.GetMeasurementSnapshot()).Tags["status"]);
    }
}
