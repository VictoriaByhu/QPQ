using Dapper;
using Microsoft.Data.SqlClient;
using UserSkills.Dal.Interfaces;

namespace UserSkills.Dal.Repositories;

/// <summary>
/// Журнал оброблених подій. TryAdd — INSERT: порушення PRIMARY KEY (2627) означає, що подію вже оброблено.
/// Викликається в тій самій транзакції, що й зміна копії, тож «подію записано» і «зміну застосовано» —
/// або обидва, або жодного.
/// </summary>
public sealed class ProcessedEventRepository(SqlConnection connection, Func<SqlTransaction?> currentTransaction)
    : RepositoryBase(connection, currentTransaction), IProcessedEventRepository
{
    private const int PrimaryKeyViolation = 2627;

    public async Task<bool> TryAddAsync(Guid eventId, CancellationToken ct = default)
    {
        await EnsureOpenAsync(ct);
        try
        {
            await Connection.ExecuteAsync(new CommandDefinition(
                "INSERT INTO dbo.ProcessedEvents (EventId) VALUES (@EventId)", new { EventId = eventId },
                Transaction, cancellationToken: ct));
            return true;
        }
        catch (SqlException ex) when (ex.Number == PrimaryKeyViolation)
        {
            return false;
        }
    }
}
