using System;
using System.Collections.Generic;
using System.Runtime.Serialization;

namespace BackupOffice.Contracts
{
    [DataContract]
    public sealed class StartBackupCommandPayload
    {
        [DataMember(Order = 1)] public Guid JobId { get; set; }
        [DataMember(Order = 2)] public Guid AttemptId { get; set; }
        [DataMember(Order = 3)] public string SnapshotDate { get; set; } = string.Empty;
        [DataMember(Order = 4)] public int AttemptNumber { get; set; }
    }

    [DataContract]
    public sealed class BackupManifestRequest
    {
        [DataMember(Order = 1)] public Guid AttemptId { get; set; }
        [DataMember(Order = 2)] public List<BackupFileManifestItem> Files { get; set; } = new List<BackupFileManifestItem>();
        [DataMember(Order = 3)] public int ProtocolVersion { get; set; } = 1;
    }

    [DataContract]
    public sealed class BackupFileManifestItem
    {
        [DataMember(Order = 1)] public string SourceKind { get; set; } = string.Empty;
        [DataMember(Order = 2)] public string RelativePath { get; set; } = string.Empty;
        [DataMember(Order = 3)] public long SizeBytes { get; set; }
        [DataMember(Order = 4)] public DateTimeOffset LastWriteTimeUtc { get; set; }
        [DataMember(Order = 5)] public string Sha256 { get; set; } = string.Empty;
    }

    [DataContract]
    public sealed class BackupManifestResponse
    {
        [DataMember(Order = 1)] public List<FileUploadInstruction> FilesToUpload { get; set; } = new List<FileUploadInstruction>();
        [DataMember(Order = 2)] public int ReusedFileCount { get; set; }
    }

    [DataContract]
    public sealed class FileUploadInstruction
    {
        [DataMember(Order = 1)] public Guid FileId { get; set; }
        [DataMember(Order = 2)] public string SourceKind { get; set; } = string.Empty;
        [DataMember(Order = 3)] public string RelativePath { get; set; } = string.Empty;
        [DataMember(Order = 4)] public int ChunkSizeBytes { get; set; }
        [DataMember(Order = 5)] public int NextChunkIndex { get; set; }
    }

    [DataContract]
    public sealed class FileUploadStatus
    {
        [DataMember(Order = 1)] public Guid FileId { get; set; }
        [DataMember(Order = 2)] public int NextChunkIndex { get; set; }
        [DataMember(Order = 3)] public long ReceivedBytes { get; set; }
        [DataMember(Order = 4)] public bool IsComplete { get; set; }
    }

    [DataContract]
    public sealed class BackupChunkDescriptor
    {
        [DataMember(Order = 1)] public int ChunkIndex { get; set; }
        [DataMember(Order = 2)] public long OffsetBytes { get; set; }
        [DataMember(Order = 3)] public int LengthBytes { get; set; }
        [DataMember(Order = 4)] public string Sha256 { get; set; } = string.Empty;
    }

    [DataContract]
    public sealed class CompleteBackupAttemptRequest
    {
        [DataMember(Order = 1)] public bool Succeeded { get; set; }
        [DataMember(Order = 2)] public string Message { get; set; } = string.Empty;
        [DataMember(Order = 3)] public long TotalBytes { get; set; }
        [DataMember(Order = 4)] public int TotalFiles { get; set; }
    }

    public static class BackupSourceKinds
    {
        public const string Desktop = "Desktop";
        public const string OutlookPst = "OutlookPst";
    }
}
