using BackupOffice.Contracts;
using BackupOffice.Server.Service.Domain;

namespace BackupOffice.Server.Service.Services;

/// <summary>
/// Compara los bloques de un archivo grande únicamente contra su versión anterior dentro del
/// mismo BackupSet. No hace deduplicación global entre usuarios o archivos.
/// </summary>
public sealed class ChunkComparisonService
{
    public IReadOnlyList<BackupChunkDescriptor> GetChangedChunks(
        IEnumerable<BackupFileChunk> previousChunks,
        IEnumerable<BackupChunkDescriptor> currentChunks)
    {
        var previousByIndex = previousChunks.ToDictionary(chunk => chunk.ChunkIndex);
        var changed = new List<BackupChunkDescriptor>();
        foreach (var current in currentChunks.OrderBy(chunk => chunk.ChunkIndex))
        {
            if (!previousByIndex.TryGetValue(current.ChunkIndex, out var previous) ||
                previous.OffsetBytes != current.OffsetBytes ||
                previous.LengthBytes != current.LengthBytes ||
                !string.Equals(previous.Sha256, current.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                changed.Add(current);
            }
        }

        return changed;
    }
}
