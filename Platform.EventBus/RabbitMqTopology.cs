using RabbitMQ.Client;

namespace Platform.EventBus;

public static class RabbitMqTopology
{
    public const string CatalogExchange = "catalog-events";
    public const string CatalogDlx = "catalog-events.dlx";

    public const string ReviewsExchange = "reviews-events";
    public const string ReviewsDlx = "reviews-events.dlx";

    public const string OrdersCatalogSyncQueue = "orders.catalog-sync";
    public const string OrdersCatalogSyncDlq = "orders.catalog-sync.dlq";

    public const string ReviewsCatalogSyncQueue = "reviews.catalog-sync";
    public const string ReviewsCatalogSyncDlq = "reviews.catalog-sync.dlq";

    public static async Task DeclareTopologyAsync(IChannel channel, CancellationToken ct = default)
    {
        // Exchanges + DLX
        await channel.ExchangeDeclareAsync(CatalogExchange, ExchangeType.Topic, durable: true, cancellationToken: ct);
        await channel.ExchangeDeclareAsync(CatalogDlx, ExchangeType.Fanout, durable: true, cancellationToken: ct);

        await channel.ExchangeDeclareAsync(ReviewsExchange, ExchangeType.Topic, durable: true, cancellationToken: ct);
        await channel.ExchangeDeclareAsync(ReviewsDlx, ExchangeType.Fanout, durable: true, cancellationToken: ct);

        // Черга Orders для подій Каталогу + DLQ
        await channel.QueueDeclareAsync(
            OrdersCatalogSyncQueue,
            durable: true,
            exclusive: false,
            autoDelete: false,
            arguments: new Dictionary<string, object?> { ["x-dead-letter-exchange"] = CatalogDlx },
            cancellationToken: ct);
        await channel.QueueBindAsync(OrdersCatalogSyncQueue, CatalogExchange, routingKey: "product.*", cancellationToken: ct);

        await channel.QueueDeclareAsync(OrdersCatalogSyncDlq, durable: true, exclusive: false, autoDelete: false, cancellationToken: ct);
        await channel.QueueBindAsync(OrdersCatalogSyncDlq, CatalogDlx, routingKey: string.Empty, cancellationToken: ct);

        // Черга Reviews для подій Каталогу + DLQ
        await channel.QueueDeclareAsync(
            ReviewsCatalogSyncQueue,
            durable: true,
            exclusive: false,
            autoDelete: false,
            arguments: new Dictionary<string, object?> { ["x-dead-letter-exchange"] = CatalogDlx },
            cancellationToken: ct);
        await channel.QueueBindAsync(ReviewsCatalogSyncQueue, CatalogExchange, routingKey: "product.*", cancellationToken: ct);
        await channel.QueueBindAsync(ReviewsCatalogSyncQueue, CatalogExchange, routingKey: "skill.*", cancellationToken: ct);

        await channel.QueueDeclareAsync(ReviewsCatalogSyncDlq, durable: true, exclusive: false, autoDelete: false, cancellationToken: ct);
        await channel.QueueBindAsync(ReviewsCatalogSyncDlq, CatalogDlx, routingKey: string.Empty, cancellationToken: ct);
    }
}