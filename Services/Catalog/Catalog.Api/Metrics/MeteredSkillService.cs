using Catalog.Bll.Dtos;
using Catalog.Bll.Services;

namespace Catalog.Api.Metrics;

/// <summary>
/// Декоратор метрик навичок: вимірює тривалість кожної операції (разом із кешем) і веде бізнес-лічильники.
/// Стоїть зовні кешуючого декоратора, тож гістограма показує те, що бачить клієнт, у тому числі попадання в кеш.
/// Контролери й gRPC залежать від ISkillService і не знають ні про кеш, ні про метрики.
/// </summary>
public sealed class MeteredSkillService(ISkillService inner, CatalogMetrics metrics) : ISkillService
{
    public Task<PagedResult<SkillListItemDto>> GetListAsync(SkillQuery query, CancellationToken ct = default) =>
        Run("list", () => inner.GetListAsync(query, ct));

    public Task<SkillDto> GetByIdAsync(int id, CancellationToken ct = default) =>
        Run("get", () => inner.GetByIdAsync(id, ct));

    public async Task<SkillDto> CreateAsync(CreateSkillDto input, CancellationToken ct = default)
    {
        var result = await Run("create", () => inner.CreateAsync(input, ct));
        metrics.SkillCreated();
        return result;
    }

    public async Task<SkillDto> UpdateAsync(int id, UpdateSkillDto input, CancellationToken ct = default)
    {
        var result = await Run("update", () => inner.UpdateAsync(id, input, ct));
        metrics.SkillUpdated();
        return result;
    }

    public async Task DeleteAsync(int id, CancellationToken ct = default)
    {
        await Run("delete", () => inner.DeleteAsync(id, ct));
        metrics.SkillDeleted();
    }

    public Task AddTagAsync(int skillId, int tagId, CancellationToken ct = default) =>
        Run("add_tag", () => inner.AddTagAsync(skillId, tagId, ct));

    public Task RemoveTagAsync(int skillId, int tagId, CancellationToken ct = default) =>
        Run("remove_tag", () => inner.RemoveTagAsync(skillId, tagId, ct));

    public Task<SkillLevelDto> UpdateLevelAsync(int skillId, byte level, UpdateSkillLevelDto input, CancellationToken ct = default) =>
        Run("update_level", () => inner.UpdateLevelAsync(skillId, level, input, ct));

    public Task<IReadOnlyList<SkillBriefDto>> GetRecentlyTaggedAsync(string tagName, DateTime since, CancellationToken ct = default) =>
        Run("recently_tagged", () => inner.GetRecentlyTaggedAsync(tagName, since, ct));

    private Task<T> Run<T>(string operation, Func<Task<T>> action) =>
        metrics.MeasureAsync(operation, async () =>
        {
            try { return await action(); }
            catch (Exception ex) { metrics.Rejected(operation, ex); throw; }
        });

    private Task Run(string operation, Func<Task> action) =>
        Run<bool>(operation, async () => { await action(); return true; });
}
