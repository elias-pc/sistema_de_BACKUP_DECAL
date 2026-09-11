using System;
using System.Collections.Generic;

namespace BackupOffice.Server.Service.Domain;

/// <summary>
/// Representa el destino lógico y permanente de respaldo de un usuario en una máquina.
/// No sustituye los snapshots vigentes; permite habilitar el flujo incremental de forma gradual.
/// </summary>
public sealed class BackupSet
{
    public Guid BackupSetId { get; set; }
    public Guid DeviceId { get; set; }
    public Device Device { get; set; } = null!;
    public string UserIdentity { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string StorageProvider { get; set; } = BackupStorageProviders.LegacySnapshot;
    public string ContainerId { get; set; } = string.Empty;
    public string ContainerPath { get; set; } = string.Empty;
    public string Status { get; set; } = BackupSetStatuses.Pending;
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset? LastBackupAtUtc { get; set; }
    public DateTimeOffset? LastSuccessfulBackupAtUtc { get; set; }
    public Guid? LastSuccessfulBackupRunId { get; set; }
    public List<BackupRun> Runs { get; set; } = new();
    public List<BackupFileManifestEntry> ManifestEntries { get; set; } = new();
}

/// <summary>
/// Historial incremental de una ejecución asociado a un BackupSet. BackupAttempt se conserva
/// como historial operativo y puede enlazarse opcionalmente con esta entidad.
/// </summary>
public sealed class BackupRun
{
    public Guid BackupRunId { get; set; }
    public Guid BackupSetId { get; set; }
    public BackupSet BackupSet { get; set; } = null!;
    public Guid? AttemptId { get; set; }
    public string RunType { get; set; } = BackupRunTypes.Full;
    public string Status { get; set; } = BackupRunStatuses.Pending;
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset? StartedAtUtc { get; set; }
    public DateTimeOffset? CompletedAtUtc { get; set; }
    public string StagingPath { get; set; } = string.Empty;
    public string ResultMessage { get; set; } = string.Empty;
    public long ScannedBytes { get; set; }
    public long ChangedBytes { get; set; }
    public long TransferredBytes { get; set; }
    public int ScannedFileCount { get; set; }
    public int ChangedFileCount { get; set; }
    public int ReusedFileCount { get; set; }
}

/// <summary>
/// Estado confirmado más reciente de un archivo de origen. Las eliminaciones son lógicas para
/// conservar versiones anteriores y permitir restauración posterior.
/// </summary>
public sealed class BackupFileManifestEntry
{
    public Guid ManifestEntryId { get; set; }
    public Guid BackupSetId { get; set; }
    public BackupSet BackupSet { get; set; } = null!;
    public string SourceKind { get; set; } = string.Empty;
    public string RelativePath { get; set; } = string.Empty;
    public long SizeBytes { get; set; }
    public DateTimeOffset LastWriteTimeUtc { get; set; }
    public string Sha256 { get; set; } = string.Empty;
    public string StoredPath { get; set; } = string.Empty;
    public int Attributes { get; set; }
    public Guid? LastSeenBackupRunId { get; set; }
    public bool DeletedFromSource { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }
    public DateTimeOffset? LastVerifiedAtUtc { get; set; }
    public List<BackupFileChunk> Chunks { get; set; } = new();
}

/// <summary>
/// Hashes de bloques de una versión de archivo grande. Se limita al mismo archivo y BackupSet;
/// no introduce deduplicación global entre usuarios.
/// </summary>
public sealed class BackupFileChunk
{
    public Guid ChunkId { get; set; }
    public Guid ManifestEntryId { get; set; }
    public BackupFileManifestEntry ManifestEntry { get; set; } = null!;
    public string ContentSha256 { get; set; } = string.Empty;
    public int ChunkIndex { get; set; }
    public long OffsetBytes { get; set; }
    public int LengthBytes { get; set; }
    public string Sha256 { get; set; } = string.Empty;
    public DateTimeOffset CreatedAtUtc { get; set; }
}

public static class BackupStorageProviders
{
    public const string LegacySnapshot = "LegacySnapshot";
    public const string Vhdx = "Vhdx";
}

public static class BackupSetStatuses
{
    public const string Pending = "Pending";
    public const string Valid = "Valid";
    public const string Failed = "Failed";
    public const string Interrupted = "Interrupted";
}

public static class BackupRunTypes
{
    public const string Full = "Full";
    public const string Incremental = "Incremental";
}

public static class BackupRunStatuses
{
    public const string Pending = "Pending";
    public const string Scanning = "Scanning";
    public const string Transferring = "Transferring";
    public const string Verifying = "Verifying";
    public const string Committing = "Committing";
    public const string Completed = "Completed";
    public const string Failed = "Failed";
    public const string Interrupted = "Interrupted";
}
