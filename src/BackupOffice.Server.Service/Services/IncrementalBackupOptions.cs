namespace BackupOffice.Server.Service.Services;

/// <summary>
/// Valores seguros por defecto para la evolución incremental. Todas las capacidades de cambio
/// de formato quedan deshabilitadas hasta ser validadas en un entorno de prueba.
/// </summary>
public sealed class IncrementalBackupOptions
{
    public const string SectionName = "BackupOffice:Incremental";

    public bool EnableIncrementalBackup { get; set; }
    public bool EnableVhdxStorage { get; set; }
    public bool EnableChunking { get; set; }
    public bool EnableVssSnapshots { get; set; }
    public bool IntegrityCheckEnabled { get; set; } = true;
    public int ChunkSizeBytes { get; set; } = 4 * 1024 * 1024;
    public long ChunkingThresholdBytes { get; set; } = 100L * 1024 * 1024;
    public string StorageProvider { get; set; } = Domain.BackupStorageProviders.LegacySnapshot;
}
