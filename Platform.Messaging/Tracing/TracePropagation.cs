using System.Diagnostics;
using System.Text;
using OpenTelemetry;
using OpenTelemetry.Context.Propagation;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace Platform.Messaging.Tracing;

/// <summary>
/// Передача контексту трасування через брокер у форматі W3C (заголовки traceparent/tracestate).
/// Без цього обробка події виглядала б у Dashboard окремим trace, не пов'язаним з HTTP-запитом, що її спричинив.
/// Механізм реалізовано вручну (а не пакетом RabbitMQ.Client.OpenTelemetry), щоб було видно перехід контексту через брокер.
/// </summary>
public static class TracePropagation
{
    /// <summary>Назва джерела spans; додається в ServiceDefaults через AddSource("Platform.Messaging").</summary>
    public const string SourceName = "Platform.Messaging";

    public static readonly ActivitySource Source = new(SourceName);
    private static readonly TextMapPropagator Propagator = Propagators.DefaultTextMapPropagator;

    /// <summary>Записує контекст поточного Activity (spans публікації) в заголовки повідомлення.</summary>
    public static void Inject(BasicProperties props)
    {
        if (Activity.Current is not { } activity) return;

        props.Headers ??= new Dictionary<string, object?>();
        Propagator.Inject(new PropagationContext(activity.Context, Baggage.Current), props.Headers,
            static (headers, key, value) => headers[key] = value);
    }

    /// <summary>Span публікації: дочірній до HTTP-запиту, що спричинив подію.</summary>
    public static Activity? StartPublisherActivity(string exchange, string routingKey, string messageId, string eventType)
    {
        var activity = Source.StartActivity($"{exchange} publish", ActivityKind.Producer);
        if (activity is null) return null;

        activity.SetTag("messaging.system", "rabbitmq");
        activity.SetTag("messaging.operation.type", "publish");
        activity.SetTag("messaging.destination.name", exchange);
        activity.SetTag("messaging.rabbitmq.destination.routing_key", routingKey);
        activity.SetTag("messaging.message.id", messageId);
        activity.SetTag("messaging.event.type", eventType);
        return activity;
    }

    /// <summary>
    /// Відновлює контекст із заголовків і створює Consumer-span як нащадка span-а публікації.
    /// Значення заголовків надходять як byte[], тому перед передачею пропагатору їх декодують у рядки.
    /// </summary>
    public static Activity? StartConsumerActivity(BasicDeliverEventArgs ea, string queue)
    {
        var parent = Propagator.Extract(default, ea.BasicProperties.Headers,
            static (headers, key) => headers is not null && headers.TryGetValue(key, out var v) && v is byte[] bytes
                ? [Encoding.UTF8.GetString(bytes)]
                : []);

        if (parent.Baggage != default) Baggage.Current = parent.Baggage;

        var activity = Source.StartActivity($"{queue} process", ActivityKind.Consumer, parent.ActivityContext);
        if (activity is null) return null;

        activity.SetTag("messaging.system", "rabbitmq");
        activity.SetTag("messaging.operation.type", "process");
        activity.SetTag("messaging.destination.name", queue);
        activity.SetTag("messaging.message.id", ea.BasicProperties.MessageId);
        activity.SetTag("messaging.event.type", ea.BasicProperties.Type);
        return activity;
    }
}
