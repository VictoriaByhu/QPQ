using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace Platform.Metrics;

/// <summary>
/// Основа класу метрик сервісу (Catalog.Api, UserSkills.Api, Matching.Api, Platform.Aggregator). Створює Meter через
/// IMeterFactory з DI і надає три спільні інструменти, назви яких мають префікс сервісу:
///   • {prefix}.operation.duration — Histogram&lt;double&gt; у мс. Тривалість записується для ВСІХ виконань, включно з невдалими
///     (тег status = success|failure), інакше картина продуктивності була б викривлена;
///   • {prefix}.operations.in_flight — ObservableGauge: скільки операцій виконується просто зараз (знімок стану, а не накопичення);
///   • похідні класи додають власні бізнес-лічильники (Counter&lt;long&gt;) через <see cref="Meter"/>.
/// Клас реєструється як Singleton. Імена тегів однакові в усіх сервісах: operation, status, result.
/// Теги мають низьку кардинальність (назва операції, результат) — ідентифікатори користувачів і запитів у теги не потрапляють.
/// </summary>
public abstract class ServiceMetrics
{
    public const string OperationTag = "operation";
    public const string StatusTag = "status";
    public const string ResultTag = "result";

    private readonly Histogram<double> _duration;
    private int _inFlight;

    protected ServiceMetrics(IMeterFactory meterFactory, string meterName, string prefix)
    {
        Meter = meterFactory.Create(meterName);
        _duration = Meter.CreateHistogram<double>($"{prefix}.operation.duration", unit: "ms",
            description: "Duration of business operations (all executions, including failed ones)");
        Meter.CreateObservableGauge($"{prefix}.operations.in_flight", () => Volatile.Read(ref _inFlight),
            unit: "{operation}", description: "Operations being executed right now");
    }

    protected Meter Meter { get; }

    /// <summary>Виконує операцію, вимірюючи тривалість через Stopwatch; результат фіксується і при винятку.</summary>
    public async Task<T> MeasureAsync<T>(string operation, Func<Task<T>> action)
    {
        Interlocked.Increment(ref _inFlight);
        var sw = Stopwatch.StartNew();
        var success = false;
        try
        {
            var result = await action();
            success = true;
            return result;
        }
        finally
        {
            RecordDuration(operation, success, sw.Elapsed.TotalMilliseconds);
            Interlocked.Decrement(ref _inFlight);
        }
    }

    public async Task MeasureAsync(string operation, Func<Task> action) =>
        await MeasureAsync<bool>(operation, async () => { await action(); return true; });

    public void RecordDuration(string operation, bool success, double milliseconds) =>
        _duration.Record(milliseconds,
            new KeyValuePair<string, object?>(OperationTag, operation),
            new KeyValuePair<string, object?>(StatusTag, success ? "success" : "failure"));
}
