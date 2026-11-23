using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using RabbitMQ.Client;

namespace Platform.Messaging.Consuming;

/// <summary>
/// Періодично читає глибину DLQ (passive declare не змінює чергу) і віддає її в gauge messaging.dlq.depth.
/// Повідомлення в DLQ потребують ручного розслідування, тому ненульове значення — привід зазирнути в логи.
/// </summary>
internal sealed class DlqDepthMonitor(
    IServiceProvider services, ConsumerSettings settings, MessagingMetrics metrics, ILogger<DlqDepthMonitor> logger)
    : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(15);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var dlq = MessagingTopology.DeadLetterQueue(settings.Queue);
        using var timer = new PeriodicTimer(Interval);
        try
        {
            do
            {
                try
                {
                    var connection = services.GetRequiredService<IConnection>();
                    // Окремий канал на кожен опит: passive declare неіснуючої черги закриває канал із помилкою 404.
                    await using var channel = await connection.CreateChannelAsync(cancellationToken: stoppingToken);
                    var info = await channel.QueueDeclarePassiveAsync(dlq, stoppingToken);
                    metrics.SetDlqDepth(settings.Queue, (int)info.MessageCount);
                    if (info.MessageCount > 0)
                        logger.LogWarning("Dead letter queue {Queue} holds {Count} messages", dlq, info.MessageCount);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogDebug(ex, "DLQ depth of {Queue} is not available yet", dlq);   // черга ще не створена або брокер недоступний
                }
            } while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException)
        {
            // зупинка застосунку
        }
    }
}
