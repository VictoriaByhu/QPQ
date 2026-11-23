using System.Diagnostics.Metrics;
using Platform.Metrics;
using UserSkills.Domain.Exceptions;

namespace UserSkills.Bll.Metrics;

/// <summary>
/// Бізнес-метрики UserSkills (Meter "UserSkills.Api", Singleton): створені записи за типом (Offer/Want), зміни статусу за
/// новим статусом, видалення й відхилені бізнес-правилами операції (result = conflict / validation / forbidden / not_found).
/// Теги — це значення з невеликих фіксованих множин; Id користувача чи запису в теги не потрапляє (кардинальність!).
/// </summary>
public sealed class UserSkillsMetrics : ServiceMetrics
{
    private readonly Counter<long> _created, _statusChanged, _deleted, _rejected;

    public UserSkillsMetrics(IMeterFactory meterFactory) : base(meterFactory, "UserSkills.Api", "userskills")
    {
        _created = Meter.CreateCounter<long>("userskills.created", unit: "{userskill}", description: "User skills created, by type");
        _statusChanged = Meter.CreateCounter<long>("userskills.status_changed", unit: "{userskill}", description: "Status changes, by new status");
        _deleted = Meter.CreateCounter<long>("userskills.deleted", unit: "{userskill}", description: "User skills deleted");
        _rejected = Meter.CreateCounter<long>("userskills.rejected", unit: "{request}", description: "Operations rejected by business rules");
    }

    public void Created(string type) => _created.Add(1, new KeyValuePair<string, object?>("userskill.type", type));
    public void StatusChanged(string status) => _statusChanged.Add(1, new KeyValuePair<string, object?>("userskill.status", status));
    public void Deleted() => _deleted.Add(1);

    public void Rejected(string operation, Exception ex)
    {
        var result = ex switch
        {
            BusinessConflictException => "conflict",
            ValidationException => "validation",
            ForbiddenException => "forbidden",
            NotFoundException => "not_found",
            _ => null
        };
        if (result is null) return;
        _rejected.Add(1,
            new KeyValuePair<string, object?>(OperationTag, operation),
            new KeyValuePair<string, object?>(ResultTag, result));
    }
}
