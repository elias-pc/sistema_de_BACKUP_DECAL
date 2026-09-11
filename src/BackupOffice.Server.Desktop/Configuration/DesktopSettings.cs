using System.IO;
using System.Text.Json;

namespace BackupOffice.Server.Desktop.Configuration;

public sealed class DesktopSettings
{
    public string ServerBaseUrl { get; set; } = $"https://{Environment.MachineName}:7443";

    public static string SettingsPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
        "BackupOffice",
        "Desktop",
        "desktop.json");

    public static DesktopSettings Load()
    {
        if (!File.Exists(SettingsPath))
        {
            return new DesktopSettings();
        }

        return JsonSerializer.Deserialize<DesktopSettings>(File.ReadAllText(SettingsPath))
            ?? new DesktopSettings();
    }

    public void Save()
    {
        var directory = Path.GetDirectoryName(SettingsPath)
            ?? throw new InvalidOperationException("No se pudo determinar la carpeta de configuración.");
        Directory.CreateDirectory(directory);
        File.WriteAllText(
            SettingsPath,
            JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
    }
}
