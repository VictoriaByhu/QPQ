using System.Diagnostics.Metrics;
using Platform.Metrics;

namespace Platform.Aggregator.Services;

/// <summary>
/// Бізнес-метрики Aggregator (Meter "Platform.Aggregator", Singleton):
///   • aggregator.skill.requests — запити картки навички за результатом (full / partial / not_found / unavailable) і попаданням у кеш;
///   • aggregator.downstream.failures — збої downstream-сервісів за назвою сервісу (скільки разів довелося віддати часткову відповідь);
///   • aggregator.operation.duration / aggregator.operations.in_flight — тривалість і «в роботі» зі спільного ServiceMetrics.
/// Співвідношення partial до full — головний показник того, наскільки resilience-політики справді рятують відповіді.
/// </summary>
public sealed class AggregatorMetrics : ServiceMetrics
{
    private readonly Counter<long> _requests, _downstreamFailures;

    public AggregatorMetrics(IMeterFactory meterFactory) : base(meterFactory, "Platform.Aggregator", "aggregator")
    {
        _requests = Meter.CreateCounter<long>("aggregator.skill.requests", unit: "{request}",
            description: "Full skill card requests by result and cache hit");
        _downstreamFailures = Meter.CreateCounter<long>("aggregator.downstream.failures", unit: "{call}",
            description: "Downstream calls that failed and were degraded to a partial response");
    }

    public void SkillRequest(string result, bool cacheHit) =>
        _requests.Add(1,
            new KeyValuePair<string, object?>(ResultTag, result),
            new KeyValuePair<string, object?>("cache.hit", cacheHit));

    public void DownstreamFailed(string service) =>
        _downstreamFailures.Add(1, new KeyValuePair<string, object?>("service", service));
}
