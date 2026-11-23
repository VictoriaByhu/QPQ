using Dapper;
using Microsoft.Data.SqlClient;

namespace UserSkills.Dal;

/// <summary>
/// Об'єкти бази для споживача подій (Лаб. 08): таблиця ProcessedEvents і стовпець Skills.SourceUpdatedAt.
/// Скрипт ідемпотентний і збігається з db/p1/userskills.schema.sql: на віддаленому сервері, де схему розгорнули
/// до Лаб. 08, потрібні об'єкти з'являться при першому старті сервісу.
/// </summary>
public static class MessagingSchema
{
    private const string Script = """
        IF COL_LENGTH(N'dbo.Skills', N'SourceUpdatedAt') IS NULL
            ALTER TABLE dbo.Skills ADD SourceUpdatedAt DATETIME2 NULL;

        IF OBJECT_ID(N'dbo.ProcessedEvents', N'U') IS NULL
            CREATE TABLE dbo.ProcessedEvents (
                EventId     UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_ProcessedEvents PRIMARY KEY,
                ProcessedAt DATETIME2        NOT NULL CONSTRAINT DF_ProcessedEvents_ProcessedAt DEFAULT SYSUTCDATETIME()
            );
        """;

    public static async Task EnsureAsync(string connectionString, CancellationToken ct = default)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(ct);
        await connection.ExecuteAsync(new CommandDefinition(Script, cancellationToken: ct));
    }
}
