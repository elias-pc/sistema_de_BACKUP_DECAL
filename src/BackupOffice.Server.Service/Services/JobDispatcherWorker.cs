using BackupOffice.Contracts;
using BackupOffice.Server.Service.Data;
using BackupOffice.Server.Service.Domain;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;

namespace BackupOffice.Server.Service.Services;

public sealed class JobDispatcherWorker(
    IServiceScopeFactory scopeFactory,
    IConfiguration configuration,
    ILogger<JobDispatcherWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await DispatchOnceAsync(stoppingToken);
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "Falló el coordinador de intentos.");
            }

            await Task.Delay(TimeSpan.FromSeconds(15), stoppingToken);
        }
    }

    internal async Task DispatchOnceAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<BackupDbContext>();
        var schedule = await database.BackupSchedules.SingleAsync(cancellationToken);
        var now = DateTimeOffset.UtcNow;

        await ExpireAttemptsAsync(database, now, cancellationToken);
        await CreateRetriesAsync(database, schedule, now, cancellationToken);
        await QueueShutdownsAsync(database, schedule, now, cancellationToken);

        var activeCount = await database.BackupAttempts.CountAsync(
            x => x.Status == "Queued" || x.Status == "Running",
            cancellationToken);
        var available = Math.Max(0, schedule.MaxConcurrentDevices - activeCount);
        if (available > 0)
        {
            var onlineSince = now.AddSeconds(-configuration.GetValue("BackupOffice:OfflineAfterSeconds", 90));
            var pending = await database.BackupAttempts
                .Include(x => x.Job)
                .Include(x => x.Device)
                .Where(x => x.Status == "Pending" &&
                            x.NotBeforeUtc <= now &&
                            x.CutoffUtc > now &&
                            x.Device.IsActive &&
                            x.Device.LastHeartbeatUtc >= onlineSince)
                .OrderBy(x => x.NotBeforeUtc)
                .Take(available)
                .ToListAsync(cancellationToken);

            foreach (var attempt in pending)
            {
                var payload = new StartBackupCommandPayload
                {
                    JobId = attempt.JobId,
                    AttemptId = attempt.AttemptId,
                    SnapshotDate = attempt.Job.SnapshotDate,
                    AttemptNumber = attempt.AttemptNumber
                };
                database.AgentCommands.Add(new AgentCommand
                {
                    CommandId = Guid.NewGuid(),
                    DeviceId = attempt.DeviceId,
                    AttemptId = attempt.AttemptId,
                    CommandType = AgentCommandTypes.StartBackup,
                    PayloadJson = JsonSerializer.Serialize(payload),
                    CreatedAtUtc = now
                });
                attempt.Status = "Queued";
            }
        }

        await UpdateJobsAsync(database, now, cancellationToken);
        await database.SaveChangesAsync(cancellationToken);
    }

    private static async Task ExpireAttemptsAsync(
        BackupDbContext database,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var expired = await database.BackupAttempts
            .Where(x => (x.Status == "Pending" || x.Status == "Queued" || x.Status == "Running") &&
                        x.CutoffUtc <= now)
            .ToListAsync(cancellationToken);
        foreach (var attempt in expired)
        {
            attempt.Status = "Failed";
            attempt.CompletedAtUtc = now;
            attempt.ResultMessage = "Se alcanzó la hora límite del respaldo.";
        }
    }

    private static async Task CreateRetriesAsync(
        BackupDbContext database,
        BackupSchedule schedule,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var firstFailures = await database.BackupAttempts
            .Where(x => x.AttemptNumber == 1 && x.Status == "Failed")
            .ToListAsync(cancellationToken);
        foreach (var failed in firstFailures)
        {
            var retryExists = await database.BackupAttempts.AnyAsync(
                x => x.JobId == failed.JobId && x.DeviceId == failed.DeviceId && x.AttemptNumber == 2,
                cancellationToken);
            if (!retryExists && failed.CutoffUtc > now.AddMinutes(schedule.RetryDelayMinutes))
            {
                database.BackupAttempts.Add(new BackupAttempt
                {
                    AttemptId = Guid.NewGuid(),
                    JobId = failed.JobId,
                    DeviceId = failed.DeviceId,
                    AttemptNumber = 2,
                    Status = "Pending",
                    NotBeforeUtc = (failed.CompletedAtUtc ?? now).AddMinutes(schedule.RetryDelayMinutes),
                    CutoffUtc = failed.CutoffUtc
                });
            }
        }
    }

    private static async Task QueueShutdownsAsync(
        BackupDbContext database,
        BackupSchedule schedule,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        if (!schedule.ShutdownAfterSuccess)
        {
            return;
        }

        var successful = await database.BackupAttempts
            .Where(x => x.Status == "Succeeded" && !x.ShutdownCommandQueued)
            .ToListAsync(cancellationToken);
        foreach (var attempt in successful)
        {
            database.AgentCommands.Add(new AgentCommand
            {
                CommandId = Guid.NewGuid(),
                DeviceId = attempt.DeviceId,
                AttemptId = attempt.AttemptId,
                CommandType = AgentCommandTypes.Shutdown,
                CreatedAtUtc = now
            });
            attempt.ShutdownCommandQueued = true;
        }
    }

    private static async Task UpdateJobsAsync(
        BackupDbContext database,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var jobs = await database.BackupJobs
            .Include(x => x.Attempts)
            .Where(x => x.Status == "Pending" || x.Status == "Running")
            .ToListAsync(cancellationToken);
        foreach (var job in jobs)
        {
            var groups = job.Attempts.GroupBy(x => x.DeviceId).ToList();
            var hasActive = job.Attempts.Any(x => x.Status is "Pending" or "Queued" or "Running");
            var allDevicesSucceeded = groups.Count > 0 && groups.All(group => group.Any(x => x.Status == "Succeeded"));
            var allDevicesFinal = groups.Count > 0 && groups.All(group =>
                group.Any(x => x.Status == "Succeeded") ||
                group.Any(x => x.AttemptNumber == 2 && x.Status == "Failed") ||
                group.All(x => x.CutoffUtc <= now));

            job.Status = hasActive ? "Running" : job.Status;
            if (!hasActive && allDevicesSucceeded)
            {
                job.Status = "Succeeded";
                job.CompletedAtUtc = now;
            }
            else if (!hasActive && allDevicesFinal)
            {
                job.Status = "CompletedWithErrors";
                job.CompletedAtUtc = now;
                foreach (var failedGroup in groups.Where(group => group.All(x => x.Status != "Succeeded")))
                {
                    var lastAttempt = failedGroup.OrderByDescending(x => x.AttemptNumber).First();
                    var alertExists = await database.Alerts.AnyAsync(
                        x => x.JobId == job.JobId && x.DeviceId == failedGroup.Key,
                        cancellationToken);
                    if (!alertExists)
                    {
                        database.Alerts.Add(new Alert
                        {
                            AlertId = Guid.NewGuid(),
                            JobId = job.JobId,
                            DeviceId = failedGroup.Key,
                            Severity = "Critical",
                            Title = "Respaldo fallido después de dos intentos",
                            Message = lastAttempt.ResultMessage,
                            CreatedAtUtc = now
                        });
                    }
                }
            }
        }
    }
}
