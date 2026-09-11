using BackupOffice.Contracts;
using BackupOffice.Server.Desktop.Configuration;
using BackupOffice.Server.Desktop.Services;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace BackupOffice.Server.Desktop;

public partial class MainWindow : Window, INotifyPropertyChanged
{
    private readonly DispatcherTimer refreshTimer;
    private ServerApiClient api;
    private DesktopSettings settings;
    private DeviceStatusDto? selectedDevice;
    private BackupJobSummaryDto? selectedJob;
    private AlertDto? selectedAlert;
    private ScheduleDayOption? selectedScheduleDay;
    private Guid scheduleId;
    private int selectedPageIndex;
    private bool isRefreshing;
    private string pageTitle = "Resumen";
    private string pageSubtitle = "Estado en tiempo real de los equipos registrados";
    private string statusMessage = "Iniciando conexión con el servicio...";
    private string connectionLabel = "Comprobando...";
    private string serverBaseUrl;
    private string reminderTimeText = "17:40";
    private string startTimeText = "18:15";
    private string retryDelayText = "30";
    private string cutoffTimeText = "23:30";
    private string maxConcurrentDevicesText = "2";
    private bool scheduleEnabled = true;
    private bool shutdownAfterSuccess = true;
    private bool leaveOnAfterTwoFailures = true;

    public ObservableCollection<DeviceStatusDto> Devices { get; } = new();
    public ObservableCollection<BackupJobSummaryDto> Jobs { get; } = new();
    public ObservableCollection<AlertDto> Alerts { get; } = new();
    public ObservableCollection<ScheduleDayOption> ScheduleDays { get; } = new()
    {
        new(DayOfWeek.Monday, "Lunes"),
        new(DayOfWeek.Tuesday, "Martes"),
        new(DayOfWeek.Wednesday, "Miércoles"),
        new(DayOfWeek.Thursday, "Jueves"),
        new(DayOfWeek.Friday, "Viernes"),
        new(DayOfWeek.Saturday, "Sábado"),
        new(DayOfWeek.Sunday, "Domingo")
    };

    public DeviceStatusDto? SelectedDevice
    {
        get => selectedDevice;
        set => SetField(ref selectedDevice, value);
    }

    public BackupJobSummaryDto? SelectedJob
    {
        get => selectedJob;
        set => SetField(ref selectedJob, value);
    }

    public AlertDto? SelectedAlert
    {
        get => selectedAlert;
        set => SetField(ref selectedAlert, value);
    }

    public ScheduleDayOption? SelectedScheduleDay
    {
        get => selectedScheduleDay;
        set => SetField(ref selectedScheduleDay, value);
    }

    public int SelectedPageIndex
    {
        get => selectedPageIndex;
        set => SetField(ref selectedPageIndex, value);
    }

    public string PageTitle
    {
        get => pageTitle;
        set => SetField(ref pageTitle, value);
    }

    public string PageSubtitle
    {
        get => pageSubtitle;
        set => SetField(ref pageSubtitle, value);
    }

    public string StatusMessage
    {
        get => statusMessage;
        set => SetField(ref statusMessage, value);
    }

    public string ConnectionLabel
    {
        get => connectionLabel;
        set => SetField(ref connectionLabel, value);
    }

    public string ServerBaseUrl
    {
        get => serverBaseUrl;
        set => SetField(ref serverBaseUrl, value);
    }

    public string SettingsFilePath => DesktopSettings.SettingsPath;

    public string ReminderTimeText
    {
        get => reminderTimeText;
        set => SetField(ref reminderTimeText, value);
    }

    public string StartTimeText
    {
        get => startTimeText;
        set => SetField(ref startTimeText, value);
    }

    public string RetryDelayText
    {
        get => retryDelayText;
        set => SetField(ref retryDelayText, value);
    }

    public string CutoffTimeText
    {
        get => cutoffTimeText;
        set => SetField(ref cutoffTimeText, value);
    }

    public string MaxConcurrentDevicesText
    {
        get => maxConcurrentDevicesText;
        set => SetField(ref maxConcurrentDevicesText, value);
    }

    public bool ScheduleEnabled
    {
        get => scheduleEnabled;
        set => SetField(ref scheduleEnabled, value);
    }

    public bool ShutdownAfterSuccess
    {
        get => shutdownAfterSuccess;
        set => SetField(ref shutdownAfterSuccess, value);
    }

    public bool LeaveOnAfterTwoFailures
    {
        get => leaveOnAfterTwoFailures;
        set => SetField(ref leaveOnAfterTwoFailures, value);
    }

    public int ActiveCount => Devices.Count(x => x.IsActive);
    public int OnlineCount => Devices.Count(x => x.IsOnline);
    public int WarningCount => Devices.Count(
        x => x.IsActive && (!x.IsOnline || !x.DesktopFound || !x.PstFound));
    public int UnacknowledgedAlertCount => Alerts.Count(x => !x.Acknowledged);

    public MainWindow()
    {
        settings = DesktopSettings.Load();
        serverBaseUrl = settings.ServerBaseUrl;
        api = new ServerApiClient(settings);

        InitializeComponent();
        DataContext = this;

        refreshTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(15) };
        refreshTimer.Tick += async (_, _) => await RefreshAllAsync(includeSchedule: false);
        Loaded += async (_, _) =>
        {
            NavigateTo(0, "Resumen", "Estado en tiempo real de los equipos registrados", SummaryNavButton);
            await RefreshAllAsync(includeSchedule: true);
            refreshTimer.Start();
        };
        Closed += (_, _) =>
        {
            refreshTimer.Stop();
            api.Dispose();
        };
    }

    private async Task RefreshAllAsync(bool includeSchedule)
    {
        if (isRefreshing)
        {
            return;
        }

        isRefreshing = true;
        try
        {
            var devices = await api.GetDevicesAsync(CancellationToken.None);
            var jobs = await api.GetJobsAsync(CancellationToken.None);
            var alerts = await api.GetAlertsAsync(CancellationToken.None);

            ReplaceItems(Devices, devices);
            ReplaceItems(Jobs, jobs);
            ReplaceItems(Alerts, alerts);
            NotifyCounters();

            if (includeSchedule)
            {
                await RefreshScheduleAsync();
            }

            ConnectionLabel = await api.CheckHealthAsync(CancellationToken.None)
                ? "Conectado"
                : "Sin respuesta";
            StatusMessage = $"Actualizado: {DateTime.Now:G}";
        }
        catch (Exception exception)
        {
            ConnectionLabel = "Desconectado";
            StatusMessage = "No se pudo consultar el servicio: " + exception.Message;
        }
        finally
        {
            isRefreshing = false;
        }
    }

    private async Task RefreshDevicesAsync()
    {
        var devices = await api.GetDevicesAsync(CancellationToken.None);
        ReplaceItems(Devices, devices);
        NotifyCounters();
    }

    private async Task RefreshAlertsAsync()
    {
        var alerts = await api.GetAlertsAsync(CancellationToken.None);
        ReplaceItems(Alerts, alerts);
        OnPropertyChanged(nameof(UnacknowledgedAlertCount));
    }

    private async Task RefreshScheduleAsync()
    {
        var schedule = await api.GetScheduleAsync(CancellationToken.None);
        scheduleId = schedule.ScheduleId;
        SelectedScheduleDay = ScheduleDays.First(x => x.Value == schedule.DayOfWeek);
        ReminderTimeText = schedule.ReminderTime.ToString(@"hh\:mm");
        StartTimeText = schedule.StartTime.ToString(@"hh\:mm");
        RetryDelayText = schedule.RetryDelayMinutes.ToString();
        CutoffTimeText = schedule.CutoffTime.ToString(@"hh\:mm");
        MaxConcurrentDevicesText = schedule.MaxConcurrentDevices.ToString();
        ScheduleEnabled = schedule.IsEnabled;
        ShutdownAfterSuccess = schedule.ShutdownAfterSuccess;
        LeaveOnAfterTwoFailures = schedule.LeaveOnAfterTwoFailures;
    }

    private static void ReplaceItems<T>(ObservableCollection<T> target, IEnumerable<T> values)
    {
        target.Clear();
        foreach (var value in values)
        {
            target.Add(value);
        }
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e)
    {
        await RefreshAllAsync(includeSchedule: SelectedPageIndex == 2);
    }

    private async void CheckReadiness_Click(object sender, RoutedEventArgs e)
    {
        var targets = SelectedDevice is null
            ? Devices.Where(x => x.IsActive && x.IsOnline).ToList()
            : new List<DeviceStatusDto> { SelectedDevice };
        if (targets.Count == 0)
        {
            MessageBox.Show(
                "No hay equipos activos y conectados para comprobar.",
                "Backup Oficina",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        try
        {
            foreach (var device in targets)
            {
                await api.QueueCommandAsync(
                    device.DeviceId,
                    AgentCommandTypes.CheckReadiness,
                    CancellationToken.None);
            }

            StatusMessage = $"Comprobación solicitada para {targets.Count} equipo(s).";
        }
        catch (Exception exception)
        {
            StatusMessage = "No se pudo enviar la comprobación: " + exception.Message;
        }
    }

    private async void RunBackup_Click(object sender, RoutedEventArgs e)
    {
        var confirmation = MessageBox.Show(
            "¿Deseas iniciar un respaldo manual para todos los equipos activos?",
            "Backup Oficina",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);
        if (confirmation != MessageBoxResult.Yes)
        {
            return;
        }

        try
        {
            await api.CreateManualJobAsync(CancellationToken.None);
            StatusMessage = "Respaldo manual agregado a la cola.";
            await RefreshAllAsync(includeSchedule: false);
        }
        catch (Exception exception)
        {
            StatusMessage = "No se pudo iniciar el respaldo: " + exception.Message;
        }
    }

    private async void ToggleDeviceActive_Click(object sender, RoutedEventArgs e)
    {
        if (!TryGetSelectedDevice(out var device))
        {
            return;
        }

        try
        {
            await api.SetDeviceActiveAsync(device.DeviceId, !device.IsActive, CancellationToken.None);
            StatusMessage = device.IsActive
                ? $"{device.DisplayName} fue desactivado."
                : $"{device.DisplayName} fue activado.";
            await RefreshDevicesAsync();
        }
        catch (Exception exception)
        {
            StatusMessage = "No se pudo cambiar el estado del equipo: " + exception.Message;
        }
    }

    private async void SendReminder_Click(object sender, RoutedEventArgs e)
    {
        await SendSelectedDeviceCommandAsync(
            AgentCommandTypes.ShowReminder,
            "Recordatorio enviado al equipo seleccionado.");
    }

    private async void CloseOutlook_Click(object sender, RoutedEventArgs e)
    {
        if (!TryGetSelectedDevice(out var device))
        {
            return;
        }

        var confirmation = MessageBox.Show(
            $"¿Solicitar el cierre de Outlook en {device.DisplayName}?",
            "Backup Oficina",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);
        if (confirmation != MessageBoxResult.Yes)
        {
            return;
        }

        await SendSelectedDeviceCommandAsync(
            AgentCommandTypes.CloseOutlook,
            "Orden de cierre de Outlook enviada.");
    }

    private async Task SendSelectedDeviceCommandAsync(string commandType, string successMessage)
    {
        if (!TryGetSelectedDevice(out var device))
        {
            return;
        }

        try
        {
            await api.QueueCommandAsync(device.DeviceId, commandType, CancellationToken.None);
            StatusMessage = successMessage;
        }
        catch (Exception exception)
        {
            StatusMessage = "No se pudo enviar la orden: " + exception.Message;
        }
    }

    private async void SaveSchedule_Click(object sender, RoutedEventArgs e)
    {
        if (!TryBuildSchedule(out var schedule, out var error))
        {
            MessageBox.Show(error, "Programación inválida", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        try
        {
            await api.UpdateScheduleAsync(schedule, CancellationToken.None);
            scheduleId = schedule.ScheduleId;
            StatusMessage = "Programación guardada correctamente.";
        }
        catch (Exception exception)
        {
            StatusMessage = "No se pudo guardar la programación: " + exception.Message;
        }
    }

    private async void ReloadSchedule_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            await RefreshScheduleAsync();
            StatusMessage = "Programación recargada.";
        }
        catch (Exception exception)
        {
            StatusMessage = "No se pudo recargar la programación: " + exception.Message;
        }
    }

    private bool TryBuildSchedule(out BackupScheduleDto schedule, out string error)
    {
        schedule = new BackupScheduleDto();
        error = string.Empty;

        if (SelectedScheduleDay is null)
        {
            error = "Selecciona un día de ejecución.";
            return false;
        }

        if (!TryParseClock(ReminderTimeText, out var reminder) ||
            !TryParseClock(StartTimeText, out var start) ||
            !TryParseClock(CutoffTimeText, out var cutoff))
        {
            error = "Las horas deben utilizar el formato HH:mm, por ejemplo 18:15.";
            return false;
        }

        if (!int.TryParse(RetryDelayText, out var retryDelay) || retryDelay < 1 || retryDelay > 720)
        {
            error = "El segundo intento debe estar entre 1 y 720 minutos.";
            return false;
        }

        if (!int.TryParse(MaxConcurrentDevicesText, out var maxConcurrent) ||
            maxConcurrent < 1 || maxConcurrent > 32)
        {
            error = "Los equipos simultáneos deben estar entre 1 y 32.";
            return false;
        }

        schedule = new BackupScheduleDto
        {
            ScheduleId = scheduleId,
            DayOfWeek = SelectedScheduleDay.Value,
            ReminderTime = reminder,
            StartTime = start,
            RetryDelayMinutes = retryDelay,
            CutoffTime = cutoff,
            MaxConcurrentDevices = maxConcurrent,
            ShutdownAfterSuccess = ShutdownAfterSuccess,
            LeaveOnAfterTwoFailures = LeaveOnAfterTwoFailures,
            IsEnabled = ScheduleEnabled
        };
        return true;
    }

    private static bool TryParseClock(string value, out TimeSpan time)
    {
        return TimeSpan.TryParse(value, out time) && time >= TimeSpan.Zero && time < TimeSpan.FromDays(1);
    }

    private async void AcknowledgeAlert_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedAlert is null)
        {
            MessageBox.Show(
                "Selecciona una alerta.",
                "Backup Oficina",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        if (SelectedAlert.Acknowledged)
        {
            StatusMessage = "La alerta seleccionada ya fue revisada.";
            return;
        }

        try
        {
            await api.AcknowledgeAlertAsync(SelectedAlert.AlertId, CancellationToken.None);
            await RefreshAlertsAsync();
            StatusMessage = "Alerta marcada como revisada.";
        }
        catch (Exception exception)
        {
            StatusMessage = "No se pudo actualizar la alerta: " + exception.Message;
        }
    }

    private async void SaveSettings_Click(object sender, RoutedEventArgs e)
    {
        if (!TryValidateServerUrl(out var normalizedUrl))
        {
            return;
        }

        try
        {
            var newSettings = new DesktopSettings { ServerBaseUrl = normalizedUrl };
            newSettings.Save();
            api.Dispose();
            settings = newSettings;
            api = new ServerApiClient(settings);
            ServerBaseUrl = normalizedUrl;
            ConnectionLabel = "Configuración actualizada";
            StatusMessage = "Dirección del servicio guardada.";
            await TestConnectionAsync();
        }
        catch (Exception exception)
        {
            StatusMessage = "No se pudo guardar la configuración: " + exception.Message;
        }
    }

    private async void TestConnection_Click(object sender, RoutedEventArgs e)
    {
        if (!TryValidateServerUrl(out var normalizedUrl))
        {
            return;
        }

        if (!string.Equals(normalizedUrl, settings.ServerBaseUrl, StringComparison.OrdinalIgnoreCase))
        {
            StatusMessage = "Guarda la nueva dirección antes de probarla.";
            return;
        }

        await TestConnectionAsync();
    }

    private async Task TestConnectionAsync()
    {
        try
        {
            var healthy = await api.CheckHealthAsync(CancellationToken.None);
            ConnectionLabel = healthy ? "Conectado" : "Sin respuesta";
            StatusMessage = healthy
                ? "Conexión con el servicio verificada."
                : "El servicio respondió con un estado no válido.";
        }
        catch (Exception exception)
        {
            ConnectionLabel = "Desconectado";
            StatusMessage = "No se pudo conectar: " + exception.Message;
        }
    }

    private bool TryValidateServerUrl(out string normalizedUrl)
    {
        normalizedUrl = ServerBaseUrl.Trim().TrimEnd('/');
        if (!Uri.TryCreate(normalizedUrl, UriKind.Absolute, out var uri) ||
            uri.Scheme != Uri.UriSchemeHttps)
        {
            MessageBox.Show(
                "Ingresa una dirección HTTPS válida, por ejemplo https://localhost:7443.",
                "Configuración inválida",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return false;
        }

        return true;
    }

    private bool TryGetSelectedDevice(out DeviceStatusDto device)
    {
        if (SelectedDevice is null)
        {
            MessageBox.Show(
                "Selecciona un equipo en la tabla.",
                "Backup Oficina",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            device = null!;
            return false;
        }

        device = SelectedDevice;
        return true;
    }

    private void SummaryNav_Click(object sender, RoutedEventArgs e)
    {
        NavigateTo(0, "Resumen", "Estado en tiempo real de los equipos registrados", SummaryNavButton);
    }

    private void DevicesNav_Click(object sender, RoutedEventArgs e)
    {
        NavigateTo(1, "Equipos", "Administración dinámica de agentes y usuarios", DevicesNavButton);
    }

    private void ScheduleNav_Click(object sender, RoutedEventArgs e)
    {
        NavigateTo(2, "Programación", "Horario semanal, segundo intento y apagado automático", ScheduleNavButton);
    }

    private void HistoryNav_Click(object sender, RoutedEventArgs e)
    {
        NavigateTo(3, "Historial", "Resultados y volumen de los respaldos ejecutados", HistoryNavButton);
    }

    private void AlertsNav_Click(object sender, RoutedEventArgs e)
    {
        NavigateTo(4, "Alertas", "Errores pendientes y confirmaciones del sistema", AlertsNavButton);
    }

    private void SettingsNav_Click(object sender, RoutedEventArgs e)
    {
        NavigateTo(5, "Configuración", "Conexión local del panel con el servicio central", SettingsNavButton);
    }

    private void NavigateTo(int index, string title, string subtitle, Button activeButton)
    {
        SelectedPageIndex = index;
        PageTitle = title;
        PageSubtitle = subtitle;

        var navButtons = new[]
        {
            SummaryNavButton,
            DevicesNavButton,
            ScheduleNavButton,
            HistoryNavButton,
            AlertsNavButton,
            SettingsNavButton
        };
        foreach (var button in navButtons)
        {
            button.Background = Brushes.Transparent;
            button.Foreground = new SolidColorBrush(Color.FromRgb(0xDC, 0xE4, 0xF2));
        }

        activeButton.Background = new SolidColorBrush(Color.FromRgb(0x2B, 0x3A, 0x55));
        activeButton.Foreground = Brushes.White;
    }

    private void NotifyCounters()
    {
        OnPropertyChanged(nameof(ActiveCount));
        OnPropertyChanged(nameof(OnlineCount));
        OnPropertyChanged(nameof(WarningCount));
        OnPropertyChanged(nameof(UnacknowledgedAlertCount));
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }

    private bool SetField<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return false;
        }

        field = value;
        OnPropertyChanged(propertyName);
        return true;
    }
}

public sealed class ScheduleDayOption
{
    public ScheduleDayOption(DayOfWeek value, string label)
    {
        Value = value;
        Label = label;
    }

    public DayOfWeek Value { get; }
    public string Label { get; }
}
