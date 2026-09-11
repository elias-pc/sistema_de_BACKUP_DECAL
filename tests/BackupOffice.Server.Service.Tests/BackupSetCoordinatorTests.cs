using BackupOffice.Contracts;
using BackupOffice.Server.Service.Domain;
using BackupOffice.Server.Service.Services;

namespace BackupOffice.Server.Service.Tests;

public sealed class BackupSetCoordinatorTests
{
    [Fact]
    public async Task CommitCreatesFullThenIncrementalManifestAndKeepsConfirmedSetOnInterruption()
    {
        await using var host = await WorkerTestHost.CreateAsync();
        var coordinator = new BackupSetCoordinator(new IncrementalManifestService());
        await host.WithDatabaseAsync(async database =>
        {
            var device = new Device
            {
                DeviceId = Guid.NewGuid(),
                MachineName = "PATRICIA-PC",
                DisplayName = "Patricia PC",
                WindowsUser = "patricia",
                TokenHash = "test"
            };
            database.Devices.Add(device);
            await database.SaveChangesAsync();

            var backupSet = await coordinator.GetOrCreateAsync(database, device, "S-1-5-21-test", CancellationToken.None);
            var firstRun = await coordinator.BeginRunAsync(database, backupSet, null, "staging/full", CancellationToken.None);
            var firstComparison = await coordinator.CompareAsync(database, backupSet, [File("ventas.xlsx", 100, 'A')], CancellationToken.None);
            await coordinator.CommitAsync(database, backupSet, firstRun, firstComparison, CancellationToken.None);

            Assert.Equal(BackupRunTypes.Full, firstRun.RunType);
            Assert.Equal(BackupRunStatuses.Completed, firstRun.Status);
            Assert.Equal(BackupSetStatuses.Valid, backupSet.Status);
            Assert.Equal(firstRun.BackupRunId, backupSet.LastSuccessfulBackupRunId);

            var secondRun = await coordinator.BeginRunAsync(database, backupSet, null, "staging/incremental", CancellationToken.None);
            var secondComparison = await coordinator.CompareAsync(database, backupSet, [File("ventas.xlsx", 120, 'B')], CancellationToken.None);
            await coordinator.MarkInterruptedAsync(database, secondRun, "Red interrumpida", CancellationToken.None);

            Assert.Equal(BackupRunTypes.Incremental, secondRun.RunType);
            Assert.Equal(IncrementalFileChangeType.Modified, secondComparison.Changes.Single().ChangeType);
            Assert.Equal(BackupRunStatuses.Interrupted, secondRun.Status);
            Assert.Equal(firstRun.BackupRunId, backupSet.LastSuccessfulBackupRunId);
            Assert.Equal(BackupSetStatuses.Valid, backupSet.Status);
            return 0;
        });
    }

    private static BackupFileManifestItem File(string relativePath, long size, char hashCharacter)
    {
        return new BackupFileManifestItem
        {
            SourceKind = BackupSourceKinds.Desktop,
            RelativePath = relativePath,
            SizeBytes = size,
            LastWriteTimeUtc = new DateTimeOffset(2026, 9, 9, 12, 0, 0, TimeSpan.Zero),
            Sha256 = new string(hashCharacter, 64)
        };
    }
}
