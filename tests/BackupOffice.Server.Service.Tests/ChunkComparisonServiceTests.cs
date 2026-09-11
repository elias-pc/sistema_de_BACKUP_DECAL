using BackupOffice.Contracts;
using BackupOffice.Server.Service.Domain;
using BackupOffice.Server.Service.Services;

namespace BackupOffice.Server.Service.Tests;

public sealed class ChunkComparisonServiceTests
{
    [Fact]
    public void OnlyModifiedPstChunkIsSelectedForTransfer()
    {
        var service = new ChunkComparisonService();
        var previous = new[]
        {
            StoredChunk(0, 0, 'A'),
            StoredChunk(1, 4 * 1024 * 1024, 'B'),
            StoredChunk(2, 8 * 1024 * 1024, 'C'),
            StoredChunk(3, 12 * 1024 * 1024, 'D')
        };
        var current = new[]
        {
            Chunk(0, 0, 'A'),
            Chunk(1, 4 * 1024 * 1024, 'B'),
            Chunk(2, 8 * 1024 * 1024, 'E'),
            Chunk(3, 12 * 1024 * 1024, 'D')
        };

        var changed = service.GetChangedChunks(previous, current);

        Assert.Single(changed);
        Assert.Equal(2, changed[0].ChunkIndex);
    }

    private static BackupFileChunk StoredChunk(int index, long offset, char hashCharacter)
    {
        return new BackupFileChunk
        {
            ChunkId = Guid.NewGuid(),
            ChunkIndex = index,
            OffsetBytes = offset,
            LengthBytes = 4 * 1024 * 1024,
            Sha256 = new string(hashCharacter, 64)
        };
    }

    private static BackupChunkDescriptor Chunk(int index, long offset, char hashCharacter)
    {
        return new BackupChunkDescriptor
        {
            ChunkIndex = index,
            OffsetBytes = offset,
            LengthBytes = 4 * 1024 * 1024,
            Sha256 = new string(hashCharacter, 64)
        };
    }
}
