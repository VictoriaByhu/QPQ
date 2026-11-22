using MongoDB.Driver;
using QPQ.Reviews.Domain.Entities;
using QPQ.Reviews.Infrastructure.Persistence;

namespace QPQ.Reviews.WebApi.IntegrationEvents;

public class SkillChangedHandler(
    MongoDbContext dbContext,
    ILogger<SkillChangedHandler> logger)
{
    public async Task HandleAsync(SkillChangedEvent @event, CancellationToken ct)
    {
        try
        {
            await dbContext.ProcessedEvents.InsertOneAsync(
                new ProcessedEvent { EventId = @event.EventId, ProcessedAt = DateTime.UtcNow },
                cancellationToken: ct);
        }
        catch (MongoWriteException ex) when (ex.WriteError.Category == ServerErrorCategory.DuplicateKey)
        {
            logger.LogInformation(
                "Duplicate SkillChangedEvent {EventId} (SkillId: {SkillId}, CorrelationId: {CorrelationId}) skipped.",
                @event.EventId, @event.SkillId, @event.CorrelationId);
            return;
        }

        var filter = Builders<Review>.Filter.Eq(r => r.ProductId, @event.SkillId);
        var update = Builders<Review>.Update
            .Set(r => r.SkillName, @event.NewName)
            .Set(r => r.UpdatedAt, DateTime.UtcNow);

        var result = await dbContext.Reviews.UpdateManyAsync(filter, update, cancellationToken: ct);

        logger.LogInformation(
            "Processed SkillChangedEvent {EventId}: updated SkillName to '{NewName}' in {ModifiedCount} reviews for SkillId {SkillId} (CorrelationId: {CorrelationId}).",
            @event.EventId, @event.NewName, result.ModifiedCount, @event.SkillId, @event.CorrelationId);
    }
}