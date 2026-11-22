using Platform.EventBus;

namespace QPQ.Reviews.WebApi.IntegrationEvents;

public record SkillChangedEvent(
    string SkillId,
    string OldName,
    string NewName) : IntegrationEvent;