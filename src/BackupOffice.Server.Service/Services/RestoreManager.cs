using System.Security.Cryptography;

namespace BackupOffice.Server.Service.Services;

/// <summary>
/// Restaura un archivo confirmado mediante streams. El archivo de destino se publica solo si el
/// hash esperado coincide; una restauración fallida no sobrescribe el destino solicitado.
/// </summary>
public sealed class RestoreManager
{
    public async Task RestoreFileAsync(
        string sourcePath,
        string destinationPath,
        string expectedSha256,
        CancellationToken cancellationToken)
    {
        if (!File.Exists(sourcePath))
        {
            throw new FileNotFoundException("No se encontró la versión solicitada para restaurar.", sourcePath);
        }

        if (expectedSha256.Length != 64 || !expectedSha256.All(Uri.IsHexDigit))
        {
            throw new InvalidOperationException("El hash esperado para la restauración no es válido.");
        }

        var destinationDirectory = Path.GetDirectoryName(destinationPath);
        if (string.IsNullOrWhiteSpace(destinationDirectory))
        {
            throw new InvalidOperationException("La ruta de restauración no es válida.");
        }

        Directory.CreateDirectory(destinationDirectory);
        var stagingPath = destinationPath + ".restore-" + Guid.NewGuid().ToString("N") + ".part";
        try
        {
            await using (var source = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.Read, 1024 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan))
            await using (var staging = new FileStream(stagingPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1024 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                await source.CopyToAsync(staging, 1024 * 1024, cancellationToken);
                await staging.FlushAsync(cancellationToken);
            }

            string actualSha256;
            await using (var staging = File.OpenRead(stagingPath))
            {
                actualSha256 = Convert.ToHexString(await SHA256.HashDataAsync(staging, cancellationToken));
            }

            if (!string.Equals(actualSha256, expectedSha256, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("La verificación SHA-256 de la restauración no coincide.");
            }

            File.Move(stagingPath, destinationPath, true);
        }
        catch
        {
            if (File.Exists(stagingPath))
            {
                File.Delete(stagingPath);
            }

            throw;
        }
    }
}
