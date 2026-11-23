using System.Diagnostics;
using System.Text;
using System.Text.Json;
using OpenTelemetry;
using OpenTelemetry.Context.Propagation;
using OpenTelemetry.Trace;
using Platform.Messaging;
using Platform.Messaging.Events;
using Platform.Messaging.Tracing;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace Platform.Tests;

/// <summary>Тести Platform.Messaging (Лаб. 08): контракт події, топологія, передача trace context через брокер.</summary>
public class MessagingTests
{
    [Fact]
    public void Event_GetsUniqueIdAndUtcTimestamp()
    {
        var a = new SkillChangedEvent(1, "C#", SkillChangeType.Created);
        var b = new SkillChangedEvent(1, "C#", SkillChangeType.Created);

        Assert.NotEqual(a.EventId, b.EventId);
        Assert.Equal(DateTimeKind.Utc, a.OccurredAt.Kind);
        Assert.Equal(1, a.SchemaVersion);
    }

    [Fact]
    public void Event_RoundTripsThroughJson_WithCamelCaseAndStringEnum()
    {
        var original = new SkillChangedEvent(7, "Нова назва", SkillChangeType.Updated, "Стара назва")
        {
            CorrelationId = "corr-1"
        };

        var json = JsonSerializer.Serialize(original, JsonDefaults.Options);
        var copy = JsonSerializer.Deserialize<SkillChangedEvent>(json, JsonDefaults.Options);

        Assert.Contains("\"skillId\":7", json);
        Assert.Contains("\"changeType\":\"updated\"", json);
        Assert.Equal(original, copy);
    }

    [Fact]
    public void DeadLetterQueue_NameIsDerivedFromQueue() =>
        Assert.Equal("userskills.catalog-sync.dlq",
            MessagingTopology.DeadLetterQueue(MessagingTopology.Queues.UserSkillsCatalogSync));

    [Fact]
    public void WildcardBinding_CoversAllSkillRoutingKeys()
    {
        Assert.StartsWith("skill.", MessagingTopology.RoutingKeys.SkillCreated);
        Assert.StartsWith("skill.", MessagingTopology.RoutingKeys.SkillUpdated);
        Assert.StartsWith("skill.", MessagingTopology.RoutingKeys.SkillDeleted);
        Assert.Equal("skill.*", MessagingTopology.RoutingKeys.AllSkillEvents);
    }

    [Fact]
    public async Task NoOpPublisher_DoesNothing()
    {
        var ex = await Record.ExceptionAsync(() => new Platform.Messaging.Publishing.NoOpEventPublisher(Microsoft.Extensions.Logging.Abstractions.NullLogger<Platform.Messaging.Publishing.NoOpEventPublisher>.Instance)
            .PublishAsync(new SkillChangedEvent(1, "x", SkillChangeType.Deleted), "catalog-events", "skill.deleted"));
        Assert.Null(ex);
    }

    [Fact]
    public void TraceContext_SurvivesBrokerHeaders_AsByteArrays()
    {
        using var provider = Sdk.CreateTracerProviderBuilder().AddSource(TracePropagation.SourceName).Build();
        Sdk.SetDefaultTextMapPropagator(new CompositeTextMapPropagator(
            [new TraceContextPropagator(), new BaggagePropagator()]));

        using var producer = TracePropagation.StartPublisherActivity("catalog-events", "skill.updated", "id-1", "SkillChanged");
        Assert.NotNull(producer);

        var props = new BasicProperties();
        TracePropagation.Inject(props);
        Assert.True(props.Headers!.ContainsKey("traceparent"));

        // Брокер повертає значення заголовків як byte[].
        var received = new BasicProperties
        {
            Headers = props.Headers.ToDictionary(h => h.Key, h => (object?)Encoding.UTF8.GetBytes((string)h.Value!))
        };
        var ea = new BasicDeliverEventArgs("tag", 1, false, "catalog-events", "skill.updated", received,
            ReadOnlyMemory<byte>.Empty);

        using var consumer = TracePropagation.StartConsumerActivity(ea, "userskills.catalog-sync");

        Assert.NotNull(consumer);
        Assert.Equal(producer!.TraceId, consumer!.TraceId);
        Assert.Equal(producer.SpanId, consumer.ParentSpanId);
        Assert.Equal(ActivityKind.Consumer, consumer.Kind);
    }
}
