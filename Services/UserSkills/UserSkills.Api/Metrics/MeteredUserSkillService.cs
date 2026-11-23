using UserSkills.Bll.Dtos;
using UserSkills.Bll.Services;

namespace UserSkills.Api.Metrics;

/// <summary>Декоратор метрик записів користувачів: тривалість кожної операції, бізнес-лічильники й відхилення (зовні кешу).</summary>
public sealed class MeteredUserSkillService(IUserSkillService inner, UserSkillsMetrics metrics) : IUserSkillService
{
    public Task<IReadOnlyList<UserSkillSummaryDto>> ListAsync(
        Guid userId, string? type, string? status, int pageNumber, int pageSize, CancellationToken ct = default) =>
        Run("list", () => inner.ListAsync(userId, type, status, pageNumber, pageSize, ct));

    public Task<UserSkillDto> GetByIdAsync(int id, CancellationToken ct = default) =>
        Run("get", () => inner.GetByIdAsync(id, ct));

    public Task<IReadOnlyList<UserSkillSummaryDto>> ListBySkillAsync(
        int skillId, string? type, int limit, CancellationToken ct = default) =>
        Run("list_by_skill", () => inner.ListBySkillAsync(skillId, type, limit, ct));

    public async Task<UserSkillDto> CreateAsync(Guid userId, CreateUserSkillDto input, CancellationToken ct = default)
    {
        var result = await Run("create", () => inner.CreateAsync(userId, input, ct));
        metrics.Created(input.Type);
        return result;
    }

    public Task<UserSkillDto> UpdateAsync(Guid userId, int id, UpdateUserSkillDto input, CancellationToken ct = default) =>
        Run("update", () => inner.UpdateAsync(userId, id, input, ct));

    public async Task<RowVersionDto> ChangeStatusAsync(Guid userId, int id, ChangeStatusDto input, CancellationToken ct = default)
    {
        var result = await Run("change_status", () => inner.ChangeStatusAsync(userId, id, input, ct));
        metrics.StatusChanged(input.NewStatus);
        return result;
    }

    public async Task DeleteAsync(Guid userId, int id, byte[] rowVersion, CancellationToken ct = default)
    {
        await Run("delete", () => inner.DeleteAsync(userId, id, rowVersion, ct));
        metrics.Deleted();
    }

    public Task<IReadOnlyList<StatusHistoryDto>> GetHistoryAsync(Guid userId, int id, CancellationToken ct = default) =>
        Run("history", () => inner.GetHistoryAsync(userId, id, ct));

    private Task<T> Run<T>(string operation, Func<Task<T>> action) =>
        metrics.MeasureAsync(operation, async () =>
        {
            try { return await action(); }
            catch (Exception ex) { metrics.Rejected(operation, ex); throw; }
        });

    private Task Run(string operation, Func<Task> action) =>
        Run<bool>(operation, async () => { await action(); return true; });
}
