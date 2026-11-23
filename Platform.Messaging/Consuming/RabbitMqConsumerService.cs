using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Platform.Messaging.Events;
using Platform.Messaging.Tracing;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace Platform.Messaging.Consuming;

/// <summary>
/// Довготривалий споживач черги (BackgroundService) з ручним підтвердженням. Рішення щодо кожного повідомлення:
///  • успіх (або дублікат) → BasicAck;
///  • тимчасовий збій → повторна публікація в ту саму чергу зі збільшеним x-retry-count, оригінал підтверджується
///    (requeue не дає змінити заголовок, тому лічильник спроб так порахувати не можна);
///  • постійний збій або вичерпані спроби → BasicNack(requeue: false) → dead letter exchange → DLQ.
/// Контекст трасування відновлюється з traceparent, тож обробка стає нащадком HTTP-запиту, що спричинив подію.
/// </summary>
internal sealed class RabbitMqConsumerService(
    IServiceProvider services,
    IServiceScopeFactory scopes,
    ConsumerSettings settings,
    MessagingMetrics metrics,
    ILogger<RabbitMqConsumerService> logger) : BackgroundService
{
    private const string RetryHeader = "x-retry-count";
    private const int ConnectAttempts = 10;

    private IChannel? _channel;
    private CancellationToken _stopping;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _stopping = stoppingToken;
        try
        {
            var connection = await ConnectAsync(stoppingToken);

            _channel = await connection.CreateChannelAsync(cancellationToken: stoppingToken);
            await MessagingTopology.DeclareConsumerQueueAsync(_channel, settings.Queue, settings.BindingKey, stoppingToken);

            // Скільки непідтверджених повідомлень споживач тримає одночасно (справедливий розподіл між competing consumers).
            await _channel.BasicQosAsync(prefetchSize: 0, settings.Prefetch, global: false, stoppingToken);

            var consumer = new AsyncEventingBasicConsumer(_channel);
            consumer.ReceivedAsync += OnMessageAsync;
            await _channel.BasicConsumeAsync(settings.Queue, autoAck: false, consumer, stoppingToken);

            logger.LogInformation("Consumer started: queue {Queue}, binding {BindingKey}, handlers {Handlers}",
                settings.Queue, settings.BindingKey, string.Join(", ", settings.Routes.Keys));

            await Task.Delay(Timeout.Infinite, stoppingToken);        // працюємо, доки не зупинять застосунок
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // коректна зупинка
        }
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await base.StopAsync(cancellationToken);
        if (_channel is not null)
        {
            try { await _channel.CloseAsync(cancellationToken); }
            catch (Exception ex) { logger.LogDebug(ex, "Channel close failed on shutdown"); }
            _channel.Dispose();
        }
    }

    // Брокер може стартувати повільніше за сервіс: кілька спроб із наростаючою паузою.
    private async Task<IConnection> ConnectAsync(CancellationToken ct)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return services.GetRequiredService<IConnection>();
            }
            catch (Exception ex) when (attempt < ConnectAttempts)
            {
                logger.LogWarning(ex, "RabbitMQ is not reachable (attempt {Attempt}/{Max}), retrying",
                    attempt, ConnectAttempts);
                await Task.Delay(TimeSpan.FromSeconds(Math.Min(2 * attempt, 10)), ct);
            }
        }
    }

    private async Task OnMessageAsync(object sender, BasicDeliverEventArgs ea)
    {
        var eventType = ea.BasicProperties.Type ?? "unknown";
        using var activity = TracePropagation.StartConsumerActivity(ea, settings.Queue);
        using var logScope = logger.BeginScope(new Dictionary<string, object?>
        {
            ["CorrelationId"] = ReadStringHeader(ea, "x-correlation-id"),
            ["EventId"] = ea.BasicProperties.MessageId,
            ["EventType"] = eventType
        });
        activity?.SetTag("correlation.id", ReadStringHeader(ea, "x-correlation-id"));

        try
        {
            if (!settings.Routes.TryGetValue(eventType, out var route))
                throw new PermanentFailureException($"No handler for event type '{eventType}'");

            IntegrationEvent @event;
            try
            {
                @event = (IntegrationEvent?)JsonSerializer.Deserialize(ea.Body.Span, route.EventType, JsonDefaults.Options)
                         ?? throw new JsonException("Empty message");
            }
            catch (JsonException ex)
            {
                throw new PermanentFailureException("Message body cannot be deserialized", ex);
            }

            logger.LogInformation("Received {EventType} {EventId} from {Queue} (delivery attempt {Attempt})",
                eventType, @event.EventId, settings.Queue, ReadRetryCount(ea) + 1);

            await using var scope = scopes.CreateAsyncScope();
            var outcome = await route.Invoke(scope.ServiceProvider, @event, _stopping);

            await _channel!.BasicAckAsync(ea.DeliveryTag, multiple: false, _stopping);
            metrics.Consumed(settings.Queue, eventType, outcome.ToString().ToLowerInvariant());
            logger.LogInformation("Acked {EventType} {EventId}: {Outcome}", eventType, @event.EventId, outcome);
        }
        catch (OperationCanceledException) when (_stopping.IsCancellationRequested)
        {
            // Застосунок зупиняється: без ack брокер поверне повідомлення в чергу.
            logger.LogInformation("Shutdown during processing of {MessageId}, message stays in queue", ea.BasicProperties.MessageId);
        }
        catch (PermanentFailureException ex)
        {
            activity?.SetStatus(ActivityStatusCode.Error, ex.Message);
            logger.LogError(ex, "Permanent failure for message {MessageId} ({EventType}), sending to DLQ",
                ea.BasicProperties.MessageId, eventType);
            await DeadLetterAsync(ea, eventType);
        }
        catch (Exception ex)
        {
            activity?.SetStatus(ActivityStatusCode.Error, ex.Message);
            await RetryOrDeadLetterAsync(ea, eventType, ex);
        }
    }

    private async Task RetryOrDeadLetterAsync(BasicDeliverEventArgs ea, string eventType, Exception ex)
    {
        var attempt = ReadRetryCount(ea);
        if (attempt >= settings.MaxRetries)
        {
            logger.LogError(ex, "Message {MessageId} ({EventType}) failed after {Attempts} retries, sending to DLQ",
                ea.BasicProperties.MessageId, eventType, attempt);
            await DeadLetterAsync(ea, eventType);
            return;
        }

        logger.LogWarning(ex, "Transient failure for message {MessageId} ({EventType}), retry {Attempt}/{Max}",
            ea.BasicProperties.MessageId, eventType, attempt + 1, settings.MaxRetries);

        try
        {
            // Пауза з наростанням (0.5 с, 1 с, 2 с...): даємо залежності (наприклад, базі) час відновитися.
            await Task.Delay(TimeSpan.FromMilliseconds(500 * Math.Pow(2, attempt)), _stopping);

            // Повертаємо повідомлення лише в НАШУ чергу (default exchange, routing key = ім'я черги): повторна
            // публікація в catalog-events розіслала б його ще й іншим сервісам.
            var headers = new Dictionary<string, object?>(ea.BasicProperties.Headers ?? new Dictionary<string, object?>())
            {
                [RetryHeader] = attempt + 1
            };
            var props = new BasicProperties(ea.BasicProperties) { Headers = headers };
            await _channel!.BasicPublishAsync(exchange: "", routingKey: settings.Queue, mandatory: true, props, ea.Body, _stopping);
            await _channel.BasicAckAsync(ea.DeliveryTag, multiple: false, _stopping);
            metrics.Consumed(settings.Queue, eventType, "retried");
        }
        catch (OperationCanceledException) when (_stopping.IsCancellationRequested)
        {
            // оригінал не підтверджено — після зупинки брокер віддасть його знову
        }
        catch (Exception retryEx)
        {
            // Не вдалося навіть повторно опублікувати: залишаємо оригінал неподтвердженим, брокер доставить його знову.
            logger.LogError(retryEx, "Could not schedule retry for message {MessageId}", ea.BasicProperties.MessageId);
        }
    }

    private async Task DeadLetterAsync(BasicDeliverEventArgs ea, string eventType)
    {
        try
        {
            await _channel!.BasicNackAsync(ea.DeliveryTag, multiple: false, requeue: false, _stopping);   // -> DLX -> DLQ
            metrics.Consumed(settings.Queue, eventType, "dead_lettered");
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Nack failed for message {MessageId}", ea.BasicProperties.MessageId);
        }
    }

    private static int ReadRetryCount(BasicDeliverEventArgs ea)
    {
        if (ea.BasicProperties.Headers is null || !ea.BasicProperties.Headers.TryGetValue(RetryHeader, out var value))
            return 0;
        return value switch
        {
            int i => i,
            long l => (int)l,
            byte[] b when int.TryParse(Encoding.UTF8.GetString(b), out var parsed) => parsed,
            _ => 0
        };
    }

    private static string? ReadStringHeader(BasicDeliverEventArgs ea, string name) =>
        ea.BasicProperties.Headers is not null && ea.BasicProperties.Headers.TryGetValue(name, out var v)
            ? v switch { byte[] b => Encoding.UTF8.GetString(b), string s => s, _ => v?.ToString() }
            : null;
}
