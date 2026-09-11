using Microsoft.EntityFrameworkCore;
using System.Data;

namespace BackupOffice.Server.Service.Data;

/// <summary>
/// Evoluciona de forma transaccional el esquema SQLite que históricamente fue creado con
/// EnsureCreated. No elimina tablas, datos ni archivos y puede ejecutarse varias veces.
/// Las migraciones nuevas se registran en una tabla propia para no asumir que las bases ya
/// instaladas tienen __EFMigrationsHistory.
/// </summary>
public sealed class BackupDatabaseSchemaMigrator(ILogger<BackupDatabaseSchemaMigrator> logger)
{
    private static readonly SchemaMigration[] Migrations =
    [
        new(
            "20260909_IncrementalBackupSchema_v1",
            """
            CREATE TABLE IF NOT EXISTS "BackupSets" (
                "BackupSetId" TEXT NOT NULL CONSTRAINT "PK_BackupSets" PRIMARY KEY,
                "DeviceId" TEXT NOT NULL,
                "UserIdentity" TEXT NOT NULL,
                "DisplayName" TEXT NOT NULL,
                "StorageProvider" TEXT NOT NULL,
                "ContainerId" TEXT NOT NULL,
                "ContainerPath" TEXT NOT NULL,
                "Status" TEXT NOT NULL,
                "CreatedAtUtc" INTEGER NOT NULL,
                "LastBackupAtUtc" INTEGER NULL,
                "LastSuccessfulBackupAtUtc" INTEGER NULL,
                "LastSuccessfulBackupRunId" TEXT NULL,
                CONSTRAINT "FK_BackupSets_Devices_DeviceId" FOREIGN KEY ("DeviceId") REFERENCES "Devices" ("DeviceId") ON DELETE RESTRICT
            );
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_BackupSets_DeviceId_UserIdentity" ON "BackupSets" ("DeviceId", "UserIdentity");

            CREATE TABLE IF NOT EXISTS "BackupRuns" (
                "BackupRunId" TEXT NOT NULL CONSTRAINT "PK_BackupRuns" PRIMARY KEY,
                "BackupSetId" TEXT NOT NULL,
                "AttemptId" TEXT NULL,
                "RunType" TEXT NOT NULL,
                "Status" TEXT NOT NULL,
                "CreatedAtUtc" INTEGER NOT NULL,
                "StartedAtUtc" INTEGER NULL,
                "CompletedAtUtc" INTEGER NULL,
                "StagingPath" TEXT NOT NULL,
                "ResultMessage" TEXT NOT NULL,
                "ScannedBytes" INTEGER NOT NULL,
                "ChangedBytes" INTEGER NOT NULL,
                "TransferredBytes" INTEGER NOT NULL,
                "ScannedFileCount" INTEGER NOT NULL,
                "ChangedFileCount" INTEGER NOT NULL,
                "ReusedFileCount" INTEGER NOT NULL,
                CONSTRAINT "FK_BackupRuns_BackupSets_BackupSetId" FOREIGN KEY ("BackupSetId") REFERENCES "BackupSets" ("BackupSetId") ON DELETE CASCADE
            );
            CREATE INDEX IF NOT EXISTS "IX_BackupRuns_BackupSetId_Status" ON "BackupRuns" ("BackupSetId", "Status");
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_BackupRuns_AttemptId" ON "BackupRuns" ("AttemptId") WHERE "AttemptId" IS NOT NULL;

            CREATE TABLE IF NOT EXISTS "BackupFileManifestEntries" (
                "ManifestEntryId" TEXT NOT NULL CONSTRAINT "PK_BackupFileManifestEntries" PRIMARY KEY,
                "BackupSetId" TEXT NOT NULL,
                "SourceKind" TEXT NOT NULL,
                "RelativePath" TEXT NOT NULL,
                "SizeBytes" INTEGER NOT NULL,
                "LastWriteTimeUtc" INTEGER NOT NULL,
                "Sha256" TEXT NOT NULL,
                "StoredPath" TEXT NOT NULL,
                "Attributes" INTEGER NOT NULL,
                "LastSeenBackupRunId" TEXT NULL,
                "DeletedFromSource" INTEGER NOT NULL,
                "CreatedAtUtc" INTEGER NOT NULL,
                "UpdatedAtUtc" INTEGER NOT NULL,
                "LastVerifiedAtUtc" INTEGER NULL,
                CONSTRAINT "FK_BackupFileManifestEntries_BackupSets_BackupSetId" FOREIGN KEY ("BackupSetId") REFERENCES "BackupSets" ("BackupSetId") ON DELETE CASCADE
            );
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_BackupFileManifestEntries_BackupSetId_SourceKind_RelativePath" ON "BackupFileManifestEntries" ("BackupSetId", "SourceKind", "RelativePath");

            CREATE TABLE IF NOT EXISTS "BackupFileChunks" (
                "ChunkId" TEXT NOT NULL CONSTRAINT "PK_BackupFileChunks" PRIMARY KEY,
                "ManifestEntryId" TEXT NOT NULL,
                "ContentSha256" TEXT NOT NULL,
                "ChunkIndex" INTEGER NOT NULL,
                "OffsetBytes" INTEGER NOT NULL,
                "LengthBytes" INTEGER NOT NULL,
                "Sha256" TEXT NOT NULL,
                "CreatedAtUtc" INTEGER NOT NULL,
                CONSTRAINT "FK_BackupFileChunks_BackupFileManifestEntries_ManifestEntryId" FOREIGN KEY ("ManifestEntryId") REFERENCES "BackupFileManifestEntries" ("ManifestEntryId") ON DELETE CASCADE
            );
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_BackupFileChunks_ManifestEntryId_ContentSha256_ChunkIndex" ON "BackupFileChunks" ("ManifestEntryId", "ContentSha256", "ChunkIndex");
            """)
    ];

    public async Task MigrateAsync(BackupDbContext database, CancellationToken cancellationToken)
    {
        var connection = database.Database.GetDbConnection();
        var openedHere = connection.State != ConnectionState.Open;
        if (openedHere)
        {
            await connection.OpenAsync(cancellationToken);
        }

        try
        {
            await ExecuteAsync(
                connection,
                null,
                """
                CREATE TABLE IF NOT EXISTS "__BackupOfficeSchemaMigrations" (
                    "MigrationId" TEXT NOT NULL CONSTRAINT "PK___BackupOfficeSchemaMigrations" PRIMARY KEY,
                    "AppliedAtUtc" INTEGER NOT NULL
                );
                """,
                cancellationToken);

            var applied = await GetAppliedMigrationsAsync(connection, cancellationToken);
            foreach (var migration in Migrations.Where(migration => !applied.Contains(migration.Id)))
            {
                await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
                try
                {
                    await ExecuteAsync(connection, transaction, migration.Sql, cancellationToken);
                    await InsertMigrationAsync(connection, transaction, migration.Id, cancellationToken);
                    await transaction.CommitAsync(cancellationToken);
                    logger.LogInformation("Migración SQLite aplicada: {MigrationId}", migration.Id);
                }
                catch
                {
                    await transaction.RollbackAsync(cancellationToken);
                    throw;
                }
            }

            if (!applied.Contains("20260909_ManifestStoredPath_v2"))
            {
                await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
                try
                {
                    if (!await ColumnExistsAsync(connection, transaction, "BackupFileManifestEntries", "StoredPath", cancellationToken))
                    {
                        await ExecuteAsync(
                            connection,
                            transaction,
                            "ALTER TABLE \"BackupFileManifestEntries\" ADD COLUMN \"StoredPath\" TEXT NOT NULL DEFAULT '';",
                            cancellationToken);
                    }

                    await InsertMigrationAsync(connection, transaction, "20260909_ManifestStoredPath_v2", cancellationToken);
                    await transaction.CommitAsync(cancellationToken);
                    logger.LogInformation("Migración SQLite aplicada: {MigrationId}", "20260909_ManifestStoredPath_v2");
                }
                catch
                {
                    await transaction.RollbackAsync(cancellationToken);
                    throw;
                }
            }
        }
        finally
        {
            if (openedHere)
            {
                await connection.CloseAsync();
            }
        }
    }

    private static async Task<HashSet<string>> GetAppliedMigrationsAsync(
        System.Data.Common.DbConnection connection,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT \"MigrationId\" FROM \"__BackupOfficeSchemaMigrations\";";
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var applied = new HashSet<string>(StringComparer.Ordinal);
        while (await reader.ReadAsync(cancellationToken))
        {
            applied.Add(reader.GetString(0));
        }

        return applied;
    }

    private static async Task InsertMigrationAsync(
        System.Data.Common.DbConnection connection,
        System.Data.Common.DbTransaction transaction,
        string migrationId,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "INSERT INTO \"__BackupOfficeSchemaMigrations\" (\"MigrationId\", \"AppliedAtUtc\") VALUES ($id, $appliedAtUtc);";
        var id = command.CreateParameter();
        id.ParameterName = "$id";
        id.Value = migrationId;
        command.Parameters.Add(id);
        var appliedAtUtc = command.CreateParameter();
        appliedAtUtc.ParameterName = "$appliedAtUtc";
        appliedAtUtc.Value = DateTimeOffset.UtcNow.UtcTicks;
        command.Parameters.Add(appliedAtUtc);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task<bool> ColumnExistsAsync(
        System.Data.Common.DbConnection connection,
        System.Data.Common.DbTransaction transaction,
        string tableName,
        string columnName,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "PRAGMA table_info(\"" + tableName.Replace("\"", "\"\"") + "\");";
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            if (string.Equals(reader.GetString(1), columnName, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static async Task ExecuteAsync(
        System.Data.Common.DbConnection connection,
        System.Data.Common.DbTransaction? transaction,
        string sql,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private sealed record SchemaMigration(string Id, string Sql);
}
