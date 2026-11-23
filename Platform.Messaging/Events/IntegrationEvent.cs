namespace Platform.Messaging.Events;

/// <summary>
/// Базовий тип подій між сервісами. Подія незмінна (record) і самодостатня: споживач не звертається
/// до власника даних по додаткові відомості. EventId потрібен для ідемпотентності, CorrelationId — для трасування.
/// </summary>
public abstract record IntegrationEvent
{
    public Guid EventId { get; init; } = Guid.NewGuid();
    public DateTime OccurredAt { get; init; } = DateTime.UtcNow;
    public string? CorrelationId { get; init; }

    /// <summary>Версія схеми: нові поля додаються, наявні не перейменовуються й не видаляються.</summary>
    public int SchemaVersion { get; init; } = 1;
}
