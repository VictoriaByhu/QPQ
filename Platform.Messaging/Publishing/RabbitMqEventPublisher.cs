using System.Diagnostics;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Platform.Messaging.Events;
using Platform.Messaging.Tracing;
using RabbitMQ.Client;

namespace Platform.Messaging.Publishing;

/// <summary>
/// Публікує події в RabbitMQ: JSON (System.Text.Json), persistent-доставка, MessageId = EventId, тип події й
/// CorrelationId в заголовках, контекст трасування — у traceparent. Канал створюється на кожну публікацію
/// (IConnection — один на застосунок, канали недорогі й не потокобезпечні); publisher confirms гарантують,
/// що брокер прийняв повідомлення, перш ніж метод завершиться.
/// </summary>
public sealed class RabbitMqEventPublisher(
    IConnection connection, MessagingMetrics metrics, ILogger<RabbitMqEventPublisher> logger) : IEventPublisher
{
    private static readonly CreateChannelOptions ConfirmedChannel = new(
        publisherConfirmationsEnabled: true, publisherConfirmationTrackingEnabled: true);

    private readonly SemaphoreSlim _exchangeGate = new(1, 1);
    private bool _exchangeDeclared;

    public async Task PublishAsync<T>(T @event, string exchange, string routingKey, CancellationToken ct = default)
        where T : IntegrationEvent
    {
        var eventType = typeof(T).Name;
        using var activity = TracePropagation.StartPublisherActivity(exchange, routingKey, @event.EventId.ToString(), eventType);
        try
        {
            await using var channel = await connection.CreateChannelAsync(ConfirmedChannel, ct);
            await EnsureExchangeAsync(channel, ct);

            var props = new BasicProperties
            {
                Persistent = true,                                      // повідомлення переживе перезапуск брокера
                ContentType = "application/json",
                MessageId = @event.EventId.ToString(),                  // ключ ідемпотентності на боці споживача
                Type = eventType,
                Timestamp = new AmqpTimestamp(new DateTimeOffset(@event.OccurredAt, TimeSpan.Zero).ToUnixTimeSeconds()),
                Headers = new Dictionary<string, object?>
                {
                    ["x-correlation-id"] = @event.CorrelationId,
                    ["x-schema-version"] = @event.SchemaVersion
                }
            };
            TracePropagation.Inject(props);                             // traceparent: наскрізний trace через брокер

            var body = JsonSerializer.SerializeToUtf8Bytes(@event, @event.GetType(), JsonDefaults.Options);
            await channel.BasicPublishAsync(exchange, routingKey, mandatory: false, props, body, ct);

            metrics.Published(eventType, routingKey);
            logger.LogInformation(
                "Published {EventType} {EventId} to {Exchange}/{RoutingKey} (correlation {CorrelationId})",
                eventType, @event.EventId, exchange, routingKey, @event.CorrelationId);
        }
        catch (Exception ex)
        {
            activity?.SetStatus(ActivityStatusCode.Error, ex.Message);
            logger.LogError(ex, "Failed to publish {EventType} {EventId} to {Exchange}/{RoutingKey}",
                eventType, @event.EventId, exchange, routingKey);
            throw;
        }
    }

    // Exchange оголошується один раз за життя publisher-а: публікація можлива й до старту споживачів.
    private async Task EnsureExchangeAsync(IChannel channel, CancellationToken ct)
    {
        if (_exchangeDeclared) return;
        await _exchangeGate.WaitAsync(ct);
        try
        {
            if (_exchangeDeclared) return;
            await MessagingTopology.DeclareCatalogExchangeAsync(channel, ct);
            _exchangeDeclared = true;
        }
        finally
        {
            _exchangeGate.Release();
        }
    }
}
