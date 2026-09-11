using BackupOffice.Server.Service.Domain;
using BackupOffice.Server.Service.Services;
using Microsoft.Extensions.Configuration;

namespace BackupOffice.Server.Service.Tests;

public sealed class BackupStorageProvidersTests
{
    [Fact]
    public async Task LegacyProviderPublishesStagingWithoutReplacingPreviousVersion()
    {
        using var temporary = new TemporaryDirectory();
        var provider = CreateLegacyProvider(temporary.Path);
        var backupSet = new BackupSet { BackupSetId = Guid.NewGuid() };
        var firstRun = new BackupRun { BackupRunId = Guid.NewGuid() };
        var firstSession = await provider.BeginStagingAsync(backupSet, firstRun, CancellationToken.None);
        var stagedFile = Path.Combine(firstSession.StagingPath, "Escritorio", "nota.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(stagedFile)!);
        await File.WriteAllTextAsync(stagedFile, "versión confirmada");

        var firstVersion = await provider.CommitAsync(firstSession, CancellationToken.None);
        Assert.True(File.Exists(Path.Combine(firstVersion, "Escritorio", "nota.txt")));

        var interruptedRun = new BackupRun { BackupRunId = Guid.NewGuid() };
        var interruptedSession = await provider.BeginStagingAsync(backupSet, interruptedRun, CancellationToken.None);
        await File.WriteAllTextAsync(Path.Combine(interruptedSession.StagingPath, "incompleto.txt"), "pendiente");
        await provider.QuarantineAsync(interruptedSession, CancellationToken.None);

        Assert.True(File.Exists(Path.Combine(firstVersion, "Escritorio", "nota.txt")));
        Assert.False(Directory.Exists(interruptedSession.StagingPath));
        Assert.True(Directory.Exists(Path.Combine(firstSession.ContainerPath, "_interrupted", interruptedRun.BackupRunId.ToString("N"))));
    }

    [Fact]
    public async Task VhdxProviderCannotBeUsedBeforeCompatibilityValidation()
    {
        var provider = new VhdxBackupStorageProvider();

        var validation = await provider.ValidateAsync(CancellationToken.None);

        Assert.False(validation.IsSupported);
        Assert.Contains("deshabilitado", validation.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task BackupSetLockSerializesSameSetWithoutBlockingOtherSets()
    {
        var backupSetLock = new BackupSetLock();
        var firstSet = Guid.NewGuid();
        var secondSet = Guid.NewGuid();
        var first = backupSetLock.Get(firstSet);
        await first.WaitAsync();
        try
        {
            Assert.False(await backupSetLock.Get(firstSet).WaitAsync(TimeSpan.FromMilliseconds(50)));
            Assert.True(await backupSetLock.Get(secondSet).WaitAsync(TimeSpan.FromMilliseconds(50)));
            backupSetLock.Get(secondSet).Release();
        }
        finally
        {
            first.Release();
        }
    }

    private static LegacySnapshotBackupStorageProvider CreateLegacyProvider(string storageRoot)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["BackupOffice:StorageRoot"] = storageRoot
            })
            .Build();
        return new LegacySnapshotBackupStorageProvider(configuration);
    }
}
