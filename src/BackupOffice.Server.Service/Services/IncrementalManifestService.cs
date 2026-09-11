using BackupOffice.Contracts;
using BackupOffice.Server.Service.Domain;

namespace BackupOffice.Server.Service.Services;

public sealed class IncrementalManifestService
{
    public IncrementalManifestComparison Compare(
        IEnumerable<BackupFileManifestEntry> confirmedEntries,
        IEnumerable<BackupFileManifestItem> currentFiles)
    {
        var previousByKey = confirmedEntries
            .Where(entry => !entry.DeletedFromSource)
            .ToDictionary(
                entry => GetKey(entry.SourceKind, entry.RelativePath),
                StringComparer.OrdinalIgnoreCase);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var changes = new List<IncrementalManifestChange>();

        foreach (var current in currentFiles)
        {
            var normalizedPath = NormalizeRelativePath(current.RelativePath);
            var key = GetKey(current.SourceKind, normalizedPath);
            if (!seen.Add(key))
            {
                throw new InvalidOperationException("El manifiesto contiene un archivo duplicado: " + normalizedPath + ".");
            }

            previousByKey.TryGetValue(key, out var previous);
            var changeType = previous is null
                ? IncrementalFileChangeType.New
                : IsUnchanged(previous, current)
                    ? IncrementalFileChangeType.Unchanged
                    : IncrementalFileChangeType.Modified;
            changes.Add(new IncrementalManifestChange(changeType, current, previous));
        }

        foreach (var previous in previousByKey.Values.Where(entry => !seen.Contains(GetKey(entry.SourceKind, entry.RelativePath))))
        {
            changes.Add(new IncrementalManifestChange(IncrementalFileChangeType.Deleted, null, previous));
        }

        return new IncrementalManifestComparison(changes);
    }

    public string DetermineRunType(BackupSet? backupSet)
    {
        return backupSet?.LastSuccessfulBackupRunId is null
            ? BackupRunTypes.Full
            : BackupRunTypes.Incremental;
    }

    private static bool IsUnchanged(BackupFileManifestEntry previous, BackupFileManifestItem current)
    {
        if (previous.SizeBytes == current.SizeBytes && previous.LastWriteTimeUtc.UtcTicks == current.LastWriteTimeUtc.UtcTicks)
        {
            return true;
        }

        return IsSha256(previous.Sha256) &&
               IsSha256(current.Sha256) &&
               string.Equals(previous.Sha256, current.Sha256, StringComparison.OrdinalIgnoreCase);
    }

    private static string GetKey(string sourceKind, string relativePath)
    {
        if (string.IsNullOrWhiteSpace(sourceKind))
        {
            throw new InvalidOperationException("El tipo de origen es obligatorio.");
        }

        return sourceKind.Trim() + "|" + NormalizeRelativePath(relativePath);
    }

    private static bool IsSha256(string value)
    {
        return value.Length == 64 && value.All(Uri.IsHexDigit);
    }

    private static string NormalizeRelativePath(string relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath) || Path.IsPathRooted(relativePath))
        {
            throw new InvalidOperationException("La ruta relativa no es válida.");
        }

        var normalized = relativePath.Replace(Path.AltDirectorySeparatorChar, Path.DirectorySeparatorChar);
        if (normalized.Split(Path.DirectorySeparatorChar).Any(segment => segment == ".."))
        {
            throw new InvalidOperationException("La ruta relativa contiene navegación no permitida.");
        }

        return normalized;
    }
}

public enum IncrementalFileChangeType
{
    Unchanged,
    New,
    Modified,
    Deleted
}

public sealed class IncrementalManifestChange
{
    public IncrementalManifestChange(
        IncrementalFileChangeType changeType,
        BackupFileManifestItem? current,
        BackupFileManifestEntry? previous)
    {
        ChangeType = changeType;
        Current = current;
        Previous = previous;
    }

    public IncrementalFileChangeType ChangeType { get; }
    public BackupFileManifestItem? Current { get; }
    public BackupFileManifestEntry? Previous { get; }
}

public sealed class IncrementalManifestComparison
{
    public IncrementalManifestComparison(IReadOnlyList<IncrementalManifestChange> changes)
    {
        Changes = changes;
    }

    public IReadOnlyList<IncrementalManifestChange> Changes { get; }
    public int UnchangedCount => Changes.Count(change => change.ChangeType == IncrementalFileChangeType.Unchanged);
    public int NewCount => Changes.Count(change => change.ChangeType == IncrementalFileChangeType.New);
    public int ModifiedCount => Changes.Count(change => change.ChangeType == IncrementalFileChangeType.Modified);
    public int DeletedCount => Changes.Count(change => change.ChangeType == IncrementalFileChangeType.Deleted);
    public long ChangedBytes => Changes
        .Where(change => change.ChangeType is IncrementalFileChangeType.New or IncrementalFileChangeType.Modified)
        .Sum(change => change.Current?.SizeBytes ?? 0);
}
