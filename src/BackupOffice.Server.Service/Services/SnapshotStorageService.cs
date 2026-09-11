using BackupOffice.Contracts;
using BackupOffice.Server.Service.Data;
using BackupOffice.Server.Service.Domain;
using Microsoft.EntityFrameworkCore;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace BackupOffice.Server.Service.Services;

public sealed class SnapshotStorageService(IConfiguration configuration)
{
    public const int ChunkSizeBytes = 8 * 1024 * 1024;

    private string StorageRoot => configuration["BackupOffice:StorageRoot"]
        ?? throw new InvalidOperationException("Falta BackupOffice:StorageRoot.");

    public async Task<BackupManifestResponse> PrepareManifestAsync(
        Device device,
        BackupAttempt attempt,
        BackupManifestRequest manifest,
        BackupDbContext database,
        CancellationToken cancellationToken)
    {
        EnsureStorageAvailable();
        if (attempt.Files.Count != 0 || await database.BackupFiles.AnyAsync(
                x => x.AttemptId == attempt.AttemptId,
                cancellationToken))
        {
            return await BuildResumeResponseAsync(attempt.AttemptId, database, cancellationToken);
        }

        var response = new BackupManifestResponse();
        foreach (var item in manifest.Files)
        {
            ValidateManifestItem(item);
            var file = new BackupFileRecord
            {
                FileId = Guid.NewGuid(),
                AttemptId = attempt.AttemptId,
                SourceKind = item.SourceKind,
                RelativePath = NormalizeRelativePath(item.RelativePath),
                SizeBytes = item.SizeBytes,
                LastWriteTimeUtc = item.LastWriteTimeUtc,
                Sha256 = item.Sha256.ToUpperInvariant()
            };

            file.DestinationPath = GetDestinationPath(device, attempt.Job, file);
            file.TemporaryPath = GetTemporaryPath(attempt.AttemptId, file.FileId);
            Directory.CreateDirectory(Path.GetDirectoryName(file.DestinationPath)!);

            var reusablePath = await FindReusableFileAsync(device.DeviceId, file, database, cancellationToken);
            if (reusablePath is not null && TryReuseFile(reusablePath, file.DestinationPath))
            {
                file.Status = "Complete";
                file.ReceivedBytes = file.SizeBytes;
                file.ReusedFromPreviousSnapshot = true;
                response.ReusedFileCount++;
            }
            else if (file.SizeBytes == 0)
            {
                File.WriteAllBytes(file.DestinationPath, Array.Empty<byte>());
                file.Status = "Complete";
            }
            else
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file.TemporaryPath)!);
                response.FilesToUpload.Add(ToInstruction(file));
            }

            database.BackupFiles.Add(file);
        }

        await database.SaveChangesAsync(cancellationToken);
        return response;
    }

    public async Task<BackupManifestResponse> BuildResumeResponseAsync(
        Guid attemptId,
        BackupDbContext database,
        CancellationToken cancellationToken)
    {
        var files = await database.BackupFiles
            .Where(x => x.AttemptId == attemptId)
            .OrderBy(x => x.SourceKind)
            .ThenBy(x => x.RelativePath)
            .ToListAsync(cancellationToken);
        return new BackupManifestResponse
        {
            ReusedFileCount = files.Count(x => x.ReusedFromPreviousSnapshot),
            FilesToUpload = files
                .Where(x => x.Status != "Complete")
                .Select(ToInstruction)
                .ToList()
        };
    }

    /// <summary>
    /// Prepara una versión incremental dentro del staging del BackupSet. Usa BackupFileRecord
    /// para conservar la reanudación de chunks ya probada por el protocolo v1.
    /// </summary>
    public async Task<BackupManifestResponse> PrepareIncrementalManifestAsync(
        BackupAttempt attempt,
        BackupManifestRequest manifest,
        IncrementalManifestComparison comparison,
        string stagingPath,
        BackupDbContext database,
        CancellationToken cancellationToken)
    {
        EnsureStorageAvailable();
        if (attempt.Files.Count != 0 || await database.BackupFiles.AnyAsync(
                file => file.AttemptId == attempt.AttemptId,
                cancellationToken))
        {
            return await BuildResumeResponseAsync(attempt.AttemptId, database, cancellationToken);
        }

        var response = new BackupManifestResponse();
        foreach (var change in comparison.Changes.Where(change => change.ChangeType != IncrementalFileChangeType.Deleted))
        {
            var item = change.Current
                ?? throw new InvalidOperationException("El cambio incremental no contiene el archivo actual.");
            ValidateManifestItem(item);
            var file = new BackupFileRecord
            {
                FileId = Guid.NewGuid(),
                AttemptId = attempt.AttemptId,
                SourceKind = item.SourceKind,
                RelativePath = NormalizeRelativePath(item.RelativePath),
                SizeBytes = item.SizeBytes,
                LastWriteTimeUtc = item.LastWriteTimeUtc,
                Sha256 = item.Sha256.ToUpperInvariant(),
                DestinationPath = GetIncrementalDestinationPath(stagingPath, item),
                TemporaryPath = GetTemporaryPath(attempt.AttemptId, Guid.NewGuid())
            };
            Directory.CreateDirectory(Path.GetDirectoryName(file.DestinationPath)!);

            if (change.ChangeType == IncrementalFileChangeType.Unchanged &&
                change.Previous is not null &&
                File.Exists(change.Previous.StoredPath) &&
                TryReuseFile(change.Previous.StoredPath, file.DestinationPath))
            {
                file.Status = "Complete";
                file.ReceivedBytes = file.SizeBytes;
                file.ReusedFromPreviousSnapshot = true;
                response.ReusedFileCount++;
            }
            else if (file.SizeBytes == 0)
            {
                File.WriteAllBytes(file.DestinationPath, Array.Empty<byte>());
                file.Status = "Complete";
            }
            else
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file.TemporaryPath)!);
                response.FilesToUpload.Add(ToInstruction(file));
            }

            database.BackupFiles.Add(file);
        }

        await database.SaveChangesAsync(cancellationToken);
        return response;
    }

    public static BackupFileManifestItem ToManifestItem(BackupFileRecord file)
    {
        return new BackupFileManifestItem
        {
            SourceKind = file.SourceKind,
            RelativePath = file.RelativePath,
            SizeBytes = file.SizeBytes,
            LastWriteTimeUtc = file.LastWriteTimeUtc,
            Sha256 = file.Sha256
        };
    }

    public FileUploadStatus GetStatus(BackupFileRecord file)
    {
        return new FileUploadStatus
        {
            FileId = file.FileId,
            NextChunkIndex = file.NextChunkIndex,
            ReceivedBytes = file.ReceivedBytes,
            IsComplete = file.Status == "Complete"
        };
    }

    public async Task<FileUploadStatus> AppendChunkAsync(
        BackupFileRecord file,
        int chunkIndex,
        Stream requestBody,
        long? contentLength,
        CancellationToken cancellationToken)
    {
        EnsureStorageAvailable();
        if (file.Status == "Complete" || chunkIndex < file.NextChunkIndex)
        {
            return GetStatus(file);
        }

        if (chunkIndex != file.NextChunkIndex)
        {
            throw new InvalidOperationException("Índice de fragmento fuera de secuencia.");
        }

        var remaining = file.SizeBytes - file.ReceivedBytes;
        var permitted = Math.Min(ChunkSizeBytes, remaining);
        if (contentLength.HasValue && contentLength.Value > permitted)
        {
            throw new InvalidOperationException("El fragmento supera el tamaño permitido.");
        }

        Directory.CreateDirectory(Path.GetDirectoryName(file.TemporaryPath)!);
        await using var target = new FileStream(
            file.TemporaryPath,
            FileMode.OpenOrCreate,
            FileAccess.Write,
            FileShare.None,
            1024 * 1024,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        target.Position = file.ReceivedBytes;

        var buffer = new byte[1024 * 1024];
        long written = 0;
        while (written < permitted)
        {
            var wanted = (int)Math.Min(buffer.Length, permitted - written);
            var read = await requestBody.ReadAsync(buffer.AsMemory(0, wanted), cancellationToken);
            if (read == 0)
            {
                break;
            }

            await target.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
            written += read;
        }

        if (written == 0 || (contentLength.HasValue && written != contentLength.Value))
        {
            throw new InvalidOperationException("El fragmento recibido está incompleto.");
        }

        file.ReceivedBytes += written;
        file.NextChunkIndex++;
        file.Status = "Uploading";
        return GetStatus(file);
    }

    public async Task CompleteFileAsync(BackupFileRecord file, CancellationToken cancellationToken)
    {
        if (file.Status == "Complete")
        {
            return;
        }

        if (file.ReceivedBytes != file.SizeBytes || !File.Exists(file.TemporaryPath))
        {
            throw new InvalidOperationException("El archivo todavía no se recibió completamente.");
        }

        string hash;
        await using (var stream = File.OpenRead(file.TemporaryPath))
        {
            hash = Convert.ToHexString(await SHA256.HashDataAsync(stream, cancellationToken));
        }

        if (!string.Equals(hash, file.Sha256, StringComparison.OrdinalIgnoreCase))
        {
            file.Status = "HashMismatch";
            throw new InvalidOperationException("La verificación SHA-256 no coincide.");
        }

        Directory.CreateDirectory(Path.GetDirectoryName(file.DestinationPath)!);
        File.Move(file.TemporaryPath, file.DestinationPath, true);
        File.SetLastWriteTimeUtc(file.DestinationPath, file.LastWriteTimeUtc.UtcDateTime);
        file.Status = "Complete";
    }

    private async Task<string?> FindReusableFileAsync(
        Guid deviceId,
        BackupFileRecord current,
        BackupDbContext database,
        CancellationToken cancellationToken)
    {
        var candidates = await database.BackupFiles
            .Where(x => x.Attempt.DeviceId == deviceId &&
                        x.SourceKind == current.SourceKind &&
                        x.RelativePath == current.RelativePath &&
                        x.SizeBytes == current.SizeBytes &&
                        x.Sha256 == current.Sha256 &&
                        x.Status == "Complete")
            .OrderByDescending(x => x.Attempt.CompletedAtUtc)
            .Select(x => x.DestinationPath)
            .Take(5)
            .ToListAsync(cancellationToken);
        return candidates.FirstOrDefault(File.Exists);
    }

    private string GetDestinationPath(Device device, BackupJob job, BackupFileRecord file)
    {
        var userFolder = SanitizeSegment(device.WindowsUser + "-" + device.MachineName);
        var root = Path.GetFullPath(Path.Combine(StorageRoot, "Snapshots", job.SnapshotDate, userFolder));
        var sourceFolder = file.SourceKind == BackupSourceKinds.Desktop ? "Escritorio" : "Outlook_PST";
        var destination = Path.GetFullPath(Path.Combine(root, sourceFolder, file.RelativePath));
        if (!destination.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("La ruta de destino no es válida.");
        }

        return destination;
    }

    private string GetTemporaryPath(Guid attemptId, Guid fileId)
    {
        return Path.Combine(StorageRoot, "_Temporary", attemptId.ToString("N"), fileId.ToString("N") + ".part");
    }

    private static string GetIncrementalDestinationPath(string stagingPath, BackupFileManifestItem item)
    {
        var root = Path.GetFullPath(stagingPath);
        var sourceFolder = item.SourceKind == BackupSourceKinds.Desktop ? "Escritorio" : "Outlook_PST";
        var destination = Path.GetFullPath(Path.Combine(root, sourceFolder, NormalizeRelativePath(item.RelativePath)));
        if (!destination.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("La ruta de destino incremental no es válida.");
        }

        return destination;
    }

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

    private static void ValidateManifestItem(BackupFileManifestItem item)
    {
        if (item.SourceKind != BackupSourceKinds.Desktop && item.SourceKind != BackupSourceKinds.OutlookPst)
        {
            throw new InvalidOperationException("Tipo de origen no soportado.");
        }

        if (item.SizeBytes < 0 || item.Sha256.Length != 64)
        {
            throw new InvalidOperationException("Metadatos del archivo inválidos.");
        }
    }

    private static string NormalizeRelativePath(string relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath) || Path.IsPathRooted(relativePath))
        {
            throw new InvalidOperationException("La ruta relativa no es válida.");
        }

        var normalized = relativePath.Replace(Path.AltDirectorySeparatorChar, Path.DirectorySeparatorChar);
        if (normalized.Split(Path.DirectorySeparatorChar).Any(x => x == ".."))
        {
            throw new InvalidOperationException("La ruta relativa contiene navegación no permitida.");
        }

        return normalized;
    }

    private static string SanitizeSegment(string value)
    {
        var invalid = Path.GetInvalidFileNameChars();
        return new string(value.Select(character => invalid.Contains(character) ? '_' : character).ToArray());
    }

    private static FileUploadInstruction ToInstruction(BackupFileRecord file)
    {
        return new FileUploadInstruction
        {
            FileId = file.FileId,
            SourceKind = file.SourceKind,
            RelativePath = file.RelativePath,
            ChunkSizeBytes = ChunkSizeBytes,
            NextChunkIndex = file.NextChunkIndex
        };
    }

    private static bool TryReuseFile(string existingPath, string destinationPath)
    {
        if (string.Equals(existingPath, destinationPath, StringComparison.OrdinalIgnoreCase))
        {
            return File.Exists(destinationPath);
        }

        if (File.Exists(destinationPath))
        {
            File.Delete(destinationPath);
        }

        return CreateHardLink(destinationPath, existingPath, IntPtr.Zero);
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateHardLink(
        string fileName,
        string existingFileName,
        IntPtr securityAttributes);
}

public sealed class FileUploadLock
{
    private readonly System.Collections.Concurrent.ConcurrentDictionary<Guid, SemaphoreSlim> locks = new();

    public SemaphoreSlim Get(Guid fileId)
    {
        return locks.GetOrAdd(fileId, _ => new SemaphoreSlim(1, 1));
    }

    public void Remove(Guid fileId)
    {
        if (locks.TryRemove(fileId, out var semaphore))
        {
            semaphore.Dispose();
        }
    }
}
