using System.Diagnostics.Metrics;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;
using Platform.Metrics;

namespace Platform.Tests;

/// <summary>Проста IMeterFactory для тестів: Meter, створений через фабрику, не потрапляє в глобальний реєстр.</summary>
public sealed class TestMeterFactory : IMeterFactory
{
    private readonly List<Meter> _meters = [];

    public Meter Create(MeterOptions options)
    {
        var meter = new Meter(options.Name, options.Version, options.Tags, scope: this);
        _meters.Add(meter);
        return meter;
    }

    public void Dispose() => _meters.ForEach(m => m.Dispose());
}

public class ServiceMetricsTests : IDisposable
{
    private sealed class DemoMetrics(IMeterFactory factory) : ServiceMetrics(factory, "Demo.Api", "demo");

    private readonly TestMeterFactory _factory = new();
    public void Dispose() => _factory.Dispose();

    [Fact]
    public async Task Duration_IsRecorded_ForSuccessfulOperation()
    {
        var metrics = new DemoMetrics(_factory);
        using var duration = new MetricCollector<double>(_factory, "Demo.Api", "demo.operation.duration");

        await metrics.MeasureAsync("create", () => Task.FromResult(42));

        var m = Assert.Single(duration.GetMeasurementSnapshot());
        Assert.Equal("create", m.Tags["operation"]);
        Assert.Equal("success", m.Tags["status"]);
        Assert.True(m.Value >= 0);
    }

    [Fact]
    public async Task Duration_IsRecorded_AlsoForFailedOperation()
    {
        // Тривалість невдалих виконань теж записується — інакше картина продуктивності викривлена.
        var metrics = new DemoMetrics(_factory);
        using var duration = new MetricCollector<double>(_factory, "Demo.Api", "demo.operation.duration");

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            metrics.MeasureAsync<int>("confirm", () => throw new InvalidOperationException("boom")));

        var m = Assert.Single(duration.GetMeasurementSnapshot());
        Assert.Equal("failure", m.Tags["status"]);
    }

    [Fact]
    public async Task InFlightGauge_ShowsRunningOperations_ThenReturnsToZero()
    {
        var metrics = new DemoMetrics(_factory);
        using var gauge = new MetricCollector<int>(_factory, "Demo.Api", "demo.operations.in_flight");
        var release = new TaskCompletionSource();

        var running = metrics.MeasureAsync("slow", () => release.Task);
        gauge.RecordObservableInstruments();
        Assert.Equal(1, gauge.LastMeasurement!.Value);

        release.SetResult();
        await running;
        gauge.RecordObservableInstruments();
        Assert.Equal(0, gauge.LastMeasurement!.Value);
    }
}
