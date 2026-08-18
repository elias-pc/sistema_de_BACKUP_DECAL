namespace BackupOffice.Contracts
{
    public static class ApiConstants
    {
        public const string VersionPrefix = "/api/v1";
        public const string AgentTokenHeader = "X-Backup-Agent-Token";
        public const int DefaultHeartbeatSeconds = 30;
        public const int DefaultCommandPollSeconds = 15;
    }
}
