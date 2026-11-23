using UserSkills.Dal;

namespace UserSkills.Api.Services;

/// <summary>
/// Перед стартом споживача гарантує, що в базі є ProcessedEvents і Skills.SourceUpdatedAt (ідемпотентний скрипт).
/// Потрібно для бази, розгорнутої скриптом db/p1 до Лаб. 08 (наприклад, віддалений сервер).
/// Реєструється раніше за споживача, тож хости стартують у цьому порядку.
/// </summary>
public sealed class MessagingSchemaInitializer(IConfiguration configuration, ILogger<MessagingSchemaInitializer> logger)
    : IHostedService
{
    public async Task StartAsync(CancellationToken ct)
    {
        var connectionString = configuration.GetConnectionString("UserSkillsDb")!;
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await MessagingSchema.EnsureAsync(connectionString, ct);
                logger.LogInformation("Messaging schema (ProcessedEvents, Skills.SourceUpdatedAt) is ready");
                return;
            }
            catch (Exception ex) when (attempt < 5 && !ct.IsCancellationRequested)
            {
                logger.LogWarning(ex, "Messaging schema check failed (attempt {Attempt}/5), retrying", attempt);
                await Task.Delay(TimeSpan.FromSeconds(2 * attempt), ct);
            }
        }
    }

    public Task StopAsync(CancellationToken ct) => Task.CompletedTask;
}
