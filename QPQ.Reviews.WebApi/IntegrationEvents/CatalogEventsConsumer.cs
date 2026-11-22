using System.Text.Json;
using Platform.EventBus;
using RabbitMQ.Client;

namespace QPQ.Reviews.WebApi.IntegrationEvents;

public class CatalogEventsConsumer(
    IConnection connection,
    IServiceScopeFactory scopeFactory,
    ILogger<CatalogEventsConsumer> logger)
    : RabbitMqConsumerBase(connection, logger, RabbitMqTopology.ReviewsCatalogSyncQueue)
{
    protected override async Task HandleMessageAsync(
        string? eventType,
        ReadOnlyMemory<byte> body,
        string? messageId,
        string? correlationId,
        CancellationToken ct)
    {
        switch (eventType)
        {
            case nameof(SkillChangedEvent):
                {
                    var @event = JsonSerializer.Deserialize<SkillChangedEvent>(body.Span, EventBusJsonDefaults.Options)
                                 ?? throw new JsonException("Empty SkillChangedEvent payload");

                    await using var scope = scopeFactory.CreateAsyncScope();
                    var handler = scope.ServiceProvider.GetRequiredService<SkillChangedHandler>();
                    await handler.HandleAsync(@event, ct);
                    break;
                }
            default:
                logger.LogWarning(
                    "Unknown event type '{EventType}' for message {MessageId} (CorrelationId: {CorrelationId}). Skipping.",
                    eventType, messageId, correlationId);
                break;
        }
    }
}