namespace BackupOffice.Server.Service.Tests;

public sealed class PowerShellPackagingCompatibilityTests
{
    [Fact]
    public void InstallationScriptsAvoidPowerShell5OnlySyntax()
    {
        var root = FindProjectRoot();
        var scripts = new[]
        {
            "Install-Server.ps1",
            "Install-Agent.ps1",
            "Uninstall-Server.ps1",
            "Uninstall-Agent.ps1",
            "Test-Agent.ps1"
        };

        foreach (var script in scripts)
        {
            var content = File.ReadAllText(Path.Combine(root, "packaging", script));
            Assert.DoesNotContain("::new(", content, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Get-ItemPropertyValue", content, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void ServerPackageIncludesAReadOnlyPrerequisiteCheck()
    {
        var root = FindProjectRoot();
        var prerequisite = File.ReadAllText(Path.Combine(root, "packaging", "Test-ServerPrerequisites.ps1"));
        var installer = File.ReadAllText(Path.Combine(root, "packaging", "Install-Server.ps1"));
        var build = File.ReadAllText(Path.Combine(root, "build", "Build.ps1"));

        Assert.Contains("PowerShell 4.0 o superior", prerequisite, StringComparison.Ordinal);
        Assert.Contains("Visual C++ 2015-2019", prerequisite, StringComparison.Ordinal);
        Assert.Contains("Universal C Runtime para Server 2012 R2", prerequisite, StringComparison.Ordinal);
        Assert.Contains("KB2999226", prerequisite, StringComparison.Ordinal);
        Assert.Contains("Puerto TCP 7443 disponible", prerequisite, StringComparison.Ordinal);
        Assert.Contains("Test-ServerPrerequisites.ps1", installer, StringComparison.Ordinal);
        Assert.Contains("Test-ServerPrerequisites.ps1", build, StringComparison.Ordinal);
        var serverTest = File.ReadAllText(Path.Combine(root, "packaging", "Test-Server.ps1"));
        Assert.Contains("netstat.exe", serverTest, StringComparison.Ordinal);
        Assert.DoesNotContain("-FriendlyName", installer, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("-Subject", installer, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Parameters.ContainsKey(\"NotAfter\")", installer, StringComparison.Ordinal);
        Assert.Contains("X509NameType]::SimpleName", installer, StringComparison.Ordinal);
        Assert.Contains("$settings.Kestrel.Endpoints.Https.Certificate.Subject = $certificateSubjectName", installer, StringComparison.Ordinal);
        var agentInstaller = File.ReadAllText(Path.Combine(root, "packaging", "Install-Agent.ps1"));
        var agentTest = File.ReadAllText(Path.Combine(root, "packaging", "Test-Agent.ps1"));
        Assert.Contains("function Invoke-DirectHealthRequest", agentInstaller, StringComparison.Ordinal);
        Assert.Contains("Get-Command curl.exe", agentInstaller, StringComparison.Ordinal);
        Assert.Contains("--ipv4 --noproxy", agentInstaller, StringComparison.Ordinal);
        Assert.Contains("ServerCertificateThumbprint", agentInstaller, StringComparison.Ordinal);
        Assert.Contains("function Invoke-DirectHealthRequest", agentTest, StringComparison.Ordinal);
        Assert.Contains("--ipv4 --noproxy", agentTest, StringComparison.Ordinal);

        var httpClient = File.ReadAllText(Path.Combine(root, "src", "BackupOffice.Agent.Service", "Infrastructure", "JsonHttpClient.cs"));
        var agentSettings = File.ReadAllText(Path.Combine(root, "src", "BackupOffice.Agent.Service", "Configuration", "AgentSettings.cs"));
        Assert.Contains("UseProxy = false", httpClient, StringComparison.Ordinal);
        Assert.Contains("AddressFamily.InterNetwork", httpClient, StringComparison.Ordinal);
        Assert.Contains("ServerCertificateCustomValidationCallback", httpClient, StringComparison.Ordinal);
        Assert.Contains("ServerCertificateThumbprint", agentSettings, StringComparison.Ordinal);
        Assert.Contains("bytes[0] == 0xEF", agentSettings, StringComparison.Ordinal);
        Assert.Contains("UTF8Encoding($false)", agentInstaller, StringComparison.Ordinal);
    }

    private static string FindProjectRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "BackupOffice.sln")))
            {
                return directory.FullName;
            }
        }

        throw new DirectoryNotFoundException("No se encontró la raíz del proyecto BackupOffice.");
    }
}
