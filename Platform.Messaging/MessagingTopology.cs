using RabbitMQ.Client;

namespace Platform.Messaging;

/// <summary>
/// Топологія RabbitMQ: exchanges, черги, bindings і dead letter exchange. Оголошується в коді під час старту
/// (повторне оголошення з тими самими параметрами безпечне). Параметри вже створеної черги вручну не змінюють.
/// </summary>
public static class MessagingTopology
{
    public const string ConnectionName = "messaging";

    public const string CatalogExchange = "catalog-events";          // topic: routing key = <сутність>.<дія>
    public const string CatalogDeadLetterExchange = "catalog-events.dlx";

    public static class RoutingKeys
    {
        public const string SkillCreated = "skill.created";
        public const string SkillUpdated = "skill.updated";
        public const string SkillDeleted = "skill.deleted";
        public const string AllSkillEvents = "skill.*";                // * — рівно одне слово
    }

    public static class Queues
    {
        public const string UserSkillsCatalogSync = "userskills.catalog-sync";
        public const string MatchingCatalogSync = "matching.catalog-sync";
    }

    public static string DeadLetterQueue(string queue) => queue + ".dlq";

    /// <summary>Exchange подій Каталогу — потрібен і publisher-у, і споживачам.</summary>
    public static Task DeclareCatalogExchangeAsync(IChannel channel, CancellationToken ct) =>
        channel.ExchangeDeclareAsync(CatalogExchange, ExchangeType.Topic, durable: true, autoDelete: false,
            cancellationToken: ct);

    /// <summary>
    /// Черга споживача + її DLQ. DLX — direct exchange: routing key = ім'я основної черги, тож відхилене
    /// повідомлення потрапляє лише у DLQ своєї черги (а не в DLQ усіх сервісів, як у fanout).
    /// </summary>
    public static async Task DeclareConsumerQueueAsync(
        IChannel channel, string queue, string bindingKey, CancellationToken ct)
    {
        await DeclareCatalogExchangeAsync(channel, ct);
        await channel.ExchangeDeclareAsync(CatalogDeadLetterExchange, ExchangeType.Direct, durable: true,
            autoDelete: false, cancellationToken: ct);

        var dlq = DeadLetterQueue(queue);
        await channel.QueueDeclareAsync(dlq, durable: true, exclusive: false, autoDelete: false,
            cancellationToken: ct);
        await channel.QueueBindAsync(dlq, CatalogDeadLetterExchange, routingKey: queue, cancellationToken: ct);

        await channel.QueueDeclareAsync(queue, durable: true, exclusive: false, autoDelete: false,
            arguments: new Dictionary<string, object?>
            {
                ["x-dead-letter-exchange"] = CatalogDeadLetterExchange,
                ["x-dead-letter-routing-key"] = queue
            },
            cancellationToken: ct);
        await channel.QueueBindAsync(queue, CatalogExchange, bindingKey, cancellationToken: ct);
    }
}
