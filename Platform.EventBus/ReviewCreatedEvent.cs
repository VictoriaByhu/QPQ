namespace Platform.EventBus;

public record ReviewCreatedEvent(
    string ReviewId,
    string ProductId,
    string AuthorName,
    int Rating) : IntegrationEvent;