using BackupOffice.Server.Service.Data;
using BackupOffice.Server.Service.Domain;
using Microsoft.EntityFrameworkCore;

namespace BackupOffice.Server.Service.Services;

/// <summary>
/// Se ejecuta al iniciar el servidor para impedir que una operación que quedó a medias por un
/// apagado sea considerada válida. El staging se mueve a cuarentena para diagnóstico; no borra
/// ninguna versión confirmada.
/// </summary>
public sealed class IncrementalBackupRecoveryService(
    BackupStorageProviderRegistry storageProviders,
    BackupSetCoordinator backupSetCoordinator,
    ILogger<IncrementalBackupRecoveryService> logger)
{
    public async Task RecoverInterruptedRunsAsync(BackupDbContext database, CancellationToken cancellationToken)
    {
        var interruptedRuns = await database.BackupRuns
            .Include(run => run.BackupSet)
            .Where(run => run.Status == BackupRunStatuses.Scanning ||
                          run.Status == BackupRunStatuses.Transferring ||
                          run.Status == BackupRunStatuses.Verifying ||
                          run.Status == BackupRunStatuses.Committing)
            .ToListAsync(cancellationToken);
        foreach (var backupRun in interruptedRuns)
        {
            var session = new BackupStorageStagingSession
            {
                BackupSetId = backupRun.BackupSetId,
                BackupRunId = backupRun.BackupRunId,
                ContainerPath = backupRun.BackupSet.ContainerPath,
                StagingPath = backupRun.StagingPath,
                VersionPath = Path.Combine(backupRun.BackupSet.ContainerPath, "Versions", backupRun.BackupRunId.ToString("N"))
            };
            try
            {
                var provider = storageProviders.GetRequired(backupRun.BackupSet.StorageProvider);
                await provider.QuarantineAsync(session, cancellationToken);
                await backupSetCoordinator.MarkInterruptedAsync(
                    database,
                    backupRun,
                    "El servidor se reinició antes de confirmar el respaldo.",
                    cancellationToken);
            }
            catch (Exception exception) when (exception is IOException or InvalidOperationException or NotSupportedException)
            {
                await backupSetCoordinator.MarkInterruptedAsync(
                    database,
                    backupRun,
                    "No se pudo recuperar el staging al iniciar: " + exception.Message,
                    cancellationToken);
                logger.LogError(exception, "No se pudo recuperar la ejecución incremental {BackupRunId}", backupRun.BackupRunId);
            }
        }
    }
}
