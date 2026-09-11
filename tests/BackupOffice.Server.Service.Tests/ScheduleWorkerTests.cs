using BackupOffice.Contracts;
using BackupOffice.Server.Service.Domain;
using BackupOffice.Server.Service.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace BackupOffice.Server.Service.Tests;

public sealed class ScheduleWorkerTests
{
    [Fact]
    public async Task DisabledScheduleCreatesNoJobsOrCommands()
    {
        await using var host = await WorkerTestHost.CreateAsync();
        await SeedScheduleAndDevicesAsync(host, enabled: false, activeDevices: 4, inactiveDevices: 1);

        await CreateWorker(host).EvaluateOnceAsync(CancellationToken.None);

        var counts = await host.WithDatabaseAsync(async database => new
        {
            Jobs = await database.BackupJobs.CountAsync(),
            Commands = await database.AgentCommands.CountAsync()
        });
        Assert.Equal(0, counts.Jobs);
        Assert.Equal(0, counts.Commands);
    }

    [Fact]
    public async Task EnabledScheduleCreatesOneAttemptPerActiveDeviceWithoutFixedLimit()
    {
        await using var host = await WorkerTestHost.CreateAsync();
        await SeedScheduleAndDevicesAsync(host, enabled: true, activeDevices: 12, inactiveDevices: 3);

        await CreateWorker(host).EvaluateOnceAsync(CancellationToken.None);

        var result = await host.WithDatabaseAsync(async database => new
        {
            Jobs = await database.BackupJobs.CountAsync(),
            Attempts = await database.BackupAttempts.CountAsync(),
            Reminders = await database.AgentCommands.CountAsync(
                command => command.CommandType == AgentCommandTypes.ShowReminder)
        });
        Assert.Equal(1, result.Jobs);
        Assert.Equal(12, result.Attempts);
        Assert.Equal(12, result.Reminders);
    }

    private static ScheduleWorker CreateWorker(WorkerTestHost host)
    {
        return new ScheduleWorker(
            host.Services.GetRequiredService<IServiceScopeFactory>(),
            NullLogger<ScheduleWorker>.Instance);
    }

    private static Task<int> SeedScheduleAndDevicesAsync(
        WorkerTestHost host,
        bool enabled,
        int activeDevices,
        int inactiveDevices)
    {
        return host.WithDatabaseAsync(async database =>
        {
            var now = DateTimeOffset.Now;
            database.BackupSchedules.Add(new BackupSchedule
            {
                ScheduleId = Guid.NewGuid(),
                IsEnabled = enabled,
                DayOfWeek = (int)now.DayOfWeek,
                ReminderMinutes = 0,
                StartMinutes = 0,
                CutoffMinutes = 23 * 60 + 59
            });
            for (var index = 0; index < activeDevices + inactiveDevices; index++)
            {
                database.Devices.Add(new Device
                {
                    DeviceId = Guid.NewGuid(),
                    MachineName = $"PC-{index:00}",
                    DisplayName = $"PC {index:00}",
                    WindowsUser = $"user-{index:00}",
                    TokenHash = "test",
                    IsActive = index < activeDevices
                });
            }

            return await database.SaveChangesAsync();
        });
    }
}
