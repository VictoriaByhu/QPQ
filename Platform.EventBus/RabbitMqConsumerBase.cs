using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace Platform.EventBus;

public abstract class RabbitMqConsumerBase(
    IConnection connection,
    ILogger logger,
    string queueName,
    int maxRetries = 3) : BackgroundService
{
    private IChannel? _channel;

    protected abstract Task HandleMessageAsync(
        string? eventType,
        ReadOnlyMemory<byte> body,
        string? messageId,
        string? correlationId,
        CancellationToken ct);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _channel = await connection.CreateChannelAsync(cancellationToken: stoppingToken);
        await RabbitMqTopology.DeclareTopologyAsync(_channel, stoppingToken);
        await _channel.BasicQosAsync(prefetchSize: 0, prefetchCount: 10, global: false, cancellationToken: stoppingToken);

        var consumer = new AsyncEventingBasicConsumer(_channel);
        consumer.ReceivedAsync += (_, ea) => OnMessageAsync(ea, stoppingToken);

        await _channel.BasicConsumeAsync(
            queue: queueName,
            autoAck: false,
            consumer: consumer,
            cancellationToken: stoppingToken);

        logger.LogInformation("Started consuming queue {QueueName}", queueName);

        await Task.Delay(Timeout.Infinite, stoppingToken);
    }

    private async Task OnMessageAsync(BasicDeliverEventArgs ea, CancellationToken ct)
    {
        using var activity = TracePropagation.StartConsumerActivity(ea, queueName);

        var messageId = ea.BasicProperties.MessageId;
        var eventType = ea.BasicProperties.Type;
        var correlationId = ExtractHeaderString(ea.BasicProperties.Headers, "x-correlation-id");

        try
        {
            await HandleMessageAsync(eventType, ea.Body, messageId, correlationId, ct);
            await _channel!.BasicAckAsync(ea.DeliveryTag, multiple: false, cancellationToken: ct);

            logger.LogInformation(
                "Acked message {MessageId} ({EventType}, CorrelationId: {CorrelationId}) from {QueueName}",
                messageId, eventType, correlationId, queueName);
        }
        catch (JsonException ex)
        {
            logger.LogError(ex,
                "Malformed JSON in message {MessageId} ({EventType}, CorrelationId: {CorrelationId}) from {QueueName}. Nacking to DLQ.",
                messageId, eventType, correlationId, queueName);

            await _channel!.BasicNackAsync(ea.DeliveryTag, multiple: false, requeue: false, cancellationToken: ct);
        }
        catch (Exception ex)
        {
            await RetryOrDeadLetterAsync(ea, ex, eventType, correlationId, ct);
        }
    }

    private async Task RetryOrDeadLetterAsync(
        BasicDeliverEventArgs ea,
        Exception ex,
        string? eventType,
        string? correlationId,
        CancellationToken ct)
    {
        var headers = ea.BasicProperties.Headers is not null
            ? new Dictionary<string, object?>(ea.BasicProperties.Headers)
            : new Dictionary<string, object?>();

        var attempt = headers.TryGetValue("x-retry-count", out var raw) ? Convert.ToInt32(raw) : 0;

        if (attempt >= maxRetries)
        {
            logger.LogError(ex,
                "Message {MessageId} ({EventType}, CorrelationId: {CorrelationId}) failed after {Attempts} attempts. Sending to DLQ.",
                ea.BasicProperties.MessageId, eventType, correlationId, attempt);

            await _channel!.BasicNackAsync(ea.DeliveryTag, multiple: false, requeue: false, cancellationToken: ct);
            return;
        }

        headers["x-retry-count"] = attempt + 1;
        var props = new BasicProperties(ea.BasicProperties) { Headers = headers };

        await _channel!.BasicPublishAsync(
            exchange: ea.Exchange,
            routingKey: ea.RoutingKey,
            mandatory: false,
            basicProperties: props,
            body: ea.Body,
            cancellationToken: ct);

        await _channel.BasicAckAsync(ea.DeliveryTag, multiple: false, cancellationToken: ct);

        logger.LogWarning(ex,
            "Retrying message {MessageId} ({EventType}, CorrelationId: {CorrelationId}), attempt {Attempt}/{MaxRetries}.",
            ea.BasicProperties.MessageId, eventType, correlationId, attempt + 1, maxRetries);
    }

    private static string? ExtractHeaderString(IDictionary<string, object?>? headers, string key)
    {
        if (headers is null || !headers.TryGetValue(key, out var raw)) return null;
        return raw switch
        {
            byte[] bytes => Encoding.UTF8.GetString(bytes),
            string str => str,
            _ => raw?.ToString()
        };
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        if (_channel is not null)
        {
            await _channel.CloseAsync(cancellationToken);
            await _channel.DisposeAsync();
        }
        await base.StopAsync(cancellationToken);
    }
}