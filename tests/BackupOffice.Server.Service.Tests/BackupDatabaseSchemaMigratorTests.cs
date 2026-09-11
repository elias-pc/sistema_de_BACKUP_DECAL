using BackupOffice.Server.Service.Data;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace BackupOffice.Server.Service.Tests;

public sealed class BackupDatabaseSchemaMigratorTests
{
    [Fact]
    public async Task MigrationAddsIncrementalTablesAndPreservesLegacyDeviceRows()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await ExecuteAsync(connection, """
            CREATE TABLE "Devices" (
                "DeviceId" TEXT NOT NULL CONSTRAINT "PK_Devices" PRIMARY KEY,
                "MachineName" TEXT NOT NULL,
                "DisplayName" TEXT NOT NULL,
                "WindowsUser" TEXT NOT NULL,
                "OperatingSystem" TEXT NOT NULL,
                "IpAddress" TEXT NOT NULL,
                "AgentVersion" TEXT NOT NULL,
                "TokenHash" TEXT NOT NULL,
                "RegisteredAtUtc" INTEGER NOT NULL,
                "LastHeartbeatUtc" INTEGER NULL,
                "IsActive" INTEGER NOT NULL,
                "OutlookRunning" INTEGER NOT NULL,
                "DesktopFound" INTEGER NOT NULL,
                "PstFound" INTEGER NOT NULL,
                "LocalFreeBytes" INTEGER NOT NULL,
                "CurrentState" TEXT NOT NULL
            );
            INSERT INTO "Devices" VALUES ('7B825E37-73A9-45F1-BE3A-C6B92718B60E', 'LEGACY-PC', 'Legacy', 'patricia', 'Windows', '', '1.0', 'hash', 0, NULL, 1, 0, 1, 1, 0, 'Ready');
            """);

        var options = new DbContextOptionsBuilder<BackupDbContext>()
            .UseSqlite(connection)
            .Options;
        await using var database = new BackupDbContext(options);
        var migrator = new BackupDatabaseSchemaMigrator(NullLogger<BackupDatabaseSchemaMigrator>.Instance);

        await migrator.MigrateAsync(database, CancellationToken.None);
        await migrator.MigrateAsync(database, CancellationToken.None);

        Assert.Equal(1L, await ScalarAsync(connection, "SELECT COUNT(*) FROM \"Devices\";"));
        Assert.Equal(1L, await ScalarAsync(connection, "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = 'BackupSets';"));
        Assert.Equal(1L, await ScalarAsync(connection, "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = 'BackupRuns';"));
        Assert.Equal(1L, await ScalarAsync(connection, "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = 'BackupFileManifestEntries';"));
        Assert.Equal(1L, await ScalarAsync(connection, "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = 'BackupFileChunks';"));
        Assert.Equal(2L, await ScalarAsync(connection, "SELECT COUNT(*) FROM \"__BackupOfficeSchemaMigrations\";"));
    }

    private static async Task ExecuteAsync(SqliteConnection connection, string sql)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }

    private static async Task<long> ScalarAsync(SqliteConnection connection, string sql)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return (long)(await command.ExecuteScalarAsync())!;
    }
}
