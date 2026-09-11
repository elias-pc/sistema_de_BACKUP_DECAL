using System;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text;

namespace BackupOffice.Agent.Service.Configuration
{
    [DataContract]
    public sealed class AgentSettings
    {
        [DataMember(Order = 1)] public string ServerBaseUrl { get; set; } = "https://backup-server:7443";
        [DataMember(Order = 2)] public string EnrollmentCode { get; set; } = string.Empty;
        [DataMember(Order = 3)] public string DisplayName { get; set; } = Environment.MachineName;
        [DataMember(Order = 4)] public string WindowsUser { get; set; } = Environment.UserName;
        [DataMember(Order = 5)] public Guid? DeviceId { get; set; }
        [DataMember(Order = 6)] public string ProtectedAgentToken { get; set; } = string.Empty;
        [DataMember(Order = 7)] public int HeartbeatSeconds { get; set; } = 30;
        [DataMember(Order = 8)] public int CommandPollSeconds { get; set; } = 15;
        [DataMember(Order = 9)] public string ServerCertificateThumbprint { get; set; } = string.Empty;
        [DataMember(Order = 10)] public bool EnableIncrementalBackup { get; set; }

        public static string SettingsDirectory => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            "BackupOffice",
            "Agent");

        public static string SettingsPath => Path.Combine(SettingsDirectory, "agent.json");

        public static AgentSettings Load()
        {
            Directory.CreateDirectory(SettingsDirectory);
            if (!File.Exists(SettingsPath))
            {
                var initial = new AgentSettings();
                initial.Save();
                return initial;
            }

            var bytes = File.ReadAllBytes(SettingsPath);
            var offset = bytes.Length >= 3 &&
                         bytes[0] == 0xEF &&
                         bytes[1] == 0xBB &&
                         bytes[2] == 0xBF
                ? 3
                : 0;
            using (var stream = new MemoryStream(bytes, offset, bytes.Length - offset, false))
            {
                var serializer = new DataContractJsonSerializer(typeof(AgentSettings));
                return (AgentSettings)serializer.ReadObject(stream);
            }
        }

        public void Save()
        {
            Directory.CreateDirectory(SettingsDirectory);
            var temporary = SettingsPath + ".tmp";
            using (var stream = File.Create(temporary))
            {
                var serializer = new DataContractJsonSerializer(typeof(AgentSettings));
                serializer.WriteObject(stream, this);
            }

            if (File.Exists(SettingsPath))
            {
                File.Replace(temporary, SettingsPath, null);
            }
            else
            {
                File.Move(temporary, SettingsPath);
            }
        }

        public void SetAgentToken(string token)
        {
            var plain = Encoding.UTF8.GetBytes(token);
            var protectedBytes = ProtectedData.Protect(plain, null, DataProtectionScope.LocalMachine);
            ProtectedAgentToken = Convert.ToBase64String(protectedBytes);
        }

        public string GetAgentToken()
        {
            if (string.IsNullOrWhiteSpace(ProtectedAgentToken))
            {
                return string.Empty;
            }

            var protectedBytes = Convert.FromBase64String(ProtectedAgentToken);
            var plain = ProtectedData.Unprotect(protectedBytes, null, DataProtectionScope.LocalMachine);
            return Encoding.UTF8.GetString(plain);
        }
    }
}
