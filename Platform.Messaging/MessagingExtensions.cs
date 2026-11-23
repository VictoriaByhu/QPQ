using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Platform.Messaging.Consuming;
using Platform.Messaging.Publishing;
using RabbitMQ.Client;

namespace Platform.Messaging;

/// <summary>
/// Підключення брокера повідомлень до сервісу. Рядок підключення "messaging" передає Aspire (ресурс RabbitMQ в AppHost).
/// Без нього (тести, запуск сервісу окремо) сервіс працює як раніше: publisher лише логує, споживач не запускається.
/// </summary>
public static class MessagingExtensions
{
    public static bool IsBrokerConfigured(this IConfiguration configuration) =>
        !string.IsNullOrWhiteSpace(configuration.GetConnectionString(MessagingTopology.ConnectionName));

    /// <summary>Publisher подій (Catalog).</summary>
    public static TBuilder AddEventPublisher<TBuilder>(this TBuilder builder) where TBuilder : IHostApplicationBuilder
    {
        builder.Services.AddHttpContextAccessor();
        builder.Services.TryAddSingleton<ICorrelationIdAccessor, HttpCorrelationIdAccessor>();

        if (!builder.Configuration.IsBrokerConfigured())
        {
            builder.Services.TryAddSingleton<IEventPublisher, NoOpEventPublisher>();
            return builder;
        }

        AddBrokerClient(builder);
        builder.Services.TryAddSingleton<IEventPublisher, RabbitMqEventPublisher>();
        return builder;
    }

    /// <summary>
    /// Споживач черги (BackgroundService із ручним підтвердженням, retry і DLQ) + монітор глибини DLQ.
    /// </summary>
    /// <param name="queue">Ім'я черги сервісу, наприклад userskills.catalog-sync.</param>
    /// <param name="bindingKey">Шаблон routing key: * — одне слово, # — будь-яка кількість слів.</param>
    /// <param name="routes">Підписка обробників на типи подій.</param>
    public static TBuilder AddEventConsumer<TBuilder>(
        this TBuilder builder, string queue, string bindingKey, Action<EventRoutes> routes,
        ushort prefetch = 10, int maxRetries = 3)
        where TBuilder : IHostApplicationBuilder
    {
        if (!builder.Configuration.IsBrokerConfigured()) return builder;

        AddBrokerClient(builder);

        var eventRoutes = new EventRoutes(builder.Services);
        routes(eventRoutes);
        var settings = new ConsumerSettings(queue, bindingKey, eventRoutes.Routes, prefetch, maxRetries);

        builder.Services.AddSingleton(settings);
        builder.Services.AddHostedService<RabbitMqConsumerService>();
        builder.Services.AddHostedService<DlqDepthMonitor>();
        return builder;
    }

    // IConnection — один на застосунок (singleton); Aspire додає health check. Трасування Aspire вимкнено:
    // spans створюються вручну (TracePropagation), інакше кожна операція мала б дубль.
    private static void AddBrokerClient(IHostApplicationBuilder builder)
    {
        if (builder.Services.Any(d => d.ServiceType == typeof(IConnection))) return;

        builder.AddRabbitMQClient(MessagingTopology.ConnectionName, settings => settings.DisableTracing = true);
        builder.Services.TryAddSingleton<MessagingMetrics>();
    }
}
