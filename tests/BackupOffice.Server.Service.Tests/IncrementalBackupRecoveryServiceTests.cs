using BackupOffice.Server.Service.Domain;
using BackupOffice.Server.Service.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;

namespace BackupOffice.Server.Service.Tests;

public sealed class IncrementalBackupRecoveryServiceTests
{
    [Fact]
    public async Task StartupRecoveryQuarantinesStagingAndPreservesLastConfirmedVersion()
    {
        await using var host = await WorkerTestHost.CreateAsync();
        using var temporary = new TemporaryDirectory();
        var legacy = new LegacySnapshotBackupStorageProvider(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["BackupOffice:StorageRoot"] = temporary.Path })
            .Build());
        var registry = new BackupStorageProviderRegistry([legacy, new VhdxBackupStorageProvider()]);
        var coordinator = new BackupSetCoordinator(new IncrementalManifestService());
        var recovery = new IncrementalBackupRecoveryService(
            registry,
            coordinator,
            NullLogger<IncrementalBackupRecoveryService>.Instance);

        await host.WithDatabaseAsync(async database =>
        {
            var device = new Device { DeviceId = Guid.NewGuid(), MachineName = "RECOVERY-PC", TokenHash = "test" };
            database.Devices.Add(device);
            await database.SaveChangesAsync();
            var backupSet = await coordinator.GetOrCreateAsync(database, device, "S-1-recovery", CancellationToken.None);
            var runId = Guid.NewGuid();
            var session = await legacy.BeginStagingAsync(backupSet, new BackupRun { BackupRunId = runId }, CancellationToken.None);
            backupSet.ContainerPath = session.ContainerPath;
            var run = await coordinator.BeginRunAsync(database, backupSet, null, session.StagingPath, CancellationToken.None, runId);
            run.Status = BackupRunStatuses.Transferring;
            await File.WriteAllTextAsync(Path.Combine(session.StagingPath, "incomplete.txt"), "pendiente");
            await database.SaveChangesAsync();

            await recovery.RecoverInterruptedRunsAsync(database, CancellationToken.None);

            Assert.Equal(BackupRunStatuses.Interrupted, run.Status);
            Assert.False(Directory.Exists(session.StagingPath));
            Assert.True(Directory.Exists(Path.Combine(session.ContainerPath, "_interrupted", runId.ToString("N"))));
            return 0;
        });
    }
}
