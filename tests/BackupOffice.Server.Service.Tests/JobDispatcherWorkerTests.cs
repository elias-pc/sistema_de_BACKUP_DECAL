using BackupOffice.Contracts;
using BackupOffice.Server.Service.Data;
using BackupOffice.Server.Service.Domain;
using BackupOffice.Server.Service.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace BackupOffice.Server.Service.Tests;

public sealed class JobDispatcherWorkerTests
{
    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 1)]
    public async Task ShutdownIsQueuedOnlyAfterConfirmedSuccessAndWhenEnabled(
        bool shutdownEnabled,
        int expectedCommands)
    {
        await using var host = await WorkerTestHost.CreateAsync();
        await SeedAttemptAsync(host, shutdownEnabled, "Succeeded", attemptNumber: 1);

        await CreateDispatcher(host).DispatchOnceAsync(CancellationToken.None);

        var result = await host.WithDatabaseAsync(async database => new
        {
            ShutdownCommands = await database.AgentCommands.CountAsync(
                command => command.CommandType == AgentCommandTypes.Shutdown),
            Flag = await database.BackupAttempts.Select(attempt => attempt.ShutdownCommandQueued).SingleAsync()
        });
        Assert.Equal(expectedCommands, result.ShutdownCommands);
        Assert.Equal(shutdownEnabled, result.Flag);
    }

    [Fact]
    public async Task FailedAttemptNeverQueuesShutdown()
    {
        await using var host = await WorkerTestHost.CreateAsync();
        await SeedAttemptAsync(host, shutdownEnabled: true, status: "Failed", attemptNumber: 2);

        await CreateDispatcher(host).DispatchOnceAsync(CancellationToken.None);

        var shutdowns = await host.WithDatabaseAsync(database => database.AgentCommands.CountAsync(
            command => command.CommandType == AgentCommandTypes.Shutdown));
        Assert.Equal(0, shutdowns);
    }

    [Fact]
    public async Task FirstFailureCreatesExactlyOneDelayedSecondAttempt()
    {
        await using var host = await WorkerTestHost.CreateAsync();
        var completedAt = DateTimeOffset.UtcNow.AddMinutes(-2);
        await SeedAttemptAsync(
            host,
            shutdownEnabled: false,
            status: "Failed",
            attemptNumber: 1,
            completedAt: completedAt,
            cutoffUtc: DateTimeOffset.UtcNow.AddHours(2));

        var dispatcher = CreateDispatcher(host);
        await dispatcher.DispatchOnceAsync(CancellationToken.None);
        await dispatcher.DispatchOnceAsync(CancellationToken.None);

        var attempts = await host.WithDatabaseAsync(database => database.BackupAttempts
            .AsNoTracking()
            .OrderBy(attempt => attempt.AttemptNumber)
            .ToListAsync());
        Assert.Equal(2, attempts.Count);
        Assert.Equal(2, attempts[1].AttemptNumber);
        Assert.Equal("Pending", attempts[1].Status);
        Assert.Equal(completedAt.AddMinutes(30), attempts[1].NotBeforeUtc, TimeSpan.FromSeconds(1));
    }

    private static JobDispatcherWorker CreateDispatcher(WorkerTestHost host)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["BackupOffice:OfflineAfterSeconds"] = "90"
            })
            .Build();
        return new JobDispatcherWorker(
            host.Services.GetRequiredService<IServiceScopeFactory>(),
            configuration,
            NullLogger<JobDispatcherWorker>.Instance);
    }

    private static Task<int> SeedAttemptAsync(
        WorkerTestHost host,
        bool shutdownEnabled,
        string status,
        int attemptNumber,
        DateTimeOffset? completedAt = null,
        DateTimeOffset? cutoffUtc = null)
    {
        return host.WithDatabaseAsync(async database =>
        {
            var device = new Device
            {
                DeviceId = Guid.NewGuid(),
                MachineName = "PILOT-PC",
                DisplayName = "Pilot",
                WindowsUser = "pilot-user",
                IsActive = true,
                LastHeartbeatUtc = DateTimeOffset.UtcNow,
                TokenHash = "test"
            };
            var job = new BackupJob
            {
                JobId = Guid.NewGuid(),
                SnapshotDate = "2026-08-26",
                Status = "Pending",
                CreatedAtUtc = DateTimeOffset.UtcNow
            };
            var attempt = new BackupAttempt
            {
                AttemptId = Guid.NewGuid(),
                Job = job,
                Device = device,
                AttemptNumber = attemptNumber,
                Status = status,
                NotBeforeUtc = DateTimeOffset.UtcNow.AddHours(-1),
                CutoffUtc = cutoffUtc ?? DateTimeOffset.UtcNow.AddHours(1),
                CompletedAtUtc = completedAt ?? (status is "Succeeded" or "Failed"
                    ? DateTimeOffset.UtcNow
                    : null),
                ResultMessage = status
            };
            database.AddRange(
                new BackupSchedule
                {
                    ScheduleId = Guid.NewGuid(),
                    ShutdownAfterSuccess = shutdownEnabled,
                    RetryDelayMinutes = 30,
                    MaxConcurrentDevices = 2
                },
                device,
                job,
                attempt);
            return await database.SaveChangesAsync();
        });
    }
}
