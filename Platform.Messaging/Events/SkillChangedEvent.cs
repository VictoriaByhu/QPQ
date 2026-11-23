namespace Platform.Messaging.Events;

public enum SkillChangeType { Created, Updated, Deleted }

/// <summary>
/// Подія Catalog про зміну навички (політика дублювання з Лаб. 01: «SkillChanged»). Містить усе, що потрібно
/// копіям даних: ідентифікатор і актуальну назву. UserSkills оновлює таблицю Skills, Matching — skillName
/// у userSkillIndex і skillStats. PreviousName заповнюється лише при перейменуванні.
/// </summary>
public sealed record SkillChangedEvent(int SkillId, string Name, SkillChangeType ChangeType, string? PreviousName = null)
    : IntegrationEvent;
