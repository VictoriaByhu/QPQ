using System.Diagnostics;
using System.Text;
using OpenTelemetry;
using OpenTelemetry.Context.Propagation;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace Platform.EventBus;

public static class TracePropagation
{
    public const string ActivitySourceName = "Platform.Messaging";
    public static readonly ActivitySource Source = new(ActivitySourceName);
    private static readonly TextMapPropagator Propagator = Propagators.DefaultTextMapPropagator;

    public static void Inject(BasicProperties props)
    {
        if (Activity.Current is not { } activity) return;

        props.Headers ??= new Dictionary<string, object?>();
        Propagator.Inject(
            new PropagationContext(activity.Context, Baggage.Current),
            props.Headers,
            static (headers, key, value) => headers[key] = value);
    }

    public static Activity? StartConsumerActivity(BasicDeliverEventArgs ea, string queue)
    {
        var parentContext = Propagator.Extract(
            default,
            ea.BasicProperties.Headers,
            static (headers, key) =>
            {
                if (headers is not null && headers.TryGetValue(key, out var raw))
                {
                    if (raw is byte[] bytes) return [Encoding.UTF8.GetString(bytes)];
                    if (raw is string str) return [str];
                }
                return [];
            });

        Baggage.Current = parentContext.Baggage;

        var activity = Source.StartActivity($"{queue} process", ActivityKind.Consumer, parentContext.ActivityContext);
        activity?.SetTag("messaging.system", "rabbitmq");
        activity?.SetTag("messaging.destination.name", queue);
        activity?.SetTag("messaging.message.id", ea.BasicProperties.MessageId);
        activity?.SetTag("messaging.rabbitmq.destination.routing_key", ea.RoutingKey);
        return activity;
    }
}