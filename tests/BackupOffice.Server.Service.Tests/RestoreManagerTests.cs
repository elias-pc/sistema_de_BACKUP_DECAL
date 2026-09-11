using BackupOffice.Server.Service.Services;
using System.Security.Cryptography;
using System.Text;

namespace BackupOffice.Server.Service.Tests;

public sealed class RestoreManagerTests
{
    [Fact]
    public async Task RestoreCopiesConfirmedVersionAndVerifiesSha256()
    {
        using var temporary = new TemporaryDirectory();
        var source = Path.Combine(temporary.Path, "versiones", "ventas.xlsx");
        var destination = Path.Combine(temporary.Path, "restaurado", "ventas.xlsx");
        Directory.CreateDirectory(Path.GetDirectoryName(source)!);
        var content = Encoding.UTF8.GetBytes("contenido de una versión anterior");
        await File.WriteAllBytesAsync(source, content);

        await new RestoreManager().RestoreFileAsync(
            source,
            destination,
            Convert.ToHexString(SHA256.HashData(content)),
            CancellationToken.None);

        Assert.Equal(content, await File.ReadAllBytesAsync(destination));
    }

    [Fact]
    public async Task RestoreWithIncorrectHashDoesNotPublishDestination()
    {
        using var temporary = new TemporaryDirectory();
        var source = Path.Combine(temporary.Path, "version.txt");
        var destination = Path.Combine(temporary.Path, "restored.txt");
        await File.WriteAllTextAsync(source, "original");

        await Assert.ThrowsAsync<InvalidOperationException>(() => new RestoreManager().RestoreFileAsync(
            source,
            destination,
            new string('0', 64),
            CancellationToken.None));

        Assert.False(File.Exists(destination));
    }
}
