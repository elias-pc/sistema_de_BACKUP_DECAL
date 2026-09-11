using BackupOffice.Agent.Service.Configuration;
using BackupOffice.Agent.Service.Infrastructure;
using BackupOffice.Contracts;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace BackupOffice.Agent.Service
{
    public sealed class AgentWorker : IDisposable
    {
        private AgentSettings settings;
        private JsonHttpClient api;
        private CancellationTokenSource? cancellation;
        private Task? heartbeatTask;
        private Task? commandTask;
        private readonly TrayNotifier trayNotifier = new TrayNotifier();
        private readonly SemaphoreSlim enrollmentLock = new SemaphoreSlim(1, 1);

        public AgentWorker()
        {
            settings = AgentSettings.Load();
            api = new JsonHttpClient(settings);
        }

        public void Start()
        {
            cancellation = new CancellationTokenSource();
            heartbeatTask = RunHeartbeatLoopAsync(cancellation.Token);
            commandTask = RunCommandLoopAsync(cancellation.Token);
            AgentLog.Write("Servicio del agente iniciado.");
        }

        public void Stop()
        {
            if (cancellation == null)
            {
                return;
            }

            cancellation.Cancel();
            try
            {
                Task.WaitAll(
                    new[] { heartbeatTask ?? Task.CompletedTask, commandTask ?? Task.CompletedTask },
                    TimeSpan.FromSeconds(15));
            }
            catch (AggregateException exception)
            {
                AgentLog.Write("Detención con tareas pendientes: " + exception.Flatten().Message);
            }

            AgentLog.Write("Servicio del agente detenido.");
        }

        private async Task EnsureEnrolledAsync(CancellationToken cancellationToken)
        {
            if (settings.DeviceId.HasValue && !string.IsNullOrWhiteSpace(settings.GetAgentToken()))
            {
                return;
            }

            await enrollmentLock.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                if (settings.DeviceId.HasValue && !string.IsNullOrWhiteSpace(settings.GetAgentToken()))
                {
                    return;
                }

                if (string.IsNullOrWhiteSpace(settings.EnrollmentCode))
                {
                    throw new InvalidOperationException("El agente no tiene un código de vinculación configurado.");
                }

                var response = await api.PostAsync<AgentEnrollmentRequest, AgentEnrollmentResponse>(
                    "agents/enroll",
                    new AgentEnrollmentRequest
                    {
                        EnrollmentCode = settings.EnrollmentCode,
                        MachineName = Environment.MachineName,
                        DisplayName = settings.DisplayName,
                        WindowsUser = settings.WindowsUser,
                        AgentVersion = Assembly.GetExecutingAssembly().GetName().Version.ToString(),
                        OperatingSystem = Environment.OSVersion.VersionString
                    },
                    string.Empty,
                    cancellationToken).ConfigureAwait(false);

                settings.DeviceId = response.DeviceId;
                settings.SetAgentToken(response.AgentToken);
                settings.EnrollmentCode = string.Empty;
                settings.HeartbeatSeconds = response.HeartbeatSeconds;
                settings.CommandPollSeconds = response.CommandPollSeconds;
                settings.Save();
                AgentLog.Write("Agente vinculado como " + response.DeviceId + ".");
            }
            finally
            {
                enrollmentLock.Release();
            }
        }

        private async Task RunHeartbeatLoopAsync(CancellationToken cancellationToken)
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                try
                {
                    await EnsureEnrolledAsync(cancellationToken).ConfigureAwait(false);
                    var state = InspectLocalState();
                    await api.PostAsync(
                        "agents/" + settings.DeviceId + "/heartbeat",
                        state,
                        settings.GetAgentToken(),
                        cancellationToken).ConfigureAwait(false);
                }
                catch (Exception exception)
                {
                    AgentLog.Write("Heartbeat fallido: " + exception.Message);
                }

                await DelayAsync(settings.HeartbeatSeconds, cancellationToken).ConfigureAwait(false);
            }
        }

        private async Task RunCommandLoopAsync(CancellationToken cancellationToken)
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                try
                {
                    await EnsureEnrolledAsync(cancellationToken).ConfigureAwait(false);
                    var command = await api.GetAsync<AgentCommandDto>(
                        "agents/" + settings.DeviceId + "/commands/next",
                        settings.GetAgentToken(),
                        cancellationToken).ConfigureAwait(false);
                    if (command != null)
                    {
                        var result = await ExecuteCommandAsync(command, cancellationToken).ConfigureAwait(false);
                        await api.PostAsync(
                            "agents/" + settings.DeviceId + "/commands/result",
                            result,
                            settings.GetAgentToken(),
                            cancellationToken).ConfigureAwait(false);
                    }
                }
                catch (Exception exception)
                {
                    AgentLog.Write("Consulta de órdenes fallida: " + exception.Message);
                }

                await DelayAsync(settings.CommandPollSeconds, cancellationToken).ConfigureAwait(false);
            }
        }

        private async Task<AgentCommandResult> ExecuteCommandAsync(
            AgentCommandDto command,
            CancellationToken cancellationToken)
        {
            try
            {
                AgentLog.Write("Ejecutando orden " + command.CommandType + ".");
                switch (command.CommandType)
                {
                    case AgentCommandTypes.CheckReadiness:
                        var state = InspectLocalState();
                        return Complete(command, state.DesktopFound && state.PstFound,
                            "Escritorio=" + state.DesktopFound + ", PST=" + state.PstFound +
                            ", Outlook=" + state.OutlookRunning);

                    case AgentCommandTypes.ShowReminder:
                        var displayed = await trayNotifier.NotifyAsync("ShowReminder", cancellationToken)
                            .ConfigureAwait(false);
                        return Complete(command, displayed, displayed
                            ? "Recordatorio mostrado al usuario."
                            : "No se encontró una sesión de usuario para mostrar el recordatorio.");

                    case AgentCommandTypes.CloseOutlook:
                        var closed = await CloseOutlookAsync(cancellationToken).ConfigureAwait(false);
                        return Complete(command, closed, closed
                            ? "Outlook cerrado correctamente."
                            : "Outlook continúa abierto.");

                    case AgentCommandTypes.Shutdown:
                        Process.Start(new ProcessStartInfo
                        {
                            FileName = "shutdown.exe",
                            Arguments = "/s /t 60 /c \"Respaldo verificado. El equipo se apagará en 60 segundos.\"",
                            UseShellExecute = false,
                            CreateNoWindow = true
                        });
                        return Complete(command, true, "Apagado programado.");

                    case AgentCommandTypes.StartBackup:
                        var payload = DeserializePayload<StartBackupCommandPayload>(command.PayloadJson);
                        return await ExecuteBackupAsync(command, payload, cancellationToken).ConfigureAwait(false);

                    default:
                        return Complete(command, false, "Orden no reconocida.");
                }
            }
            catch (Exception exception)
            {
                return Complete(command, false, exception.Message);
            }
        }

        private async Task<AgentCommandResult> ExecuteBackupAsync(
            AgentCommandDto command,
            StartBackupCommandPayload payload,
            CancellationToken cancellationToken)
        {
            var outlookClosed = await CloseOutlookAsync(cancellationToken).ConfigureAwait(false);
            if (!outlookClosed)
            {
                return Complete(command, false, "No se pudo cerrar Outlook.");
            }

            var localFiles = BuildLocalFileList();
            if (!localFiles.Any(x => x.SourceKind == BackupSourceKinds.Desktop) ||
                !localFiles.Any(x => x.SourceKind == BackupSourceKinds.OutlookPst))
            {
                return Complete(command, false, "No se encontraron Escritorio y PST para el respaldo.");
            }

            var manifest = new BackupManifestRequest
            {
                AttemptId = payload.AttemptId,
                ProtocolVersion = settings.EnableIncrementalBackup ? 2 : 1
            };
            foreach (var localFile in localFiles)
            {
                cancellationToken.ThrowIfCancellationRequested();
                localFile.Sha256 = ComputeSha256(localFile.AbsolutePath);
                var info = new FileInfo(localFile.AbsolutePath);
                manifest.Files.Add(new BackupFileManifestItem
                {
                    SourceKind = localFile.SourceKind,
                    RelativePath = localFile.RelativePath,
                    SizeBytes = info.Length,
                    LastWriteTimeUtc = new DateTimeOffset(info.LastWriteTimeUtc, TimeSpan.Zero),
                    Sha256 = localFile.Sha256
                });
            }

            var basePath = "agents/" + settings.DeviceId + "/attempts/" + payload.AttemptId;
            var response = await api.PostAsync<BackupManifestRequest, BackupManifestResponse>(
                basePath + "/manifest",
                manifest,
                settings.GetAgentToken(),
                cancellationToken).ConfigureAwait(false);

            var lookup = localFiles.ToDictionary(
                file => file.SourceKind + "|" + file.RelativePath,
                StringComparer.OrdinalIgnoreCase);
            foreach (var upload in response.FilesToUpload)
            {
                cancellationToken.ThrowIfCancellationRequested();
                LocalBackupFile localFile;
                if (!lookup.TryGetValue(upload.SourceKind + "|" + upload.RelativePath, out localFile))
                {
                    throw new FileNotFoundException("El servidor solicitó un archivo que ya no está disponible.");
                }

                await UploadFileAsync(basePath, upload, localFile.AbsolutePath, cancellationToken)
                    .ConfigureAwait(false);
            }

            var totalBytes = manifest.Files.Sum(x => x.SizeBytes);
            await api.PostAsync(
                basePath + "/complete",
                new CompleteBackupAttemptRequest
                {
                    Succeeded = true,
                    Message = "Archivos transferidos y verificados.",
                    TotalBytes = totalBytes,
                    TotalFiles = manifest.Files.Count
                },
                settings.GetAgentToken(),
                cancellationToken).ConfigureAwait(false);
            return Complete(command, true,
                "Respaldo verificado. Archivos=" + manifest.Files.Count + ", Bytes=" + totalBytes + ".");
        }

        private async Task UploadFileAsync(
            string attemptBasePath,
            FileUploadInstruction instruction,
            string absolutePath,
            CancellationToken cancellationToken)
        {
            var filePath = attemptBasePath + "/files/" + instruction.FileId;
            var status = await api.GetAsync<FileUploadStatus>(
                filePath + "/status",
                settings.GetAgentToken(),
                cancellationToken).ConfigureAwait(false);
            var nextChunk = status == null ? instruction.NextChunkIndex : status.NextChunkIndex;

            using (var stream = new FileStream(
                absolutePath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                instruction.ChunkSizeBytes,
                FileOptions.SequentialScan))
            {
                stream.Position = (long)nextChunk * instruction.ChunkSizeBytes;
                var buffer = new byte[instruction.ChunkSizeBytes];
                while (stream.Position < stream.Length)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var read = await stream.ReadAsync(buffer, 0, buffer.Length, cancellationToken)
                        .ConfigureAwait(false);
                    if (read == 0)
                    {
                        break;
                    }

                    status = await api.PutChunkAsync(
                        filePath + "/chunks/" + nextChunk,
                        buffer,
                        read,
                        settings.GetAgentToken(),
                        cancellationToken).ConfigureAwait(false);
                    nextChunk = status.NextChunkIndex;
                }
            }

            await api.PostAsync(
                filePath + "/complete",
                new FileUploadStatus(),
                settings.GetAgentToken(),
                cancellationToken).ConfigureAwait(false);
        }

        private List<LocalBackupFile> BuildLocalFileList()
        {
            var profile = GetProfilePath(settings.WindowsUser);
            var result = new List<LocalBackupFile>();
            var desktopRoots = new[]
            {
                Path.Combine(profile, "Desktop"),
                Path.Combine(profile, "OneDrive", "Desktop"),
                Path.Combine(profile, "OneDrive", "Escritorio")
            };
            var desktopRoot = desktopRoots.FirstOrDefault(Directory.Exists);
            if (desktopRoot != null)
            {
                result.AddRange(EnumerateSafeFiles(desktopRoot, null).Select(path => new LocalBackupFile
                {
                    SourceKind = BackupSourceKinds.Desktop,
                    RelativePath = MakeRelativePath(desktopRoot, path),
                    AbsolutePath = path
                }));
            }

            foreach (var pstRoot in GetPstDirectories(profile).Where(Directory.Exists))
            {
                result.AddRange(EnumerateSafeFiles(pstRoot, ".pst").Select(path => new LocalBackupFile
                {
                    SourceKind = BackupSourceKinds.OutlookPst,
                    RelativePath = MakeRelativePath(pstRoot, path),
                    AbsolutePath = path
                }));
            }

            return result
                .GroupBy(x => x.AbsolutePath, StringComparer.OrdinalIgnoreCase)
                .Select(x => x.First())
                .ToList();
        }

        private static IEnumerable<string> EnumerateSafeFiles(string root, string? extension)
        {
            var pending = new Stack<string>();
            pending.Push(root);
            while (pending.Count > 0)
            {
                var directory = pending.Pop();
                IEnumerable<string> files;
                IEnumerable<string> directories;
                try
                {
                    files = Directory.EnumerateFiles(directory).ToArray();
                    directories = Directory.EnumerateDirectories(directory).ToArray();
                }
                catch (UnauthorizedAccessException)
                {
                    continue;
                }
                catch (IOException)
                {
                    continue;
                }

                foreach (var file in files)
                {
                    if (extension == null || string.Equals(Path.GetExtension(file), extension, StringComparison.OrdinalIgnoreCase))
                    {
                        yield return file;
                    }
                }

                foreach (var child in directories)
                {
                    try
                    {
                        if ((File.GetAttributes(child) & FileAttributes.ReparsePoint) == 0)
                        {
                            pending.Push(child);
                        }
                    }
                    catch (IOException)
                    {
                        // La carpeta dejó de estar disponible durante el recorrido.
                    }
                }
            }
        }

        private static string MakeRelativePath(string root, string path)
        {
            var prefix = root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) +
                         Path.DirectorySeparatorChar;
            if (!path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("No se pudo crear la ruta relativa del archivo.");
            }

            return path.Substring(prefix.Length);
        }

        private static string ComputeSha256(string path)
        {
            using (var algorithm = SHA256.Create())
            using (var stream = new FileStream(
                path,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                1024 * 1024,
                FileOptions.SequentialScan))
            {
                return BitConverter.ToString(algorithm.ComputeHash(stream)).Replace("-", string.Empty);
            }
        }

        private static T DeserializePayload<T>(string json)
        {
            return JsonSerializer.Deserialize<T>(json)
                ?? throw new InvalidDataException("La orden recibida contiene JSON inválido.");
        }

        private AgentHeartbeatRequest InspectLocalState()
        {
            var profile = GetProfilePath(settings.WindowsUser);
            var desktopDirectories = new[]
            {
                Path.Combine(profile, "Desktop"),
                Path.Combine(profile, "OneDrive", "Desktop"),
                Path.Combine(profile, "OneDrive", "Escritorio")
            };
            var desktopFound = desktopDirectories.Any(Directory.Exists);
            var pstDirectories = GetPstDirectories(profile);
            var pstFound = pstDirectories.Any(path =>
                Directory.Exists(path) && Directory.EnumerateFiles(path, "*.pst", SearchOption.AllDirectories).Any());
            var driveRoot = Path.GetPathRoot(profile);
            var freeBytes = string.IsNullOrWhiteSpace(driveRoot) ? 0 : new DriveInfo(driveRoot).AvailableFreeSpace;
            var outlookRunning = Process.GetProcessesByName("OUTLOOK").Length > 0;

            return new AgentHeartbeatRequest
            {
                SentAtUtc = DateTimeOffset.UtcNow,
                IpAddress = GetLocalIpAddress(),
                AgentVersion = Assembly.GetExecutingAssembly().GetName().Version.ToString(),
                OutlookRunning = outlookRunning,
                DesktopFound = desktopFound,
                PstFound = pstFound,
                LocalFreeBytes = freeBytes,
                CurrentState = desktopFound && pstFound
                    ? AgentStates.Ready
                    : AgentStates.Warning
            };
        }

        private static string GetProfilePath(string windowsUser)
        {
            if (string.IsNullOrWhiteSpace(windowsUser) ||
                windowsUser.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                windowsUser.Contains("\\") ||
                windowsUser.Contains("/"))
            {
                throw new InvalidOperationException("El usuario configurado no es válido.");
            }

            var systemDrive = Environment.GetEnvironmentVariable("SystemDrive") ?? "C:";
            return Path.Combine(systemDrive + Path.DirectorySeparatorChar, "Users", windowsUser);
        }

        private static IEnumerable<string> GetPstDirectories(string profile)
        {
            yield return Path.Combine(profile, "Documents", "Outlook Files");
            yield return Path.Combine(profile, "Documentos", "Archivos de Outlook");
            yield return Path.Combine(profile, "AppData", "Local", "Microsoft", "Outlook");
        }

        private static async Task<bool> CloseOutlookAsync(CancellationToken cancellationToken)
        {
            var processes = Process.GetProcessesByName("OUTLOOK");
            foreach (var process in processes)
            {
                process.CloseMainWindow();
            }

            await Task.Delay(TimeSpan.FromSeconds(30), cancellationToken).ConfigureAwait(false);
            processes = Process.GetProcessesByName("OUTLOOK");
            foreach (var process in processes)
            {
                process.Kill();
                process.WaitForExit(10000);
            }

            return Process.GetProcessesByName("OUTLOOK").Length == 0;
        }

        private static string GetLocalIpAddress()
        {
            return Dns.GetHostAddresses(Dns.GetHostName())
                .FirstOrDefault(address => address.AddressFamily == AddressFamily.InterNetwork &&
                                           !IPAddress.IsLoopback(address))
                ?.ToString() ?? string.Empty;
        }

        private static AgentCommandResult Complete(AgentCommandDto command, bool success, string message)
        {
            return new AgentCommandResult
            {
                CommandId = command.CommandId,
                Succeeded = success,
                Message = message,
                CompletedAtUtc = DateTimeOffset.UtcNow
            };
        }

        private static async Task DelayAsync(int seconds, CancellationToken cancellationToken)
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(Math.Max(5, seconds)), cancellationToken).ConfigureAwait(false);
            }
            catch (TaskCanceledException)
            {
                // Detención normal del servicio.
            }
        }

        public void Dispose()
        {
            Stop();
            api.Dispose();
            cancellation?.Dispose();
            enrollmentLock.Dispose();
        }

        private sealed class LocalBackupFile
        {
            public string SourceKind { get; set; } = string.Empty;
            public string RelativePath { get; set; } = string.Empty;
            public string AbsolutePath { get; set; } = string.Empty;
            public string Sha256 { get; set; } = string.Empty;
        }
    }
}
