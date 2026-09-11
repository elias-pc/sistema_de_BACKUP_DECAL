using System;
using System.IO;

namespace BackupOffice.Agent.Service.Infrastructure
{
    public static class AgentLog
    {
        private static readonly object Sync = new object();

        public static void Write(string message)
        {
            lock (Sync)
            {
                var directory = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                    "BackupOffice",
                    "Agent",
                    "Logs");
                Directory.CreateDirectory(directory);
                var path = Path.Combine(directory, DateTime.Now.ToString("yyyy-MM") + ".log");
                File.AppendAllText(path, DateTimeOffset.Now.ToString("O") + " " + message + Environment.NewLine);
            }
        }
    }
}
