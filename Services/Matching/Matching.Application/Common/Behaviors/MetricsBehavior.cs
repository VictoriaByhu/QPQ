using Matching.Application.Common.Models;
using Matching.Application.Matches.Commands.UpdateMatchStatus;
using Matching.Application.Metrics;
using MediatR;

namespace Matching.Application.Common.Behaviors;

/// <summary>
/// Зовнішній behavior конвеєра MediatR: вимірює тривалість кожного запиту/команди для ВСІХ виконань (і невдалих),
/// веде лічильник «операцій у роботі», фіксує відхилення бізнес-правилами та бізнес-події (підбір пар, зміна статусу).
/// Назва операції — ім'я типу запиту (скінченна множина), тому тег operation має низьку кардинальність.
/// </summary>
public sealed class MetricsBehavior<TRequest, TResponse>(MatchingMetrics metrics)
    : IPipelineBehavior<TRequest, TResponse> where TRequest : notnull
{
    public Task<TResponse> Handle(TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken ct)
    {
        var operation = typeof(TRequest).Name;
        return metrics.MeasureAsync(operation, async () =>
        {
            try
            {
                var response = await next(ct);
                switch (request, response)
                {
                    case (_, GenerateMatchesResult r):
                        metrics.MatchesGenerated(r.Created, r.Upgraded, r.Skipped);
                        break;
                    case (UpdateMatchStatusCommand cmd, _):
                        metrics.StatusChanged(cmd.Status);
                        break;
                }
                return response;
            }
            catch (Exception ex)
            {
                metrics.Rejected(operation, ex);
                throw;
            }
        });
    }
}
