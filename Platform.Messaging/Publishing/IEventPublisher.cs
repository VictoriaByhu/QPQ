using Microsoft.Extensions.Logging;
using Platform.Messaging.Events;

namespace Platform.Messaging.Publishing;

/// <summary>
/// Публікація подій. Викликається лише ПІСЛЯ успішного збереження змін у базі: якщо транзакція не вдалася,
/// подія не публікується. Publisher нічого не знає про споживачів — розподіл по чергах робить exchange.
/// </summary>
public interface IEventPublisher
{
    Task PublishAsync<T>(T @event, string exchange, string routingKey, CancellationToken ct = default)
        where T : IntegrationEvent;
}

/// <summary>Заглушка, коли брокер не налаштовано (тести, запуск сервісу без AppHost): подія лише логується.</summary>
public sealed class NoOpEventPublisher(ILogger<NoOpEventPublisher> logger) : IEventPublisher
{
    public Task PublishAsync<T>(T @event, string exchange, string routingKey, CancellationToken ct = default)
        where T : IntegrationEvent
    {
        logger.LogDebug("Message broker is not configured, {EventType} {EventId} was not published",
            typeof(T).Name, @event.EventId);
        return Task.CompletedTask;
    }
}
