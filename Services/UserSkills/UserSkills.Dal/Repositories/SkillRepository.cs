using Dapper;
using Microsoft.Data.SqlClient;
using UserSkills.Dal.Interfaces;
using UserSkills.Domain.Models;

namespace UserSkills.Dal.Repositories;

/// <summary>Читання локальної копії довідника навичок (Dapper + BaseDapperRepository) і її оновлення подіями Catalog.</summary>
public sealed class SkillRepository : BaseDapperRepository<Skill>, ISkillRepository
{
    public SkillRepository(SqlConnection connection, Func<SqlTransaction?> currentTransaction)
        : base(connection, currentTransaction,
            table: "dbo.Skills",
            columns: "Id, Name, CreatedAt, UpdatedAt, RowVersion",
            softDelete: true)
    {
    }

    // Id навички видає Catalog (не IDENTITY), тому він входить у список стовпців вставки.
    protected override IReadOnlyList<string> InsertColumns { get; } = ["Id", "Name"];

    // 1) UPDATE лише якщо подія новіша за застосовану (SourceUpdatedAt) — захист від out-of-order;
    // 2) якщо рядка немає взагалі (подію Created втрачено або ще не прийшло) — вставка;
    // 3) інакше подія застаріла. Результат: 1 — стан змінено, 0 — подію пропущено.
    private const string ApplySql = """
        UPDATE dbo.Skills
           SET Name = @Name,
               IsDeleted = @IsDeleted,
               DeletedAt = CASE WHEN @IsDeleted = 1 THEN @ChangedAt ELSE NULL END,
               UpdatedAt = SYSUTCDATETIME(),
               SourceUpdatedAt = @ChangedAt
         WHERE Id = @Id AND (SourceUpdatedAt IS NULL OR SourceUpdatedAt < @ChangedAt);

        IF @@ROWCOUNT > 0
            SELECT 1;
        ELSE IF EXISTS (SELECT 1 FROM dbo.Skills WHERE Id = @Id)
            SELECT 0;
        ELSE
        BEGIN
            INSERT INTO dbo.Skills (Id, Name, IsDeleted, DeletedAt, SourceUpdatedAt)
            VALUES (@Id, @Name, @IsDeleted, CASE WHEN @IsDeleted = 1 THEN @ChangedAt ELSE NULL END, @ChangedAt);
            SELECT 1;
        END
        """;

    public async Task<bool> ApplyCatalogChangeAsync(
        int id, string name, bool isDeleted, DateTime changedAt, CancellationToken ct = default)
    {
        await EnsureOpenAsync(ct);
        var applied = await Connection.ExecuteScalarAsync<int>(new CommandDefinition(
            ApplySql, new { Id = id, Name = name, IsDeleted = isDeleted, ChangedAt = changedAt },
            Transaction, cancellationToken: ct));
        return applied == 1;
    }
}
