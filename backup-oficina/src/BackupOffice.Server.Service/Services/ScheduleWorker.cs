using BackupOffice.Server.Service.Data;
using BackupOffice.Server.Service.Domain;
using BackupOffice.Contracts;
using Microsoft.EntityFrameworkCore;

namespace BackupOffice.Server.Service.Services;

public sealed class ScheduleWorker(
    IServiceScopeFactory scopeFactory,
    ILogger<ScheduleWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await EvaluateScheduleAsync(stoppingToken);
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "No se pudo evaluar la programación de respaldos.");
            }

            await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken);
        }
    }

    private async Task EvaluateScheduleAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<BackupDbContext>();
        var schedule = await database.BackupSchedules.SingleAsync(cancellationToken);
        if (!schedule.IsEnabled)
        {
            return;
        }

        var localNow = DateTimeOffset.Now;
        var currentMinutes = localNow.Hour * 60 + localNow.Minute;
        if ((int)localNow.DayOfWeek != schedule.DayOfWeek)
        {
            return;
        }

        var activeDevices = await database.Devices
            .Where(x => x.IsActive)
            .Select(x => x.DeviceId)
            .ToListAsync(cancellationToken);
        var alreadyRemindedToday = schedule.LastReminderAtUtc?.ToLocalTime().Date == localNow.Date;
        if (currentMinutes >= schedule.ReminderMinutes && !alreadyRemindedToday)
        {
            foreach (var deviceId in activeDevices)
            {
                database.AgentCommands.Add(new AgentCommand
                {
                    CommandId = Guid.NewGuid(),
                    DeviceId = deviceId,
                    CommandType = AgentCommandTypes.ShowReminder,
                    CreatedAtUtc = DateTimeOffset.UtcNow
                });
            }

            schedule.LastReminderAtUtc = DateTimeOffset.UtcNow;
            await database.SaveChangesAsync(cancellationToken);
        }

        var alreadyTriggeredToday = schedule.LastTriggeredAtUtc?.ToLocalTime().Date == localNow.Date;

        if (currentMinutes < schedule.StartMinutes ||
            alreadyTriggeredToday)
        {
            return;
        }

        if (activeDevices.Count == 0)
        {
            schedule.LastTriggeredAtUtc = DateTimeOffset.UtcNow;
            await database.SaveChangesAsync(cancellationToken);
            logger.LogWarning("No hay equipos activos para el respaldo programado.");
            return;
        }

        var cutoffLocal = localNow.Date.AddMinutes(schedule.CutoffMinutes);
        if (schedule.CutoffMinutes <= schedule.StartMinutes)
        {
            cutoffLocal = cutoffLocal.AddDays(1);
        }

        var cutoffUtc = new DateTimeOffset(cutoffLocal, localNow.Offset).ToUniversalTime();
        var job = new BackupJob
        {
            JobId = Guid.NewGuid(),
            TriggerType = "Scheduled",
            SnapshotDate = localNow.ToString("yyyy-MM-dd"),
            CreatedAtUtc = DateTimeOffset.UtcNow
        };
        database.BackupJobs.Add(job);

        foreach (var deviceId in activeDevices)
        {
            database.BackupAttempts.Add(new BackupAttempt
            {
                AttemptId = Guid.NewGuid(),
                JobId = job.JobId,
                DeviceId = deviceId,
                AttemptNumber = 1,
                Status = "Pending",
                NotBeforeUtc = DateTimeOffset.UtcNow,
                CutoffUtc = cutoffUtc
            });
        }

        schedule.LastTriggeredAtUtc = DateTimeOffset.UtcNow;
        await database.SaveChangesAsync(cancellationToken);
        logger.LogInformation("Respaldo programado creado para {Count} equipos.", activeDevices.Count);
    }
}
