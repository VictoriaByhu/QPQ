using System.Diagnostics.Metrics;
using FluentValidation;
using Matching.Application.Common.Exceptions;
using Matching.Domain.Exceptions;
using Platform.Metrics;

namespace Matching.Application.Metrics;

/// <summary>
/// Бізнес-метрики Matching (Meter "Matching.Api", Singleton): кількість підібраних пар за результатом підбору
/// (created / upgraded / skipped), зміни статусу пар за новим статусом і запити, відхилені бізнес-правилами
/// (result = validation / conflict / not_found / domain). Тривалість і «операції в роботі» — зі спільного ServiceMetrics.
/// </summary>
public sealed class MatchingMetrics : ServiceMetrics
{
    private readonly Counter<long> _matchesGenerated, _statusChanged, _rejected;

    public MatchingMetrics(IMeterFactory meterFactory) : base(meterFactory, "Matching.Api", "matching")
    {
        _matchesGenerated = Meter.CreateCounter<long>("matching.matches.generated", unit: "{match}",
            description: "Matches produced by matchmaking runs, by result");
        _statusChanged = Meter.CreateCounter<long>("matching.matches.status_changed", unit: "{match}",
            description: "Match status changes, by new status");
        _rejected = Meter.CreateCounter<long>("matching.requests.rejected", unit: "{request}",
            description: "Requests rejected by business rules");
    }

    public void MatchesGenerated(int created, int upgraded, int skipped)
    {
        if (created > 0) _matchesGenerated.Add(created, new KeyValuePair<string, object?>(ResultTag, "created"));
        if (upgraded > 0) _matchesGenerated.Add(upgraded, new KeyValuePair<string, object?>(ResultTag, "upgraded"));
        if (skipped > 0) _matchesGenerated.Add(skipped, new KeyValuePair<string, object?>(ResultTag, "skipped"));
    }

    public void StatusChanged(string status) =>
        _statusChanged.Add(1, new KeyValuePair<string, object?>("match.status", status));

    public void Rejected(string operation, Exception ex)
    {
        var result = ex switch
        {
            ValidationException => "validation",
            ConflictException => "conflict",
            NotFoundException => "not_found",
            DomainException => "domain",
            _ => null
        };
        if (result is null) return;
        _rejected.Add(1,
            new KeyValuePair<string, object?>(OperationTag, operation),
            new KeyValuePair<string, object?>(ResultTag, result));
    }
}
