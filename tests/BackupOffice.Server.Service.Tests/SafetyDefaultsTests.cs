using BackupOffice.Server.Service.Domain;
using BackupOffice.Server.Service.Security;

namespace BackupOffice.Server.Service.Tests;

public sealed class SafetyDefaultsTests
{
    [Fact]
    public void NewScheduleKeepsAutomationAndShutdownDisabled()
    {
        var schedule = new BackupSchedule();

        Assert.False(schedule.IsEnabled);
        Assert.False(schedule.ShutdownAfterSuccess);
        Assert.True(schedule.LeaveOnAfterTwoFailures);
        Assert.InRange(schedule.MaxConcurrentDevices, 1, 32);
    }

    [Fact]
    public void AgentTokensAreUniqueAndOnlyTheirHashIsValidated()
    {
        var service = new AgentTokenService();
        var first = service.CreateToken();
        var second = service.CreateToken();
        var hash = service.HashToken(first);

        Assert.NotEqual(first, second);
        Assert.Equal(32, Convert.FromBase64String(first).Length);
        Assert.True(service.IsValid(first, hash));
        Assert.False(service.IsValid(second, hash));
        Assert.DoesNotContain(first, hash, StringComparison.Ordinal);
    }
}
