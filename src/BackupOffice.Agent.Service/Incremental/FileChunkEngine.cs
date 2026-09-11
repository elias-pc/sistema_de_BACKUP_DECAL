using BackupOffice.Contracts;
using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace BackupOffice.Agent.Service.Incremental
{
    /// <summary>
    /// Calcula hashes por bloque sin cargar archivos grandes completos en memoria. Está aislado
    /// del flujo v1 hasta que el protocolo incremental sea activado explícitamente.
    /// </summary>
    public sealed class FileChunkEngine
    {
        public async Task<IReadOnlyList<BackupChunkDescriptor>> CreateManifestAsync(
            string absolutePath,
            int chunkSizeBytes,
            CancellationToken cancellationToken)
        {
            if (chunkSizeBytes <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(chunkSizeBytes));
            }

            var chunks = new List<BackupChunkDescriptor>();
            var buffer = new byte[chunkSizeBytes];
            using (var stream = new FileStream(
                absolutePath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                chunkSizeBytes,
                FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                var index = 0;
                long offset = 0;
                while (true)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var read = await stream.ReadAsync(buffer, 0, buffer.Length, cancellationToken).ConfigureAwait(false);
                    if (read == 0)
                    {
                        break;
                    }

                    using (var sha256 = SHA256.Create())
                    {
                        chunks.Add(new BackupChunkDescriptor
                        {
                            ChunkIndex = index++,
                            OffsetBytes = offset,
                            LengthBytes = read,
                            Sha256 = BitConverter.ToString(sha256.ComputeHash(buffer, 0, read)).Replace("-", string.Empty)
                        });
                    }

                    offset += read;
                }
            }

            return chunks;
        }
    }
}
