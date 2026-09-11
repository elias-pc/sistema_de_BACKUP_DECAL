using BackupOffice.Contracts;
using BackupOffice.Server.Service.Data;
using BackupOffice.Server.Service.Domain;
using Microsoft.EntityFrameworkCore;

namespace BackupOffice.Server.Service.Services;

/// <summary>
/// Coordina los metadatos incrementales sin reemplazar BackupAttempt ni el protocolo vigente.
/// El llamador debe publicar y verificar el staging antes de invocar CommitAsync.
/// </summary>
public sealed class BackupSetCoordinator(IncrementalManifestService manifestService)
{
    public async Task<BackupSet> GetOrCreateAsync(
        BackupDbContext database,
        Device device,
        string? permanentUserIdentity,
        CancellationToken cancellationToken)
    {
        var userIdentity = string.IsNullOrWhiteSpace(permanentUserIdentity)
            ? "legacy-device:" + device.DeviceId.ToString("N")
            : permanentUserIdentity.Trim();
        var existing = await database.BackupSets.SingleOrDefaultAsync(
            set => set.DeviceId == device.DeviceId && set.UserIdentity == userIdentity,
            cancellationToken);
        if (existing is not null)
        {
            return existing;
        }

        var backupSet = new BackupSet
        {
            BackupSetId = Guid.NewGuid(),
            DeviceId = device.DeviceId,
            UserIdentity = userIdentity,
            DisplayName = device.WindowsUser,
            ContainerId = Guid.NewGuid().ToString("N"),
            CreatedAtUtc = DateTimeOffset.UtcNow
        };
        database.BackupSets.Add(backupSet);
        await database.SaveChangesAsync(cancellationToken);
        return backupSet;
    }

    public async Task<BackupRun> BeginRunAsync(
        BackupDbContext database,
        BackupSet backupSet,
        Guid? attemptId,
        string stagingPath,
        CancellationToken cancellationToken,
        Guid? backupRunId = null)
    {
        var backupRun = new BackupRun
        {
            BackupRunId = backupRunId ?? Guid.NewGuid(),
            BackupSetId = backupSet.BackupSetId,
            AttemptId = attemptId,
            RunType = manifestService.DetermineRunType(backupSet),
            Status = BackupRunStatuses.Scanning,
            CreatedAtUtc = DateTimeOffset.UtcNow,
            StartedAtUtc = DateTimeOffset.UtcNow,
            StagingPath = stagingPath
        };
        database.BackupRuns.Add(backupRun);
        backupSet.LastBackupAtUtc = backupRun.StartedAtUtc;
        await database.SaveChangesAsync(cancellationToken);
        return backupRun;
    }

    public async Task<IncrementalManifestComparison> CompareAsync(
        BackupDbContext database,
        BackupSet backupSet,
        IReadOnlyCollection<BackupFileManifestItem> currentFiles,
        CancellationToken cancellationToken)
    {
        var previous = await database.BackupFileManifestEntries
            .Where(entry => entry.BackupSetId == backupSet.BackupSetId)
            .ToListAsync(cancellationToken);
        return manifestService.Compare(previous, currentFiles);
    }

    /// <summary>
    /// Persiste el manifiesto solo después de que los archivos/staging hayan sido verificados y
    /// publicados por el proveedor. Por tanto un intento interrumpido no cambia el estado válido.
    /// </summary>
    public async Task CommitAsync(
        BackupDbContext database,
        BackupSet backupSet,
        BackupRun backupRun,
        IncrementalManifestComparison comparison,
        IReadOnlyDictionary<string, string>? storedPaths,
        CancellationToken cancellationToken)
    {
        if (backupRun.Status is BackupRunStatuses.Completed or BackupRunStatuses.Failed or BackupRunStatuses.Interrupted)
        {
            throw new InvalidOperationException("La ejecución ya terminó y no puede confirmarse nuevamente.");
        }

        backupRun.Status = BackupRunStatuses.Committing;
        var now = DateTimeOffset.UtcNow;
        foreach (var change in comparison.Changes)
        {
            if (change.ChangeType == IncrementalFileChangeType.Deleted)
            {
                if (change.Previous is not null)
                {
                    change.Previous.DeletedFromSource = true;
                    change.Previous.UpdatedAtUtc = now;
                }

                continue;
            }

            var current = change.Current
                ?? throw new InvalidOperationException("Un cambio de archivo no contiene metadatos actuales.");
            var entry = change.Previous;
            if (entry is null)
            {
                entry = new BackupFileManifestEntry
                {
                    ManifestEntryId = Guid.NewGuid(),
                    BackupSetId = backupSet.BackupSetId,
                    SourceKind = current.SourceKind,
                    RelativePath = current.RelativePath,
                    CreatedAtUtc = now
                };
                database.BackupFileManifestEntries.Add(entry);
            }

            entry.SizeBytes = current.SizeBytes;
            entry.LastWriteTimeUtc = current.LastWriteTimeUtc;
            entry.Sha256 = current.Sha256;
            if (storedPaths is not null && storedPaths.TryGetValue(GetKey(current), out var storedPath))
            {
                entry.StoredPath = storedPath;
            }
            entry.LastSeenBackupRunId = backupRun.BackupRunId;
            entry.DeletedFromSource = false;
            entry.UpdatedAtUtc = now;
            if (change.ChangeType != IncrementalFileChangeType.Unchanged)
            {
                entry.LastVerifiedAtUtc = now;
            }
        }

        backupRun.ScannedFileCount = comparison.Changes.Count(change => change.ChangeType != IncrementalFileChangeType.Deleted);
        backupRun.ChangedFileCount = comparison.NewCount + comparison.ModifiedCount;
        backupRun.ReusedFileCount = comparison.UnchangedCount;
        backupRun.ChangedBytes = comparison.ChangedBytes;
        backupRun.Status = BackupRunStatuses.Completed;
        backupRun.CompletedAtUtc = now;
        backupSet.LastSuccessfulBackupAtUtc = now;
        backupSet.LastSuccessfulBackupRunId = backupRun.BackupRunId;
        backupSet.Status = BackupSetStatuses.Valid;
        await database.SaveChangesAsync(cancellationToken);
    }

    public Task CommitAsync(
        BackupDbContext database,
        BackupSet backupSet,
        BackupRun backupRun,
        IncrementalManifestComparison comparison,
        CancellationToken cancellationToken)
    {
        return CommitAsync(database, backupSet, backupRun, comparison, null, cancellationToken);
    }

    public async Task MarkInterruptedAsync(
        BackupDbContext database,
        BackupRun backupRun,
        string message,
        CancellationToken cancellationToken)
    {
        if (backupRun.Status == BackupRunStatuses.Completed)
        {
            throw new InvalidOperationException("No se puede interrumpir una ejecución ya confirmada.");
        }

        backupRun.Status = BackupRunStatuses.Interrupted;
        backupRun.ResultMessage = message;
        backupRun.CompletedAtUtc = DateTimeOffset.UtcNow;
        await database.SaveChangesAsync(cancellationToken);
    }

    private static string GetKey(BackupFileManifestItem file)
    {
        return file.SourceKind + "|" + file.RelativePath;
    }
}
