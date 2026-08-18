using System.Windows;
using System;
using System.IO;
using System.IO.Pipes;
using System.Threading.Tasks;

namespace BackupOffice.Agent.Tray
{
    public partial class App : Application
    {
        private const string PipeName = "BackupOffice.Notifications";

        private void Application_Startup(object sender, StartupEventArgs e)
        {
            if (e.Args.Length == 0 || Array.IndexOf(e.Args, "--background") < 0)
            {
                ShutdownMode = ShutdownMode.OnLastWindowClose;
                new ReminderWindow().Show();
                return;
            }

            _ = ListenAsync();
        }

        private async Task ListenAsync()
        {
            while (true)
            {
                try
                {
                    using (var pipe = new NamedPipeClientStream(
                        ".",
                        PipeName,
                        PipeDirection.In,
                        PipeOptions.Asynchronous))
                    {
                        await Task.Run(() => pipe.Connect(5000));
                        using (var reader = new StreamReader(pipe))
                        {
                            var message = await reader.ReadLineAsync();
                            if (string.Equals(message, "ShowReminder", StringComparison.Ordinal))
                            {
                                await Dispatcher.InvokeAsync(() => new ReminderWindow().Show());
                            }
                        }
                    }
                }
                catch (TimeoutException)
                {
                    await Task.Delay(TimeSpan.FromSeconds(5));
                }
                catch (IOException)
                {
                    await Task.Delay(TimeSpan.FromSeconds(5));
                }
            }
        }
    }
}
