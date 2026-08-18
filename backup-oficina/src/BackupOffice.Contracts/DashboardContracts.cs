using System;
using System.Runtime.Serialization;

namespace BackupOffice.Contracts
{
    [DataContract]
    public sealed class BackupJobSummaryDto
    {
        [DataMember(Order = 1)] public Guid JobId { get; set; }
        [DataMember(Order = 2)] public string SnapshotDate { get; set; } = string.Empty;
        [DataMember(Order = 3)] public string TriggerType { get; set; } = string.Empty;
        [DataMember(Order = 4)] public string Status { get; set; } = string.Empty;
        [DataMember(Order = 5)] public DateTimeOffset CreatedAtUtc { get; set; }
        [DataMember(Order = 6)] public DateTimeOffset? CompletedAtUtc { get; set; }
        [DataMember(Order = 7)] public int DeviceCount { get; set; }
        [DataMember(Order = 8)] public int SucceededCount { get; set; }
        [DataMember(Order = 9)] public int FailedCount { get; set; }
        [DataMember(Order = 10)] public long TotalBytes { get; set; }
    }

    [DataContract]
    public sealed class AlertDto
    {
        [DataMember(Order = 1)] public Guid AlertId { get; set; }
        [DataMember(Order = 2)] public Guid? DeviceId { get; set; }
        [DataMember(Order = 3)] public string DeviceName { get; set; } = string.Empty;
        [DataMember(Order = 4)] public string Severity { get; set; } = string.Empty;
        [DataMember(Order = 5)] public string Title { get; set; } = string.Empty;
        [DataMember(Order = 6)] public string Message { get; set; } = string.Empty;
        [DataMember(Order = 7)] public DateTimeOffset CreatedAtUtc { get; set; }
        [DataMember(Order = 8)] public bool Acknowledged { get; set; }
        [DataMember(Order = 9)] public bool EmailSent { get; set; }
    }
}
