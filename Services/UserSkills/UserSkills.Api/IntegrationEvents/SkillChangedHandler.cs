using Microsoft.Extensions.Logging;
using Platform.Caching;
using Platform.EventBus.Consuming;
using Platform.EventBus.Events;
using UserSkills.Dal.Interfaces;

namespace UserSkills.Api.IntegrationEvents;

/// <summary>
/// Оновлює локальну копію довідника Skills за подією Catalog (політика дублювання з Лаб. 01).
/// Ідемпотентність: EventId записується в ProcessedEvents у ТІЙ САМІЙ транзакції, що й зміна копії, тож
/// повторна доставка (at-least-once) не змінює дані вдруге. Подія, що прийшла після новішої зміни, пропускається
/// (SourceUpdatedAt). Посилання UserSkills.SkillId не чіпаються: змінюється лише назва.
/// </summary>
public sealed class SkillChangedHandler(
    IUnitOfWork uow, ITwoLevelCache cache, ILogger<SkillChangedHandler> logger)
    : IIntegrationEventHandler<SkillChangedEvent>
{
    private const int MaxNameLength = 100;                          // NVARCHAR(100) у dbo.Skills

    public async Task<HandleOutcome> HandleAsync(SkillChangedEvent e, CancellationToken ct)
    {
        // Некоректна подія від повтору не стане коректною — одразу в DLQ.
        if (e.SkillId <= 0 || string.IsNullOrWhiteSpace(e.Name) || e.Name.Length > MaxNameLength)
            throw new PermanentFailureException(
                $"SkillChanged {e.EventId} is invalid: skillId={e.SkillId}, name length={e.Name?.Length ?? 0}");

        bool applied;
        await uow.BeginTransactionAsync(ct: ct);
        try
        {
            if (!await uow.ProcessedEvents.TryAddAsync(e.EventId, ct))
            {
                await uow.RollbackAsync(ct);
                logger.LogInformation("Duplicate event {EventId} skipped (skill {SkillId})", e.EventId, e.SkillId);
                return HandleOutcome.Duplicate;
            }

            applied = await uow.Skills.ApplyCatalogChangeAsync(
                e.SkillId, e.Name.Trim(), e.ChangeType == SkillChangeType.Deleted, e.OccurredAt, ct);
            await uow.CommitAsync(ct);
        }
        catch
        {
            await uow.RollbackAsync(ct);
            throw;
        }

        if (!applied)
        {
            logger.LogInformation(
                "Stale event {EventId} for skill {SkillId} ignored: a newer change is already applied", e.EventId, e.SkillId);
            return HandleOutcome.Stale;
        }

        logger.LogInformation("Skill copy updated: {SkillId} -> '{SkillName}' ({ChangeType}, was '{PreviousName}')",
            e.SkillId, e.Name, e.ChangeType, e.PreviousName);
        await InvalidateCachesAsync(e.SkillId, ct);
        return HandleOutcome.Applied;
    }

    // Назва навички потрапляє у довідники й у вибірку за навичкою (JOIN із Skills). Збій кешу не повинен
    // повертати подію в чергу: зміну вже збережено, а TTL усе одно прибере застарілий запис.
    private async Task InvalidateCachesAsync(int skillId, CancellationToken ct)
    {
        try
        {
            await cache.RemoveAsync("userskills:ref:skills", "skill-changed", ct);
            await cache.RemoveAsync($"userskills:ref:skill:{skillId}", "skill-changed", ct);
            await cache.BumpVersionAsync("by-skill", "skill-changed", ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Cache invalidation after SkillChanged failed for skill {SkillId}", skillId);
        }
    }
}
