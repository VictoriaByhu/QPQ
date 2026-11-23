using Matching.Application.Caching;
using Matching.Infrastructure.Persistence;
using Microsoft.Extensions.Logging;
using MongoDB.Bson;
using MongoDB.Driver;
using Platform.Caching;
using Platform.Messaging.Consuming;
using Platform.Messaging.Events;

namespace Matching.Infrastructure.Messaging;

/// <summary>
/// Оновлює назву навички в копіях Matching (політика дублювання з Лаб. 01): userSkillIndex.skillName і
/// skillStats.skillName. Знімки в matches.offer.skillName НЕ оновлюються: пара тимчасова (TTL) і фіксує назву на момент підбору.
///
/// Транзакцій MongoDB (replica set) тут немає, тому надійність забезпечують ідемпотентні кроки:
///  1) EventId уже в processedEvents → дублікат, пропускаємо;
///  2) позначка skillNameSync.updatedAt новіша за подію → подія застаріла (out-of-order), пропускаємо;
///  3) UpdateMany зі $set назви — повторне виконання дає той самий результат;
///  4) після успіху — позначка skillNameSync і запис у processedEvents.
/// Якщо процес падає між кроками 3 і 4, повторна доставка просто виконає крок 3 ще раз.
/// </summary>
public sealed class SkillChangedHandler(
    MongoDbContext context, ITwoLevelCache cache, ILogger<SkillChangedHandler> logger)
    : IIntegrationEventHandler<SkillChangedEvent>
{
    public const string ProcessedEventsCollection = "processedEvents";
    public const string SkillNameSyncCollection = "skillNameSync";
    private const int DuplicateKey = 11000;
    private const int MaxNameLength = 100;

    private static readonly FilterDefinitionBuilder<BsonDocument> F = Builders<BsonDocument>.Filter;
    private static readonly UpdateDefinitionBuilder<BsonDocument> U = Builders<BsonDocument>.Update;

    private IMongoCollection<BsonDocument> Processed => context.Raw(ProcessedEventsCollection);
    private IMongoCollection<BsonDocument> Sync => context.Raw(SkillNameSyncCollection);

    public async Task<HandleOutcome> HandleAsync(SkillChangedEvent e, CancellationToken ct)
    {
        if (e.SkillId <= 0 || string.IsNullOrWhiteSpace(e.Name) || e.Name.Length > MaxNameLength)
            throw new PermanentFailureException(
                $"SkillChanged {e.EventId} is invalid: skillId={e.SkillId}, name length={e.Name?.Length ?? 0}");

        // 1) дублікат?
        var eventId = e.EventId.ToString();
        if (await Processed.Find(F.Eq("_id", eventId)).AnyAsync(ct))
        {
            logger.LogInformation("Duplicate event {EventId} skipped (skill {SkillId})", e.EventId, e.SkillId);
            return HandleOutcome.Duplicate;
        }

        // 2) застаріла подія? (час останньої застосованої зміни цієї навички)
        var occurredAt = DateTime.SpecifyKind(e.OccurredAt, DateTimeKind.Utc);
        var last = await Sync.Find(F.Eq("_id", e.SkillId)).FirstOrDefaultAsync(ct);
        if (last is not null && last["updatedAt"].ToUniversalTime() >= occurredAt)
        {
            await MarkProcessedAsync(eventId, ct);
            logger.LogInformation(
                "Stale event {EventId} for skill {SkillId} ignored: a newer change is already applied", e.EventId, e.SkillId);
            return HandleOutcome.Stale;
        }

        // 3) оновлення копій. Видалення навички назву не змінює: документи лишаються до рішення UserSkills.
        if (e.ChangeType != SkillChangeType.Deleted)
        {
            var name = e.Name.Trim();
            var index = await context.Raw(CollectionNames.UserSkillIndex).UpdateManyAsync(
                F.Eq("skillId", e.SkillId), U.Set("skillName", name), cancellationToken: ct);
            var stats = await context.Raw(CollectionNames.SkillStats).UpdateOneAsync(
                F.Eq("_id", e.SkillId), U.Set("skillName", name), cancellationToken: ct);

            logger.LogInformation(
                "Skill name replicated: {SkillId} -> '{SkillName}' (was '{PreviousName}'); userSkillIndex updated {IndexCount}, skillStats updated {StatsCount}",
                e.SkillId, name, e.PreviousName, index.ModifiedCount, stats.ModifiedCount);
        }
        else
        {
            logger.LogInformation("Skill {SkillId} was deleted in Catalog; names in Matching copies are left unchanged", e.SkillId);
        }

        // 4) позначки: «остання зміна» і «подію оброблено»
        await Sync.UpdateOneAsync(F.Eq("_id", e.SkillId),
            U.Set("updatedAt", occurredAt).Set("name", e.Name.Trim()).Set("eventId", eventId),
            new UpdateOptions { IsUpsert = true }, ct);
        await MarkProcessedAsync(eventId, ct);

        await InvalidateCachesAsync(e.SkillId, ct);
        return HandleOutcome.Applied;
    }

    private async Task MarkProcessedAsync(string eventId, CancellationToken ct)
    {
        try
        {
            await Processed.InsertOneAsync(
                new BsonDocument { { "_id", eventId }, { "processedAt", DateTime.UtcNow } }, cancellationToken: ct);
        }
        catch (MongoWriteException ex) when (ex.WriteError.Code == DuplicateKey)
        {
            // паралельний споживач уже записав цю подію — нічого страшного
        }
    }

    // Назва потрапляє у відповіді запитів за записами індексу й статистикою навичок: піднімаємо версії їхніх груп.
    private async Task InvalidateCachesAsync(int skillId, CancellationToken ct)
    {
        try
        {
            await cache.BumpVersionAsync(CacheGroups.IndexEntries, "skill-changed", ct);
            await cache.BumpVersionAsync(CacheGroups.SkillStats, "skill-changed", ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Cache invalidation after SkillChanged failed for skill {SkillId}", skillId);
        }
    }
}
