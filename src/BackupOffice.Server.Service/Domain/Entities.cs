using BackupOffice.Contracts;
using System;
using System.Collections.Generic;

namespace BackupOffice.Server.Service.Domain;

public sealed class Device
{
    public Guid DeviceId { get; set; }
    public string MachineName { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string WindowsUser { get; set; } = string.Empty;
    public string OperatingSystem { get; set; } = string.Empty;
    public string IpAddress { get; set; } = string.Empty;
    public string AgentVersion { get; set; } = string.Empty;
    public string TokenHash { get; set; } = string.Empty;
    public DateTimeOffset RegisteredAtUtc { get; set; }
    public DateTimeOffset? LastHeartbeatUtc { get; set; }
    public bool IsActive { get; set; } = true;
    public bool OutlookRunning { get; set; }
    public bool DesktopFound { get; set; }
    public bool PstFound { get; set; }
    public long LocalFreeBytes { get; set; }
    public string CurrentState { get; set; } = AgentStates.Offline;
    public List<AgentCommand> Commands { get; set; } = new();
    public List<BackupAttempt> BackupAttempts { get; set; } = new();
    public List<BackupSet> BackupSets { get; set; } = new();
}

public sealed class AgentCommand
{
    public Guid CommandId { get; set; }
    public Guid DeviceId { get; set; }
    public Device Device { get; set; } = null!;
    public string CommandType { get; set; } = string.Empty;
    public string PayloadJson { get; set; } = "{}";
    public string Status { get; set; } = "Pending";
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset? DeliveredAtUtc { get; set; }
    public DateTimeOffset? CompletedAtUtc { get; set; }
    public string ResultMessage { get; set; } = string.Empty;
    public Guid? AttemptId { get; set; }
}

public sealed class BackupJob
{
    public Guid JobId { get; set; }
    public string TriggerType { get; set; } = "Scheduled";
    public string SnapshotDate { get; set; } = string.Empty;
    public string Status { get; set; } = "Pending";
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset? CompletedAtUtc { get; set; }
    public List<BackupAttempt> Attempts { get; set; } = new();
}

public sealed class BackupAttempt
{
    public Guid AttemptId { get; set; }
    public Guid JobId { get; set; }
    public BackupJob Job { get; set; } = null!;
    public Guid DeviceId { get; set; }
    public Device Device { get; set; } = null!;
    public int AttemptNumber { get; set; }
    public string Status { get; set; } = "Pending";
    public DateTimeOffset NotBeforeUtc { get; set; }
    public DateTimeOffset CutoffUtc { get; set; }
    public DateTimeOffset? StartedAtUtc { get; set; }
    public DateTimeOffset? CompletedAtUtc { get; set; }
    public string ResultMessage { get; set; } = string.Empty;
    public long TotalBytes { get; set; }
    public int TotalFiles { get; set; }
    public bool ShutdownCommandQueued { get; set; }
    public List<BackupFileRecord> Files { get; set; } = new();
}

public sealed class Alert
{
    public Guid AlertId { get; set; }
    public Guid? DeviceId { get; set; }
    public Guid? JobId { get; set; }
    public string Severity { get; set; } = "Warning";
    public string Title { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset? AcknowledgedAtUtc { get; set; }
    public bool EmailSent { get; set; }
}

public sealed class BackupFileRecord
{
    public Guid FileId { get; set; }
    public Guid AttemptId { get; set; }
    public BackupAttempt Attempt { get; set; } = null!;
    public string SourceKind { get; set; } = string.Empty;
    public string RelativePath { get; set; } = string.Empty;
    public long SizeBytes { get; set; }
    public DateTimeOffset LastWriteTimeUtc { get; set; }
    public string Sha256 { get; set; } = string.Empty;
    public string DestinationPath { get; set; } = string.Empty;
    public string TemporaryPath { get; set; } = string.Empty;
    public long ReceivedBytes { get; set; }
    public int NextChunkIndex { get; set; }
    public string Status { get; set; } = "Pending";
    public bool ReusedFromPreviousSnapshot { get; set; }
}

public sealed class BackupSchedule
{
    public Guid ScheduleId { get; set; }
    public int DayOfWeek { get; set; } = (int)System.DayOfWeek.Friday;
    public int ReminderMinutes { get; set; } = 17 * 60 + 40;
    public int StartMinutes { get; set; } = 18 * 60 + 15;
    public int RetryDelayMinutes { get; set; } = 30;
    public int CutoffMinutes { get; set; } = 23 * 60 + 30;
    public int MaxConcurrentDevices { get; set; } = 2;
    public bool ShutdownAfterSuccess { get; set; }
    public bool LeaveOnAfterTwoFailures { get; set; } = true;
    public bool IsEnabled { get; set; }
    public DateTimeOffset? LastTriggeredAtUtc { get; set; }
    public DateTimeOffset? LastReminderAtUtc { get; set; }
}
