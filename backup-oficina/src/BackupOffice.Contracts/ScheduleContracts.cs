using System;
using System.Runtime.Serialization;

namespace BackupOffice.Contracts
{
    [DataContract]
    public sealed class BackupScheduleDto
    {
        [DataMember(Order = 1)] public Guid ScheduleId { get; set; }
        [DataMember(Order = 2)] public DayOfWeek DayOfWeek { get; set; } = DayOfWeek.Friday;
        [DataMember(Order = 3)] public TimeSpan ReminderTime { get; set; } = new TimeSpan(17, 40, 0);
        [DataMember(Order = 4)] public TimeSpan StartTime { get; set; } = new TimeSpan(18, 15, 0);
        [DataMember(Order = 5)] public int RetryDelayMinutes { get; set; } = 30;
        [DataMember(Order = 6)] public TimeSpan CutoffTime { get; set; } = new TimeSpan(23, 30, 0);
        [DataMember(Order = 7)] public int MaxConcurrentDevices { get; set; } = 2;
        [DataMember(Order = 8)] public bool ShutdownAfterSuccess { get; set; } = true;
        [DataMember(Order = 9)] public bool LeaveOnAfterTwoFailures { get; set; } = true;
        [DataMember(Order = 10)] public bool IsEnabled { get; set; } = true;
    }
}
