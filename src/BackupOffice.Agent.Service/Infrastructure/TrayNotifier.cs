using System;
using System.IO;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading;
using System.Threading.Tasks;

namespace BackupOffice.Agent.Service.Infrastructure
{
    public sealed class TrayNotifier
    {
        public const string PipeName = "BackupOffice.Notifications";

        public async Task<bool> NotifyAsync(string message, CancellationToken cancellationToken)
        {
            var security = new PipeSecurity();
            security.AddAccessRule(new PipeAccessRule(
                new SecurityIdentifier(WellKnownSidType.AuthenticatedUserSid, null),
                PipeAccessRights.Read,
                AccessControlType.Allow));

            using (var pipe = new NamedPipeServerStream(
                PipeName,
                PipeDirection.Out,
                1,
                PipeTransmissionMode.Message,
                PipeOptions.Asynchronous,
                0,
                0,
                security))
            {
                var connected = Task.Factory.FromAsync(
                    pipe.BeginWaitForConnection,
                    pipe.EndWaitForConnection,
                    null);
                var completed = await Task.WhenAny(
                    connected,
                    Task.Delay(TimeSpan.FromSeconds(20), cancellationToken)).ConfigureAwait(false);
                if (completed != connected)
                {
                    return false;
                }

                await connected.ConfigureAwait(false);
                using (var writer = new StreamWriter(pipe) { AutoFlush = true })
                {
                    await writer.WriteLineAsync(message).ConfigureAwait(false);
                }

                return true;
            }
        }
    }
}
