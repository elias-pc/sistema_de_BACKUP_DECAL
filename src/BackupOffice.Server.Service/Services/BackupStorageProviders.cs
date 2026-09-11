using BackupOffice.Server.Service.Domain;
using System.Collections.Concurrent;

namespace BackupOffice.Server.Service.Services;

/// <summary>
/// Aísla la lógica del respaldo incremental de su formato físico. El proveedor se encarga de
/// publicar una versión solo después de que el coordinador haya validado su staging.
/// </summary>
public interface IBackupStorageProvider
{
    string ProviderId { get; }

    Task<BackupStorageProviderValidation> ValidateAsync(CancellationToken cancellationToken);
    Task<BackupStorageStagingSession> BeginStagingAsync(
        BackupSet backupSet,
        BackupRun backupRun,
        CancellationToken cancellationToken);
    Task<string> CommitAsync(BackupStorageStagingSession session, CancellationToken cancellationToken);
    Task QuarantineAsync(BackupStorageStagingSession session, CancellationToken cancellationToken);
}

public sealed class BackupStorageProviderValidation
{
    public bool IsSupported { get; init; }
    public string Message { get; init; } = string.Empty;
}

public sealed class BackupStorageStagingSession
{
    public Guid BackupSetId { get; init; }
    public Guid BackupRunId { get; init; }
    public string ContainerPath { get; init; } = string.Empty;
    public string StagingPath { get; init; } = string.Empty;
    public string VersionPath { get; init; } = string.Empty;
}

/// <summary>
/// Mantiene el formato actual basado en archivos y NTFS. Cada versión se prepara en una carpeta
/// staging en el mismo volumen y se publica con un único movimiento de directorio.
/// </summary>
public sealed class LegacySnapshotBackupStorageProvider(IConfiguration configuration) : IBackupStorageProvider
{
    public string ProviderId => BackupStorageProviders.LegacySnapshot;

    public Task<BackupStorageProviderValidation> ValidateAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            EnsureStorageAvailable();
            return Task.FromResult(new BackupStorageProviderValidation
            {
                IsSupported = true,
                Message = "Almacenamiento NTFS disponible para el proveedor LegacySnapshot."
            });
        }
        catch (IOException exception)
        {
            return Task.FromResult(new BackupStorageProviderValidation
            {
                IsSupported = false,
                Message = exception.Message
            });
        }
    }

    public async Task<BackupStorageStagingSession> BeginStagingAsync(
        BackupSet backupSet,
        BackupRun backupRun,
        CancellationToken cancellationToken)
    {
        var validation = await ValidateAsync(cancellationToken);
        if (!validation.IsSupported)
        {
            throw new IOException(validation.Message);
        }

        var containerPath = string.IsNullOrWhiteSpace(backupSet.ContainerPath)
            ? Path.Combine(StorageRoot, "Incremental", "Sets", backupSet.BackupSetId.ToString("N"))
            : backupSet.ContainerPath;
        var stagingPath = Path.Combine(containerPath, "_staging", backupRun.BackupRunId.ToString("N"));
        var versionPath = Path.Combine(containerPath, "Versions", backupRun.BackupRunId.ToString("N"));
        if (Directory.Exists(stagingPath) || Directory.Exists(versionPath))
        {
            throw new InvalidOperationException("Ya existe una operación de almacenamiento para esta ejecución.");
        }

        Directory.CreateDirectory(stagingPath);
        return new BackupStorageStagingSession
        {
            BackupSetId = backupSet.BackupSetId,
            BackupRunId = backupRun.BackupRunId,
            ContainerPath = containerPath,
            StagingPath = stagingPath,
            VersionPath = versionPath
        };
    }

    public Task<string> CommitAsync(BackupStorageStagingSession session, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!Directory.Exists(session.StagingPath))
        {
            throw new DirectoryNotFoundException("No existe el staging que se intentó confirmar.");
        }

        if (Directory.Exists(session.VersionPath))
        {
            throw new InvalidOperationException("La versión de respaldo ya fue publicada y no se sobrescribirá.");
        }

        Directory.CreateDirectory(Path.GetDirectoryName(session.VersionPath)!);
        Directory.Move(session.StagingPath, session.VersionPath);
        return Task.FromResult(session.VersionPath);
    }

    public Task QuarantineAsync(BackupStorageStagingSession session, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!Directory.Exists(session.StagingPath))
        {
            return Task.CompletedTask;
        }

        var interruptedPath = Path.Combine(
            session.ContainerPath,
            "_interrupted",
            session.BackupRunId.ToString("N"));
        if (Directory.Exists(interruptedPath))
        {
            throw new InvalidOperationException("Ya existe un staging interrumpido con el mismo identificador.");
        }

        Directory.CreateDirectory(Path.GetDirectoryName(interruptedPath)!);
        Directory.Move(session.StagingPath, interruptedPath);
        return Task.CompletedTask;
    }

    private string StorageRoot => configuration["BackupOffice:StorageRoot"]
        ?? throw new InvalidOperationException("Falta BackupOffice:StorageRoot.");

    private void EnsureStorageAvailable()
    {
        var root = Path.GetPathRoot(StorageRoot);
        if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
        {
            throw new IOException("El disco de respaldos no está conectado.");
        }

        var drive = new DriveInfo(root);
        if (!string.Equals(drive.DriveFormat, "NTFS", StringComparison.OrdinalIgnoreCase))
        {
            throw new IOException("El disco de respaldos debe utilizar NTFS.");
        }

        Directory.CreateDirectory(StorageRoot);
    }
}

/// <summary>
/// Declara el backend VHDX sin efectuar montajes automáticos. No puede activarse hasta que la
/// compatibilidad del Windows destino y la recuperación ante corte de energía se hayan probado.
/// </summary>
public sealed class VhdxBackupStorageProvider : IBackupStorageProvider
{
    private const string Message = "El proveedor VHDX está deshabilitado hasta validar montaje, desmontaje y recuperación en el servidor objetivo.";

    public string ProviderId => BackupStorageProviders.Vhdx;

    public Task<BackupStorageProviderValidation> ValidateAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(new BackupStorageProviderValidation
        {
            IsSupported = false,
            Message = Message
        });
    }

    public Task<BackupStorageStagingSession> BeginStagingAsync(
        BackupSet backupSet,
        BackupRun backupRun,
        CancellationToken cancellationToken)
    {
        throw new NotSupportedException(Message);
    }

    public Task<string> CommitAsync(BackupStorageStagingSession session, CancellationToken cancellationToken)
    {
        throw new NotSupportedException(Message);
    }

    public Task QuarantineAsync(BackupStorageStagingSession session, CancellationToken cancellationToken)
    {
        throw new NotSupportedException(Message);
    }
}

public sealed class BackupStorageProviderRegistry(IEnumerable<IBackupStorageProvider> providers)
{
    private readonly IReadOnlyDictionary<string, IBackupStorageProvider> providersById = providers
        .ToDictionary(provider => provider.ProviderId, StringComparer.OrdinalIgnoreCase);

    public IBackupStorageProvider GetRequired(string providerId)
    {
        if (string.IsNullOrWhiteSpace(providerId) || !providersById.TryGetValue(providerId, out var provider))
        {
            throw new InvalidOperationException("El proveedor de almacenamiento configurado no existe: " + providerId + ".");
        }

        return provider;
    }
}

/// <summary>
/// Impide dos escrituras simultáneas sobre el mismo BackupSet, sin bloquear conjuntos de otros
/// usuarios. El coordinador deberá adquirir este bloqueo durante toda una ejecución incremental.
/// </summary>
public sealed class BackupSetLock
{
    private readonly ConcurrentDictionary<Guid, SemaphoreSlim> locks = new();

    public SemaphoreSlim Get(Guid backupSetId)
    {
        return locks.GetOrAdd(backupSetId, _ => new SemaphoreSlim(1, 1));
    }
}
