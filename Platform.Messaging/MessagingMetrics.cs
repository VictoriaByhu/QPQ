using System.Diagnostics.Metrics;

namespace Platform.Messaging;

/// <summary>
/// Метрики асинхронної комунікації (Meter "Platform.Messaging"; Meter створюється через IMeterFactory).
/// Асинхронні збої «тихі»: на відміну від HTTP-виклику, немає клієнта, який одразу побачить помилку,
/// тому глибина DLQ і лічильники результатів обробки — основний сигнал для моніторингу.
/// </summary>
public sealed class MessagingMetrics
{
    public const string MeterName = "Platform.Messaging";

    private readonly Counter<long> _published;
    private readonly Counter<long> _consumed;
    private readonly Dictionary<string, int> _dlqDepth = new();
    private readonly object _gate = new();

    public MessagingMetrics(IMeterFactory meterFactory)
    {
        var meter = meterFactory.Create(MeterName);
        _published = meter.CreateCounter<long>("messaging.events.published", unit: "{event}",
            description: "Опубліковані події (тег event.type, routing_key).");
        _consumed = meter.CreateCounter<long>("messaging.events.consumed", unit: "{event}",
            description: "Оброблені повідомлення за результатом: acked, duplicate, retried, dead_lettered.");
        meter.CreateObservableGauge("messaging.dlq.depth", ObserveDlqDepth, unit: "{message}",
            description: "Кількість повідомлень у dead letter queue (тег queue).");
    }

    public void Published(string eventType, string routingKey) =>
        _published.Add(1, new("event.type", eventType), new("routing_key", routingKey));

    public void Consumed(string queue, string eventType, string outcome) =>
        _consumed.Add(1, new("queue", queue), new("event.type", eventType), new("outcome", outcome));

    public void SetDlqDepth(string queue, int depth)
    {
        lock (_gate) _dlqDepth[queue] = depth;
    }

    private IEnumerable<Measurement<int>> ObserveDlqDepth()
    {
        lock (_gate)
            return _dlqDepth.Select(kv => new Measurement<int>(kv.Value, new KeyValuePair<string, object?>("queue", kv.Key))).ToList();
    }
}
