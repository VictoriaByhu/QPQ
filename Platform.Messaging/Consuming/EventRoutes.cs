using Microsoft.Extensions.DependencyInjection;
using Platform.Messaging.Events;

namespace Platform.Messaging.Consuming;

internal sealed record EventRoute(
    Type EventType,
    Func<IServiceProvider, IntegrationEvent, CancellationToken, Task<HandleOutcome>> Invoke);

internal sealed record ConsumerSettings(
    string Queue,
    string BindingKey,
    IReadOnlyDictionary<string, EventRoute> Routes,
    ushort Prefetch,
    int MaxRetries);

/// <summary>Таблиця маршрутизації: ім'я типу події (BasicProperties.Type) → обробник.</summary>
public sealed class EventRoutes(IServiceCollection services)
{
    internal Dictionary<string, EventRoute> Routes { get; } = new(StringComparer.Ordinal);

    /// <summary>Підписує обробник на тип події й реєструє його в DI (scoped).</summary>
    public EventRoutes Handle<TEvent, THandler>()
        where TEvent : IntegrationEvent
        where THandler : class, IIntegrationEventHandler<TEvent>
    {
        services.AddScoped<THandler>();
        Routes[typeof(TEvent).Name] = new EventRoute(typeof(TEvent),
            (sp, e, ct) => sp.GetRequiredService<THandler>().HandleAsync((TEvent)e, ct));
        return this;
    }
}
