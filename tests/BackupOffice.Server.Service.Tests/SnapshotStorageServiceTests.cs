using BackupOffice.Contracts;
using BackupOffice.Server.Service.Domain;
using BackupOffice.Server.Service.Services;
using Microsoft.Extensions.Configuration;
using System.Security.Cryptography;
using System.Text;

namespace BackupOffice.Server.Service.Tests;

public sealed class SnapshotStorageServiceTests
{
    [Fact]
    public async Task ManifestRejectsParentDirectoryNavigation()
    {
        using var temporary = new TemporaryDirectory();
        await using var host = await WorkerTestHost.CreateAsync();
        var storage = CreateStorage(temporary.Path);
        var entities = await SeedAttemptAsync(host);
        var manifest = new BackupManifestRequest { AttemptId = entities.Attempt.AttemptId };
        manifest.Files.Add(new BackupFileManifestItem
        {
            SourceKind = BackupSourceKinds.Desktop,
            RelativePath = "..\\outside.txt",
            SizeBytes = 10,
            LastWriteTimeUtc = DateTimeOffset.UtcNow,
            Sha256 = new string('A', 64)
        });

        var exception = await host.WithDatabaseAsync(async database => await Assert.ThrowsAsync<InvalidOperationException>(
            () => storage.PrepareManifestAsync(
                entities.Device,
                entities.Attempt,
                manifest,
                database,
                CancellationToken.None)));

        Assert.Contains("navegación", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.False(File.Exists(Path.Combine(temporary.Path, "outside.txt")));
    }

    [Fact]
    public async Task ChunkUploadCompletesOnlyWhenSha256Matches()
    {
        using var temporary = new TemporaryDirectory();
        var storage = CreateStorage(temporary.Path);
        var content = Encoding.UTF8.GetBytes("BackupOffice verified content");
        var file = CreateFileRecord(temporary.Path, content, Convert.ToHexString(SHA256.HashData(content)));

        await using var stream = new MemoryStream(content);
        var status = await storage.AppendChunkAsync(
            file,
            chunkIndex: 0,
            stream,
            content.Length,
            CancellationToken.None);
        Assert.Equal(content.Length, status.ReceivedBytes);
        Assert.Equal(1, status.NextChunkIndex);
        Assert.False(status.IsComplete);

        await storage.CompleteFileAsync(file, CancellationToken.None);

        Assert.Equal("Complete", file.Status);
        Assert.Equal(content, await File.ReadAllBytesAsync(file.DestinationPath));
        Assert.False(File.Exists(file.TemporaryPath));
    }

    [Fact]
    public async Task HashMismatchIsReportedAndDestinationIsNotPublished()
    {
        using var temporary = new TemporaryDirectory();
        var storage = CreateStorage(temporary.Path);
        var content = Encoding.UTF8.GetBytes("corrupted content");
        var file = CreateFileRecord(temporary.Path, content, new string('0', 64));

        await using (var stream = new MemoryStream(content))
        {
            await storage.AppendChunkAsync(
                file,
                chunkIndex: 0,
                stream,
                content.Length,
                CancellationToken.None);
        }

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => storage.CompleteFileAsync(file, CancellationToken.None));

        Assert.Contains("SHA-256", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("HashMismatch", file.Status);
        Assert.False(File.Exists(file.DestinationPath));
    }

    [Fact]
    public async Task ChunksMustArriveInSequenceAndWithinDeclaredSize()
    {
        using var temporary = new TemporaryDirectory();
        var storage = CreateStorage(temporary.Path);
        var content = Encoding.UTF8.GetBytes("1234");
        var file = CreateFileRecord(temporary.Path, content, Convert.ToHexString(SHA256.HashData(content)));

        await using var stream = new MemoryStream(content);
        await Assert.ThrowsAsync<InvalidOperationException>(() => storage.AppendChunkAsync(
            file,
            chunkIndex: 1,
            stream,
            content.Length,
            CancellationToken.None));

        await using var oversized = new MemoryStream(Encoding.UTF8.GetBytes("12345"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => storage.AppendChunkAsync(
            file,
            chunkIndex: 0,
            oversized,
            contentLength: 5,
            CancellationToken.None));
    }

    private static SnapshotStorageService CreateStorage(string storageRoot)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["BackupOffice:StorageRoot"] = storageRoot
            })
            .Build();
        return new SnapshotStorageService(configuration);
    }

    private static BackupFileRecord CreateFileRecord(string storageRoot, byte[] content, string sha256)
    {
        return new BackupFileRecord
        {
            FileId = Guid.NewGuid(),
            AttemptId = Guid.NewGuid(),
            SourceKind = BackupSourceKinds.Desktop,
            RelativePath = "document.txt",
            SizeBytes = content.Length,
            Sha256 = sha256,
            LastWriteTimeUtc = DateTimeOffset.UtcNow,
            TemporaryPath = Path.Combine(storageRoot, "temporary", "document.part"),
            DestinationPath = Path.Combine(storageRoot, "snapshot", "document.txt")
        };
    }

    private static Task<(Device Device, BackupAttempt Attempt)> SeedAttemptAsync(WorkerTestHost host)
    {
        return host.WithDatabaseAsync(async database =>
        {
            var device = new Device
            {
                DeviceId = Guid.NewGuid(),
                MachineName = "PILOT-PC",
                DisplayName = "Pilot",
                WindowsUser = "pilot-user",
                TokenHash = "test"
            };
            var job = new BackupJob
            {
                JobId = Guid.NewGuid(),
                SnapshotDate = "2026-08-26",
                CreatedAtUtc = DateTimeOffset.UtcNow
            };
            var attempt = new BackupAttempt
            {
                AttemptId = Guid.NewGuid(),
                Job = job,
                Device = device,
                AttemptNumber = 1,
                NotBeforeUtc = DateTimeOffset.UtcNow,
                CutoffUtc = DateTimeOffset.UtcNow.AddHours(1)
            };
            database.AddRange(device, job, attempt);
            await database.SaveChangesAsync();
            return (device, attempt);
        });
    }
}
