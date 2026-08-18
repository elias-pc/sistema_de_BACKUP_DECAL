using System;
using System.ServiceProcess;

namespace BackupOffice.Agent.Service
{
    internal static class Program
    {
        private static void Main()
        {
            if (!Environment.UserInteractive)
            {
                ServiceBase.Run(new AgentWindowsService());
                return;
            }

            Console.WriteLine("BackupOffice Agent en modo de diagnóstico. Presiona Enter para detener.");
            using (var worker = new AgentWorker())
            {
                worker.Start();
                Console.ReadLine();
            }
        }
    }
}
