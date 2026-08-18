using System.ServiceProcess;

namespace BackupOffice.Agent.Service
{
    public sealed class AgentWindowsService : ServiceBase
    {
        private AgentWorker? worker;

        public AgentWindowsService()
        {
            ServiceName = "BackupOffice Agent";
            CanStop = true;
            AutoLog = true;
        }

        protected override void OnStart(string[] args)
        {
            worker = new AgentWorker();
            worker.Start();
        }

        protected override void OnStop()
        {
            worker?.Dispose();
            worker = null;
        }
    }
}
