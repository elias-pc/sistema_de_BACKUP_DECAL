using System;
using System.Collections.Generic;
using System.Runtime.Serialization;

namespace BackupOffice.Contracts
{
    [DataContract]
    public sealed class AgentEnrollmentRequest
    {
        [DataMember(Order = 1)] public string EnrollmentCode { get; set; } = string.Empty;
        [DataMember(Order = 2)] public string MachineName { get; set; } = string.Empty;
        [DataMember(Order = 3)] public string DisplayName { get; set; } = string.Empty;
        [DataMember(Order = 4)] public string WindowsUser { get; set; } = string.Empty;
        [DataMember(Order = 5)] public string AgentVersion { get; set; } = string.Empty;
        [DataMember(Order = 6)] public string OperatingSystem { get; set; } = string.Empty;
    }

    [DataContract]
    public sealed class AgentEnrollmentResponse
    {
        [DataMember(Order = 1)] public Guid DeviceId { get; set; }
        [DataMember(Order = 2)] public string AgentToken { get; set; } = string.Empty;
        [DataMember(Order = 3)] public int HeartbeatSeconds { get; set; }
        [DataMember(Order = 4)] public int CommandPollSeconds { get; set; }
    }

    [DataContract]
    public sealed class AgentHeartbeatRequest
    {
        [DataMember(Order = 1)] public DateTimeOffset SentAtUtc { get; set; }
        [DataMember(Order = 2)] public string IpAddress { get; set; } = string.Empty;
        [DataMember(Order = 3)] public string AgentVersion { get; set; } = string.Empty;
        [DataMember(Order = 4)] public bool OutlookRunning { get; set; }
        [DataMember(Order = 5)] public bool DesktopFound { get; set; }
        [DataMember(Order = 6)] public bool PstFound { get; set; }
        [DataMember(Order = 7)] public long LocalFreeBytes { get; set; }
        [DataMember(Order = 8)] public string CurrentState { get; set; } = AgentStates.Connected;
    }

    [DataContract]
    public sealed class AgentCommandDto
    {
        [DataMember(Order = 1)] public Guid CommandId { get; set; }
        [DataMember(Order = 2)] public string CommandType { get; set; } = string.Empty;
        [DataMember(Order = 3)] public string PayloadJson { get; set; } = "{}";
        [DataMember(Order = 4)] public DateTimeOffset CreatedAtUtc { get; set; }
    }

    [DataContract]
    public sealed class AgentCommandResult
    {
        [DataMember(Order = 1)] public Guid CommandId { get; set; }
        [DataMember(Order = 2)] public bool Succeeded { get; set; }
        [DataMember(Order = 3)] public string Message { get; set; } = string.Empty;
        [DataMember(Order = 4)] public DateTimeOffset CompletedAtUtc { get; set; }
    }

    [DataContract]
    public sealed class DeviceStatusDto
    {
        [DataMember(Order = 1)] public Guid DeviceId { get; set; }
        [DataMember(Order = 2)] public string MachineName { get; set; } = string.Empty;
        [DataMember(Order = 3)] public string DisplayName { get; set; } = string.Empty;
        [DataMember(Order = 4)] public string WindowsUser { get; set; } = string.Empty;
        [DataMember(Order = 5)] public string IpAddress { get; set; } = string.Empty;
        [DataMember(Order = 6)] public string AgentVersion { get; set; } = string.Empty;
        [DataMember(Order = 7)] public DateTimeOffset? LastHeartbeatUtc { get; set; }
        [DataMember(Order = 8)] public bool IsActive { get; set; }
        [DataMember(Order = 9)] public bool IsOnline { get; set; }
        [DataMember(Order = 10)] public bool OutlookRunning { get; set; }
        [DataMember(Order = 11)] public bool DesktopFound { get; set; }
        [DataMember(Order = 12)] public bool PstFound { get; set; }
        [DataMember(Order = 13)] public string CurrentState { get; set; } = AgentStates.Offline;
    }

    public static class AgentStates
    {
        public const string Offline = "Offline";
        public const string Connected = "Connected";
        public const string Ready = "Ready";
        public const string Warning = "Warning";
        public const string Preparing = "Preparing";
        public const string ClosingOutlook = "ClosingOutlook";
        public const string Scanning = "Scanning";
        public const string Uploading = "Uploading";
        public const string Verifying = "Verifying";
        public const string WaitingRetry = "WaitingRetry";
        public const string Succeeded = "Succeeded";
        public const string Failed = "Failed";
        public const string ShuttingDown = "ShuttingDown";
    }

    public static class AgentCommandTypes
    {
        public const string CheckReadiness = "CheckReadiness";
        public const string ShowReminder = "ShowReminder";
        public const string StartBackup = "StartBackup";
        public const string CloseOutlook = "CloseOutlook";
        public const string Shutdown = "Shutdown";
    }
}
