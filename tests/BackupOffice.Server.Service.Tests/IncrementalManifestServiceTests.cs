using BackupOffice.Contracts;
using BackupOffice.Server.Service.Domain;
using BackupOffice.Server.Service.Services;

namespace BackupOffice.Server.Service.Tests;

public sealed class IncrementalManifestServiceTests
{
    private readonly IncrementalManifestService service = new();
    private static readonly DateTimeOffset Timestamp = new(2026, 9, 9, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void FirstBackupIsFullAndMarksEveryFileAsNew()
    {
        var comparison = service.Compare([], [File("contabilidad.xlsx"), File("correo.pst")]);

        Assert.Equal(BackupRunTypes.Full, service.DetermineRunType(null));
        Assert.Equal(2, comparison.NewCount);
        Assert.Equal(0, comparison.UnchangedCount);
        Assert.Equal(0, comparison.ModifiedCount);
        Assert.Equal(0, comparison.DeletedCount);
    }

    [Fact]
    public void SecondBackupWithoutChangesDoesNotTransferFiles()
    {
        var previous = Entry("contabilidad.xlsx", 1024, Timestamp, 'A');
        var current = File("contabilidad.xlsx", 1024, Timestamp, 'A');
        var backupSet = new BackupSet { LastSuccessfulBackupRunId = Guid.NewGuid() };

        var comparison = service.Compare([previous], [current]);

        Assert.Equal(BackupRunTypes.Incremental, service.DetermineRunType(backupSet));
        Assert.Equal(1, comparison.UnchangedCount);
        Assert.Equal(0, comparison.ChangedBytes);
    }

    [Fact]
    public void ModifiedExcelIsTheOnlyModifiedFile()
    {
        var previous = new[]
        {
            Entry("contabilidad.xlsx", 1024, Timestamp, 'A'),
            Entry("informe.pdf", 2048, Timestamp, 'B')
        };
        var current = new[]
        {
            File("contabilidad.xlsx", 1536, Timestamp.AddMinutes(5), 'C'),
            File("informe.pdf", 2048, Timestamp, 'B')
        };

        var comparison = service.Compare(previous, current);

        Assert.Equal(1, comparison.ModifiedCount);
        Assert.Equal("contabilidad.xlsx", comparison.Changes.Single(change =>
            change.ChangeType == IncrementalFileChangeType.Modified).Current!.RelativePath);
        Assert.Equal(1, comparison.UnchangedCount);
    }

    [Fact]
    public void NewAndDeletedFilesAreReportedWithoutRemovingHistory()
    {
        var removed = Entry("historial.xlsx", 1024, Timestamp, 'A');
        var retained = Entry("actual.xlsx", 512, Timestamp, 'B');
        var current = new[]
        {
            File("actual.xlsx", 512, Timestamp, 'B'),
            File("nuevo.xlsx", 256, Timestamp, 'C')
        };

        var comparison = service.Compare([removed, retained], current);

        Assert.Equal(1, comparison.NewCount);
        Assert.Equal(1, comparison.DeletedCount);
        Assert.Same(removed, comparison.Changes.Single(change =>
            change.ChangeType == IncrementalFileChangeType.Deleted).Previous);
    }

    private static BackupFileManifestItem File(
        string relativePath,
        long size = 1024,
        DateTimeOffset? timestamp = null,
        char hashCharacter = 'A')
    {
        return new BackupFileManifestItem
        {
            SourceKind = relativePath.EndsWith(".pst", StringComparison.OrdinalIgnoreCase)
                ? BackupSourceKinds.OutlookPst
                : BackupSourceKinds.Desktop,
            RelativePath = relativePath,
            SizeBytes = size,
            LastWriteTimeUtc = timestamp ?? Timestamp,
            Sha256 = new string(hashCharacter, 64)
        };
    }

    private static BackupFileManifestEntry Entry(
        string relativePath,
        long size,
        DateTimeOffset timestamp,
        char hashCharacter)
    {
        return new BackupFileManifestEntry
        {
            ManifestEntryId = Guid.NewGuid(),
            SourceKind = relativePath.EndsWith(".pst", StringComparison.OrdinalIgnoreCase)
                ? BackupSourceKinds.OutlookPst
                : BackupSourceKinds.Desktop,
            RelativePath = relativePath,
            SizeBytes = size,
            LastWriteTimeUtc = timestamp,
            Sha256 = new string(hashCharacter, 64),
            CreatedAtUtc = Timestamp,
            UpdatedAtUtc = Timestamp
        };
    }
}
