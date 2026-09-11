using BackupOffice.Contracts;
using BackupOffice.Server.Service.Data;
using BackupOffice.Server.Service.Domain;
using BackupOffice.Server.Service.Security;
using BackupOffice.Server.Service.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using System.Net;

namespace BackupOffice.Server.Service.Api;

public static class ApiEndpoints
{
    public static IEndpointRouteBuilder MapBackupOfficeApi(this IEndpointRouteBuilder endpoints)
    {
        var api = endpoints.MapGroup(ApiConstants.VersionPrefix);
        api.MapGet("/health", () => Results.Ok(new { status = "ok", service = "BackupOffice" }));
        api.MapPost("/agents/enroll", EnrollAgentAsync);
        api.MapPost("/agents/{deviceId:guid}/heartbeat", HeartbeatAsync);
        api.MapGet("/agents/{deviceId:guid}/commands/next", NextCommandAsync);
        api.MapPost("/agents/{deviceId:guid}/commands/result", CompleteCommandAsync);
        api.MapPost("/agents/{deviceId:guid}/attempts/{attemptId:guid}/manifest", SubmitManifestAsync);
        api.MapGet("/agents/{deviceId:guid}/attempts/{attemptId:guid}/files/{fileId:guid}/status", GetFileStatusAsync);
        api.MapPut("/agents/{deviceId:guid}/attempts/{attemptId:guid}/files/{fileId:guid}/chunks/{chunkIndex:int}", UploadChunkAsync);
        api.MapPost("/agents/{deviceId:guid}/attempts/{attemptId:guid}/files/{fileId:guid}/complete", CompleteFileAsync);
        api.MapPost("/agents/{deviceId:guid}/attempts/{attemptId:guid}/complete", CompleteAttemptAsync);

        var admin = api.MapGroup(string.Empty).AddEndpointFilter<LocalAdminEndpointFilter>();
        admin.MapGet("/devices", GetDevicesAsync);
        admin.MapPost("/devices/{deviceId:guid}/commands/{commandType}", QueueCommandAsync);
        admin.MapPatch("/devices/{deviceId:guid}/active", SetDeviceActiveAsync);
        admin.MapGet("/schedule", GetScheduleAsync);
        admin.MapPut("/schedule", UpdateScheduleAsync);
        admin.MapPost("/jobs/manual", CreateManualJobAsync);
        admin.MapGet("/jobs", GetJobsAsync);
        admin.MapGet("/alerts", GetAlertsAsync);
        admin.MapPost("/alerts/{alertId:guid}/acknowledge", AcknowledgeAlertAsync);
        return endpoints;
    }

    private static async Task<IResult> EnrollAgentAsync(
        AgentEnrollmentRequest request,
        BackupDbContext database,
        AgentTokenService tokenService,
        IConfiguration configuration,
        CancellationToken cancellationToken)
    {
        var expectedCode = configuration["BackupOffice:EnrollmentCode"];
        if (string.IsNullOrWhiteSpace(expectedCode) ||
            !string.Equals(request.EnrollmentCode, expectedCode, StringComparison.Ordinal))
        {
            return Results.Unauthorized();
        }

        if (string.IsNullOrWhiteSpace(request.MachineName) || string.IsNullOrWhiteSpace(request.WindowsUser))
        {
            return Results.BadRequest(new { error = "MachineName y WindowsUser son obligatorios." });
        }

        var machineName = request.MachineName.Trim();
        var existing = await database.Devices
            .SingleOrDefaultAsync(x => x.MachineName == machineName, cancellationToken);
        var token = tokenService.CreateToken();

        if (existing is null)
        {
            existing = new Device
            {
                DeviceId = Guid.NewGuid(),
                MachineName = machineName,
                RegisteredAtUtc = DateTimeOffset.UtcNow
            };
            database.Devices.Add(existing);
        }

        existing.DisplayName = string.IsNullOrWhiteSpace(request.DisplayName)
            ? machineName
            : request.DisplayName.Trim();
        existing.WindowsUser = request.WindowsUser.Trim();
        existing.AgentVersion = request.AgentVersion;
        existing.OperatingSystem = request.OperatingSystem;
        existing.TokenHash = tokenService.HashToken(token);
        existing.IsActive = true;
        existing.CurrentState = AgentStates.Connected;

        await database.SaveChangesAsync(cancellationToken);
        return Results.Ok(new AgentEnrollmentResponse
        {
            DeviceId = existing.DeviceId,
            AgentToken = token,
            HeartbeatSeconds = ApiConstants.DefaultHeartbeatSeconds,
            CommandPollSeconds = ApiConstants.DefaultCommandPollSeconds
        });
    }

    private static async Task<IResult> HeartbeatAsync(
        Guid deviceId,
        AgentHeartbeatRequest request,
        HttpRequest httpRequest,
        BackupDbContext database,
        AgentTokenService tokenService,
        CancellationToken cancellationToken)
    {
        var device = await AuthenticateAsync(deviceId, httpRequest, database, tokenService, cancellationToken);
        if (device is null)
        {
            return Results.Unauthorized();
        }

        device.LastHeartbeatUtc = DateTimeOffset.UtcNow;
        device.IpAddress = request.IpAddress;
        device.AgentVersion = request.AgentVersion;
        device.OutlookRunning = request.OutlookRunning;
        device.DesktopFound = request.DesktopFound;
        device.PstFound = request.PstFound;
        device.LocalFreeBytes = request.LocalFreeBytes;
        device.CurrentState = request.CurrentState;
        await database.SaveChangesAsync(cancellationToken);
        return Results.NoContent();
    }

    private static async Task<IResult> NextCommandAsync(
        Guid deviceId,
        HttpRequest httpRequest,
        BackupDbContext database,
        AgentTokenService tokenService,
        CancellationToken cancellationToken)
    {
        var device = await AuthenticateAsync(deviceId, httpRequest, database, tokenService, cancellationToken);
        if (device is null)
        {
            return Results.Unauthorized();
        }

        var command = await database.AgentCommands
            .Where(x => x.DeviceId == deviceId && x.Status == "Pending")
            .OrderBy(x => x.CreatedAtUtc)
            .FirstOrDefaultAsync(cancellationToken);
        if (command is null)
        {
            return Results.NoContent();
        }

        command.Status = "Delivered";
        command.DeliveredAtUtc = DateTimeOffset.UtcNow;
        if (command.AttemptId.HasValue && command.CommandType == AgentCommandTypes.StartBackup)
        {
            var attempt = await database.BackupAttempts.FindAsync(
                new object[] { command.AttemptId.Value },
                cancellationToken);
            if (attempt is not null)
            {
                attempt.Status = "Running";
                attempt.StartedAtUtc ??= DateTimeOffset.UtcNow;
            }
        }
        await database.SaveChangesAsync(cancellationToken);
        return Results.Ok(new AgentCommandDto
        {
            CommandId = command.CommandId,
            CommandType = command.CommandType,
            PayloadJson = command.PayloadJson,
            CreatedAtUtc = command.CreatedAtUtc
        });
    }

    private static async Task<IResult> CompleteCommandAsync(
        Guid deviceId,
        AgentCommandResult result,
        HttpRequest httpRequest,
        BackupDbContext database,
        AgentTokenService tokenService,
        CancellationToken cancellationToken)
    {
        var device = await AuthenticateAsync(deviceId, httpRequest, database, tokenService, cancellationToken);
        if (device is null)
        {
            return Results.Unauthorized();
        }

        var command = await database.AgentCommands.SingleOrDefaultAsync(
            x => x.CommandId == result.CommandId && x.DeviceId == deviceId,
            cancellationToken);
        if (command is null)
        {
            return Results.NotFound();
        }

        command.Status = result.Succeeded ? "Succeeded" : "Failed";
        command.CompletedAtUtc = DateTimeOffset.UtcNow;
        command.ResultMessage = result.Message;
        if (!result.Succeeded && command.AttemptId.HasValue && command.CommandType == AgentCommandTypes.StartBackup)
        {
            var attempt = await database.BackupAttempts.FindAsync(
                new object[] { command.AttemptId.Value },
                cancellationToken);
            if (attempt is not null && attempt.Status != "Succeeded")
            {
                attempt.Status = "Failed";
                attempt.CompletedAtUtc = DateTimeOffset.UtcNow;
                attempt.ResultMessage = result.Message;
            }
        }

        device.CurrentState = result.Succeeded ? AgentStates.Ready : AgentStates.Warning;
        await database.SaveChangesAsync(cancellationToken);
        return Results.NoContent();
    }

    private static async Task<IResult> SubmitManifestAsync(
        Guid deviceId,
        Guid attemptId,
        BackupManifestRequest request,
        HttpRequest httpRequest,
        BackupDbContext database,
        AgentTokenService tokenService,
        SnapshotStorageService storage,
        IOptions<IncrementalBackupOptions> incrementalOptions,
        BackupSetCoordinator backupSetCoordinator,
        BackupStorageProviderRegistry storageProviders,
        BackupSetLock backupSetLock,
        CancellationToken cancellationToken)
    {
        var device = await AuthenticateAsync(deviceId, httpRequest, database, tokenService, cancellationToken);
        if (device is null)
        {
            return Results.Unauthorized();
        }

        var attempt = await database.BackupAttempts
            .Include(x => x.Job)
            .Include(x => x.Files)
            .SingleOrDefaultAsync(x => x.AttemptId == attemptId && x.DeviceId == deviceId, cancellationToken);
        if (attempt is null || request.AttemptId != attemptId)
        {
            return Results.NotFound();
        }

        try
        {
            attempt.Status = "Running";
            attempt.StartedAtUtc ??= DateTimeOffset.UtcNow;
            if (incrementalOptions.Value.EnableIncrementalBackup && request.ProtocolVersion >= 2)
            {
                return await SubmitIncrementalManifestAsync(
                    device,
                    attempt,
                    request,
                    database,
                    storage,
                    backupSetCoordinator,
                    storageProviders,
                    backupSetLock,
                    incrementalOptions.Value,
                    cancellationToken);
            }

            var response = await storage.PrepareManifestAsync(
                device,
                attempt,
                request,
                database,
                cancellationToken);
            return Results.Ok(response);
        }
        catch (InvalidOperationException exception)
        {
            return Results.BadRequest(new { error = exception.Message });
        }
        catch (IOException exception)
        {
            return Results.Problem(exception.Message, statusCode: StatusCodes.Status507InsufficientStorage);
        }
    }

    private static async Task<IResult> GetFileStatusAsync(
        Guid deviceId,
        Guid attemptId,
        Guid fileId,
        HttpRequest httpRequest,
        BackupDbContext database,
        AgentTokenService tokenService,
        SnapshotStorageService storage,
        CancellationToken cancellationToken)
    {
        var device = await AuthenticateAsync(deviceId, httpRequest, database, tokenService, cancellationToken);
        if (device is null)
        {
            return Results.Unauthorized();
        }

        var file = await database.BackupFiles
            .Include(x => x.Attempt)
            .SingleOrDefaultAsync(
                x => x.FileId == fileId && x.AttemptId == attemptId && x.Attempt.DeviceId == deviceId,
                cancellationToken);
        return file is null ? Results.NotFound() : Results.Ok(storage.GetStatus(file));
    }

    private static async Task<IResult> UploadChunkAsync(
        Guid deviceId,
        Guid attemptId,
        Guid fileId,
        int chunkIndex,
        HttpRequest httpRequest,
        BackupDbContext database,
        AgentTokenService tokenService,
        SnapshotStorageService storage,
        FileUploadLock uploadLock,
        CancellationToken cancellationToken)
    {
        var device = await AuthenticateAsync(deviceId, httpRequest, database, tokenService, cancellationToken);
        if (device is null)
        {
            return Results.Unauthorized();
        }

        var semaphore = uploadLock.Get(fileId);
        await semaphore.WaitAsync(cancellationToken);
        try
        {
            var file = await database.BackupFiles
                .Include(x => x.Attempt)
                .SingleOrDefaultAsync(
                    x => x.FileId == fileId && x.AttemptId == attemptId && x.Attempt.DeviceId == deviceId,
                    cancellationToken);
            if (file is null)
            {
                return Results.NotFound();
            }

            try
            {
                var status = await storage.AppendChunkAsync(
                    file,
                    chunkIndex,
                    httpRequest.Body,
                    httpRequest.ContentLength,
                    cancellationToken);
                await database.SaveChangesAsync(cancellationToken);
                return Results.Ok(status);
            }
            catch (InvalidOperationException exception)
            {
                return Results.Conflict(new { error = exception.Message, status = storage.GetStatus(file) });
            }
        }
        finally
        {
            semaphore.Release();
        }
    }

    private static async Task<IResult> CompleteFileAsync(
        Guid deviceId,
        Guid attemptId,
        Guid fileId,
        HttpRequest httpRequest,
        BackupDbContext database,
        AgentTokenService tokenService,
        SnapshotStorageService storage,
        FileUploadLock uploadLock,
        CancellationToken cancellationToken)
    {
        var device = await AuthenticateAsync(deviceId, httpRequest, database, tokenService, cancellationToken);
        if (device is null)
        {
            return Results.Unauthorized();
        }

        var semaphore = uploadLock.Get(fileId);
        await semaphore.WaitAsync(cancellationToken);
        try
        {
            var file = await database.BackupFiles
                .Include(x => x.Attempt)
                .SingleOrDefaultAsync(
                    x => x.FileId == fileId && x.AttemptId == attemptId && x.Attempt.DeviceId == deviceId,
                    cancellationToken);
            if (file is null)
            {
                return Results.NotFound();
            }

            try
            {
                await storage.CompleteFileAsync(file, cancellationToken);
                await database.SaveChangesAsync(cancellationToken);
                return Results.Ok(storage.GetStatus(file));
            }
            catch (InvalidOperationException exception)
            {
                await database.SaveChangesAsync(cancellationToken);
                return Results.BadRequest(new { error = exception.Message });
            }
        }
        finally
        {
            semaphore.Release();
        }
    }

    private static async Task<IResult> CompleteAttemptAsync(
        Guid deviceId,
        Guid attemptId,
        CompleteBackupAttemptRequest request,
        HttpRequest httpRequest,
        BackupDbContext database,
        AgentTokenService tokenService,
        IOptions<IncrementalBackupOptions> incrementalOptions,
        BackupSetCoordinator backupSetCoordinator,
        BackupStorageProviderRegistry storageProviders,
        BackupSetLock backupSetLock,
        CancellationToken cancellationToken)
    {
        var device = await AuthenticateAsync(deviceId, httpRequest, database, tokenService, cancellationToken);
        if (device is null)
        {
            return Results.Unauthorized();
        }

        var attempt = await database.BackupAttempts
            .Include(x => x.Files)
            .SingleOrDefaultAsync(x => x.AttemptId == attemptId && x.DeviceId == deviceId, cancellationToken);
        if (attempt is null)
        {
            return Results.NotFound();
        }

        var incompleteFiles = attempt.Files.Count(x => x.Status != "Complete");
        var verified = request.Succeeded && incompleteFiles == 0;
        var incrementalRun = incrementalOptions.Value.EnableIncrementalBackup
            ? await database.BackupRuns
                .Include(run => run.BackupSet)
                .SingleOrDefaultAsync(run => run.AttemptId == attemptId, cancellationToken)
            : null;
        if (incrementalRun is not null)
        {
            var semaphore = backupSetLock.Get(incrementalRun.BackupSetId);
            await semaphore.WaitAsync(cancellationToken);
            try
            {
                var provider = storageProviders.GetRequired(incrementalRun.BackupSet.StorageProvider);
                var session = CreateStagingSession(incrementalRun.BackupSet, incrementalRun);
                if (!verified)
                {
                    await backupSetCoordinator.MarkInterruptedAsync(
                        database,
                        incrementalRun,
                        request.Message + $" Archivos incompletos: {incompleteFiles}.",
                        cancellationToken);
                    await provider.QuarantineAsync(session, cancellationToken);
                }
                else
                {
                    incrementalRun.Status = BackupRunStatuses.Verifying;
                    await database.SaveChangesAsync(cancellationToken);
                    var currentFiles = attempt.Files.Select(SnapshotStorageService.ToManifestItem).ToList();
                    var comparison = await backupSetCoordinator.CompareAsync(
                        database,
                        incrementalRun.BackupSet,
                        currentFiles,
                        cancellationToken);
                    var versionPath = await provider.CommitAsync(session, cancellationToken);
                    var storedPaths = attempt.Files.ToDictionary(
                        file => file.SourceKind + "|" + file.RelativePath,
                        file => GetIncrementalVersionFilePath(versionPath, file),
                        StringComparer.OrdinalIgnoreCase);
                    foreach (var file in attempt.Files)
                    {
                        file.DestinationPath = storedPaths[file.SourceKind + "|" + file.RelativePath];
                    }

                    await backupSetCoordinator.CommitAsync(
                        database,
                        incrementalRun.BackupSet,
                        incrementalRun,
                        comparison,
                        storedPaths,
                        cancellationToken);
                }
            }
            catch (Exception exception) when (exception is IOException or InvalidOperationException or NotSupportedException)
            {
                if (incrementalRun.Status != BackupRunStatuses.Completed)
                {
                    await backupSetCoordinator.MarkInterruptedAsync(database, incrementalRun, exception.Message, cancellationToken);
                }

                verified = false;
                request.Message = request.Message + " " + exception.Message;
            }
            finally
            {
                semaphore.Release();
            }
        }

        attempt.Status = verified ? "Succeeded" : "Failed";
        attempt.CompletedAtUtc = DateTimeOffset.UtcNow;
        attempt.ResultMessage = verified
            ? request.Message
            : request.Message + $" Archivos incompletos: {incompleteFiles}.";
        attempt.TotalBytes = request.TotalBytes;
        attempt.TotalFiles = request.TotalFiles;
        device.CurrentState = verified ? AgentStates.Succeeded : AgentStates.Failed;
        await database.SaveChangesAsync(cancellationToken);
        return Results.Ok(new { succeeded = verified, incompleteFiles });
    }

    private static async Task<IResult> SubmitIncrementalManifestAsync(
        Device device,
        BackupAttempt attempt,
        BackupManifestRequest request,
        BackupDbContext database,
        SnapshotStorageService storage,
        BackupSetCoordinator backupSetCoordinator,
        BackupStorageProviderRegistry storageProviders,
        BackupSetLock backupSetLock,
        IncrementalBackupOptions options,
        CancellationToken cancellationToken)
    {
        if (string.Equals(options.StorageProvider, BackupStorageProviders.Vhdx, StringComparison.OrdinalIgnoreCase) &&
            !options.EnableVhdxStorage)
        {
            return Results.BadRequest(new { error = "VHDX está configurado pero el flag EnableVhdxStorage está desactivado." });
        }

        var backupSet = await backupSetCoordinator.GetOrCreateAsync(database, device, null, cancellationToken);
        var semaphore = backupSetLock.Get(backupSet.BackupSetId);
        await semaphore.WaitAsync(cancellationToken);
        try
        {
            var existingRun = await database.BackupRuns
                .Include(run => run.BackupSet)
                .SingleOrDefaultAsync(run => run.AttemptId == attempt.AttemptId, cancellationToken);
            if (existingRun is not null)
            {
                return Results.Ok(await storage.BuildResumeResponseAsync(attempt.AttemptId, database, cancellationToken));
            }

            var anotherActiveRun = await database.BackupRuns.AnyAsync(run =>
                run.BackupSetId == backupSet.BackupSetId &&
                (run.Status == BackupRunStatuses.Scanning ||
                 run.Status == BackupRunStatuses.Transferring ||
                 run.Status == BackupRunStatuses.Verifying ||
                 run.Status == BackupRunStatuses.Committing),
                cancellationToken);
            if (anotherActiveRun)
            {
                return Results.Conflict(new { error = "Ya existe un respaldo activo para este usuario." });
            }

            backupSet.StorageProvider = options.StorageProvider;
            var provider = storageProviders.GetRequired(backupSet.StorageProvider);
            var provisionalRun = new BackupRun { BackupRunId = Guid.NewGuid() };
            var session = await provider.BeginStagingAsync(backupSet, provisionalRun, cancellationToken);
            backupSet.ContainerPath = session.ContainerPath;
            var backupRun = await backupSetCoordinator.BeginRunAsync(
                database,
                backupSet,
                attempt.AttemptId,
                session.StagingPath,
                cancellationToken,
                backupRunId: provisionalRun.BackupRunId);

            var comparison = await backupSetCoordinator.CompareAsync(database, backupSet, request.Files, cancellationToken);
            backupRun.Status = BackupRunStatuses.Transferring;
            await database.SaveChangesAsync(cancellationToken);
            var response = await storage.PrepareIncrementalManifestAsync(
                attempt,
                request,
                comparison,
                session.StagingPath,
                database,
                cancellationToken);
            return Results.Ok(response);
        }
        finally
        {
            semaphore.Release();
        }
    }

    private static BackupStorageStagingSession CreateStagingSession(BackupSet backupSet, BackupRun backupRun)
    {
        return new BackupStorageStagingSession
        {
            BackupSetId = backupSet.BackupSetId,
            BackupRunId = backupRun.BackupRunId,
            ContainerPath = backupSet.ContainerPath,
            StagingPath = backupRun.StagingPath,
            VersionPath = Path.Combine(backupSet.ContainerPath, "Versions", backupRun.BackupRunId.ToString("N"))
        };
    }

    private static string GetIncrementalVersionFilePath(string versionPath, BackupFileRecord file)
    {
        var sourceDirectory = file.SourceKind == BackupSourceKinds.Desktop ? "Escritorio" : "Outlook_PST";
        return Path.Combine(versionPath, sourceDirectory, file.RelativePath);
    }

    private static async Task<IResult> GetDevicesAsync(
        BackupDbContext database,
        IConfiguration configuration,
        CancellationToken cancellationToken)
    {
        var offlineAfter = configuration.GetValue("BackupOffice:OfflineAfterSeconds", 90);
        var onlineSince = DateTimeOffset.UtcNow.AddSeconds(-offlineAfter);
        var devices = await database.Devices
            .OrderBy(x => x.DisplayName)
            .Select(x => new DeviceStatusDto
            {
                DeviceId = x.DeviceId,
                MachineName = x.MachineName,
                DisplayName = x.DisplayName,
                WindowsUser = x.WindowsUser,
                IpAddress = x.IpAddress,
                AgentVersion = x.AgentVersion,
                LastHeartbeatUtc = x.LastHeartbeatUtc,
                IsActive = x.IsActive,
                IsOnline = x.LastHeartbeatUtc != null && x.LastHeartbeatUtc >= onlineSince,
                OutlookRunning = x.OutlookRunning,
                DesktopFound = x.DesktopFound,
                PstFound = x.PstFound,
                CurrentState = x.LastHeartbeatUtc != null && x.LastHeartbeatUtc >= onlineSince
                    ? x.CurrentState
                    : AgentStates.Offline
            })
            .ToListAsync(cancellationToken);
        return Results.Ok(devices);
    }

    private static async Task<IResult> QueueCommandAsync(
        Guid deviceId,
        string commandType,
        BackupDbContext database,
        CancellationToken cancellationToken)
    {
        var supported = new[]
        {
            AgentCommandTypes.CheckReadiness,
            AgentCommandTypes.ShowReminder,
            AgentCommandTypes.StartBackup,
            AgentCommandTypes.CloseOutlook,
            AgentCommandTypes.Shutdown
        };
        if (!supported.Contains(commandType, StringComparer.Ordinal))
        {
            return Results.BadRequest(new { error = "Tipo de orden no soportado." });
        }

        if (!await database.Devices.AnyAsync(x => x.DeviceId == deviceId, cancellationToken))
        {
            return Results.NotFound();
        }

        database.AgentCommands.Add(new AgentCommand
        {
            CommandId = Guid.NewGuid(),
            DeviceId = deviceId,
            CommandType = commandType,
            CreatedAtUtc = DateTimeOffset.UtcNow
        });
        await database.SaveChangesAsync(cancellationToken);
        return Results.Accepted();
    }

    private static async Task<IResult> SetDeviceActiveAsync(
        Guid deviceId,
        bool active,
        BackupDbContext database,
        CancellationToken cancellationToken)
    {
        var device = await database.Devices.FindAsync(new object[] { deviceId }, cancellationToken);
        if (device is null)
        {
            return Results.NotFound();
        }

        device.IsActive = active;
        await database.SaveChangesAsync(cancellationToken);
        return Results.NoContent();
    }

    private static async Task<IResult> GetScheduleAsync(
        BackupDbContext database,
        CancellationToken cancellationToken)
    {
        var schedule = await database.BackupSchedules.SingleAsync(cancellationToken);
        return Results.Ok(ToDto(schedule));
    }

    private static async Task<IResult> UpdateScheduleAsync(
        BackupScheduleDto request,
        BackupDbContext database,
        CancellationToken cancellationToken)
    {
        var validDay = Enum.IsDefined(request.DayOfWeek);
        var validTimes = IsClockTime(request.ReminderTime) &&
                         IsClockTime(request.StartTime) &&
                         IsClockTime(request.CutoffTime);
        if (!validDay ||
            !validTimes ||
            request.MaxConcurrentDevices is < 1 or > 32 ||
            request.RetryDelayMinutes is < 1 or > 720)
        {
            return Results.BadRequest(new { error = "La programación contiene valores inválidos." });
        }

        var schedule = await database.BackupSchedules.SingleAsync(cancellationToken);
        schedule.DayOfWeek = (int)request.DayOfWeek;
        schedule.ReminderMinutes = (int)request.ReminderTime.TotalMinutes;
        schedule.StartMinutes = (int)request.StartTime.TotalMinutes;
        schedule.RetryDelayMinutes = request.RetryDelayMinutes;
        schedule.CutoffMinutes = (int)request.CutoffTime.TotalMinutes;
        schedule.MaxConcurrentDevices = request.MaxConcurrentDevices;
        schedule.ShutdownAfterSuccess = request.ShutdownAfterSuccess;
        schedule.LeaveOnAfterTwoFailures = request.LeaveOnAfterTwoFailures;
        schedule.IsEnabled = request.IsEnabled;
        await database.SaveChangesAsync(cancellationToken);
        return Results.Ok(ToDto(schedule));
    }

    private static bool IsClockTime(TimeSpan value)
    {
        return value >= TimeSpan.Zero && value < TimeSpan.FromDays(1);
    }

    private static BackupScheduleDto ToDto(BackupSchedule schedule)
    {
        return new BackupScheduleDto
        {
            ScheduleId = schedule.ScheduleId,
            DayOfWeek = (DayOfWeek)schedule.DayOfWeek,
            ReminderTime = TimeSpan.FromMinutes(schedule.ReminderMinutes),
            StartTime = TimeSpan.FromMinutes(schedule.StartMinutes),
            RetryDelayMinutes = schedule.RetryDelayMinutes,
            CutoffTime = TimeSpan.FromMinutes(schedule.CutoffMinutes),
            MaxConcurrentDevices = schedule.MaxConcurrentDevices,
            ShutdownAfterSuccess = schedule.ShutdownAfterSuccess,
            LeaveOnAfterTwoFailures = schedule.LeaveOnAfterTwoFailures,
            IsEnabled = schedule.IsEnabled
        };
    }

    private static async Task<IResult> CreateManualJobAsync(
        BackupDbContext database,
        CancellationToken cancellationToken)
    {
        var deviceIds = await database.Devices
            .Where(x => x.IsActive)
            .Select(x => x.DeviceId)
            .ToListAsync(cancellationToken);
        if (deviceIds.Count == 0)
        {
            return Results.BadRequest(new { error = "No hay equipos activos." });
        }

        var now = DateTimeOffset.UtcNow;
        var job = new BackupJob
        {
            JobId = Guid.NewGuid(),
            TriggerType = "Manual",
            SnapshotDate = DateTimeOffset.Now.ToString("yyyy-MM-dd"),
            CreatedAtUtc = now
        };
        database.BackupJobs.Add(job);
        foreach (var deviceId in deviceIds)
        {
            database.BackupAttempts.Add(new BackupAttempt
            {
                AttemptId = Guid.NewGuid(),
                JobId = job.JobId,
                DeviceId = deviceId,
                AttemptNumber = 1,
                Status = "Pending",
                NotBeforeUtc = now,
                CutoffUtc = now.AddHours(6)
            });
        }

        await database.SaveChangesAsync(cancellationToken);
        return Results.Accepted(value: new { jobId = job.JobId });
    }

    private static async Task<IResult> GetJobsAsync(
        BackupDbContext database,
        CancellationToken cancellationToken)
    {
        var jobs = await database.BackupJobs
            .OrderByDescending(x => x.CreatedAtUtc)
            .Take(100)
            .Select(x => new BackupJobSummaryDto
            {
                JobId = x.JobId,
                SnapshotDate = x.SnapshotDate,
                TriggerType = x.TriggerType,
                Status = x.Status,
                CreatedAtUtc = x.CreatedAtUtc,
                CompletedAtUtc = x.CompletedAtUtc,
                DeviceCount = x.Attempts.Select(a => a.DeviceId).Distinct().Count(),
                SucceededCount = x.Attempts.Where(a => a.Status == "Succeeded")
                    .Select(a => a.DeviceId).Distinct().Count(),
                FailedCount = x.Attempts.Where(a => a.AttemptNumber == 2 && a.Status == "Failed")
                    .Select(a => a.DeviceId).Distinct().Count(),
                TotalBytes = x.Attempts.Where(a => a.Status == "Succeeded").Sum(a => a.TotalBytes)
            })
            .ToListAsync(cancellationToken);
        return Results.Ok(jobs);
    }

    private static async Task<IResult> GetAlertsAsync(
        BackupDbContext database,
        CancellationToken cancellationToken)
    {
        var alerts = await database.Alerts
            .OrderByDescending(x => x.CreatedAtUtc)
            .Take(200)
            .GroupJoin(
                database.Devices,
                alert => alert.DeviceId,
                device => (Guid?)device.DeviceId,
                (alert, devices) => new { alert, devices })
            .SelectMany(
                item => item.devices.DefaultIfEmpty(),
                (item, device) => new AlertDto
                {
                    AlertId = item.alert.AlertId,
                    DeviceId = item.alert.DeviceId,
                    DeviceName = device == null ? string.Empty : device.DisplayName,
                    Severity = item.alert.Severity,
                    Title = item.alert.Title,
                    Message = item.alert.Message,
                    CreatedAtUtc = item.alert.CreatedAtUtc,
                    Acknowledged = item.alert.AcknowledgedAtUtc != null,
                    EmailSent = item.alert.EmailSent
                })
            .ToListAsync(cancellationToken);
        return Results.Ok(alerts);
    }

    private static async Task<IResult> AcknowledgeAlertAsync(
        Guid alertId,
        BackupDbContext database,
        CancellationToken cancellationToken)
    {
        var alert = await database.Alerts.FindAsync(new object[] { alertId }, cancellationToken);
        if (alert is null)
        {
            return Results.NotFound();
        }

        alert.AcknowledgedAtUtc = DateTimeOffset.UtcNow;
        await database.SaveChangesAsync(cancellationToken);
        return Results.NoContent();
    }

    private static async Task<Device?> AuthenticateAsync(
        Guid deviceId,
        HttpRequest request,
        BackupDbContext database,
        AgentTokenService tokenService,
        CancellationToken cancellationToken)
    {
        if (!request.Headers.TryGetValue(ApiConstants.AgentTokenHeader, out var tokenValues))
        {
            return null;
        }

        var device = await database.Devices.FindAsync(new object[] { deviceId }, cancellationToken);
        return device is not null && tokenService.IsValid(tokenValues.ToString(), device.TokenHash)
            ? device
            : null;
    }
}

public sealed class LocalAdminEndpointFilter : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(
        EndpointFilterInvocationContext context,
        EndpointFilterDelegate next)
    {
        var remoteAddress = context.HttpContext.Connection.RemoteIpAddress;
        if (remoteAddress is null || !IsLocalMachineAddress(remoteAddress))
        {
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }

        return await next(context);
    }

    private static bool IsLocalMachineAddress(IPAddress address)
    {
        var normalized = address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;
        if (IPAddress.IsLoopback(normalized))
        {
            return true;
        }

        try
        {
            return Dns.GetHostAddresses(Dns.GetHostName())
                .Select(candidate => candidate.IsIPv4MappedToIPv6 ? candidate.MapToIPv4() : candidate)
                .Any(candidate => candidate.Equals(normalized));
        }
        catch
        {
            return false;
        }
    }
}
