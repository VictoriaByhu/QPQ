using System.Diagnostics.Metrics;
using Catalog.Domain.Exceptions;
using Platform.Metrics;

namespace Catalog.Bll.Metrics;

/// <summary>
/// Бізнес-метрики Каталогу (Meter "Catalog.Api", Singleton). Лічильники зростають одразу після успішної операції;
/// відхилені операції рахуються окремо з тегом result (conflict / validation / not_found) — це бізнес-сигнал
/// (наприклад, сплеск conflict означає дублі slug), а не технічна помилка.
/// Спільні інструменти — catalog.operation.duration (гістограма) і catalog.operations.in_flight (gauge) — з ServiceMetrics.
/// </summary>
public sealed class CatalogMetrics : ServiceMetrics
{
    private readonly Counter<long> _created, _updated, _deleted, _rejected;

    public CatalogMetrics(IMeterFactory meterFactory) : base(meterFactory, "Catalog.Api", "catalog")
    {
        _created = Meter.CreateCounter<long>("catalog.skills.created", unit: "{skill}", description: "Skills created");
        _updated = Meter.CreateCounter<long>("catalog.skills.updated", unit: "{skill}", description: "Skills updated");
        _deleted = Meter.CreateCounter<long>("catalog.skills.deleted", unit: "{skill}", description: "Skills soft-deleted");
        _rejected = Meter.CreateCounter<long>("catalog.skills.rejected", unit: "{request}",
            description: "Skill write operations rejected by business rules");
    }

    public void SkillCreated() => _created.Add(1);
    public void SkillUpdated() => _updated.Add(1);
    public void SkillDeleted() => _deleted.Add(1);

    /// <summary>Фіксує бізнес-відмову; помилки інфраструктури (не доменні винятки) тут не рахуються.</summary>
    public void Rejected(string operation, Exception ex)
    {
        var result = ex switch
        {
            ConflictException => "conflict",
            ValidationException => "validation",
            EntityNotFoundException => "not_found",
            _ => null
        };
        if (result is null) return;
        _rejected.Add(1,
            new KeyValuePair<string, object?>(OperationTag, operation),
            new KeyValuePair<string, object?>(ResultTag, result));
    }
}
