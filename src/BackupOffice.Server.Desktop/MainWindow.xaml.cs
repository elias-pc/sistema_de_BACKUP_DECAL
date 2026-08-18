using BackupOffice.Contracts;
using BackupOffice.Server.Desktop.Configuration;
using BackupOffice.Server.Desktop.Services;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Threading;

namespace BackupOffice.Server.Desktop;

public partial class MainWindow : Window, INotifyPropertyChanged
{
    private readonly ServerApiClient api;
    private readonly DispatcherTimer refreshTimer;
    private DeviceStatusDto? selectedDevice;
    private string statusMessage = "Iniciando conexión con el servicio...";

    public ObservableCollection<DeviceStatusDto> Devices { get; } = new();

    public DeviceStatusDto? SelectedDevice
    {
        get => selectedDevice;
        set
        {
            selectedDevice = value;
            OnPropertyChanged();
        }
    }

    public int ActiveCount => Devices.Count(x => x.IsActive);
    public int OnlineCount => Devices.Count(x => x.IsOnline);
    public int WarningCount => Devices.Count(x => x.IsActive && (!x.IsOnline || !x.DesktopFound || !x.PstFound));

    public string StatusMessage
    {
        get => statusMessage;
        set
        {
            statusMessage = value;
            OnPropertyChanged();
        }
    }

    public MainWindow()
    {
        InitializeComponent();
        DataContext = this;
        api = new ServerApiClient(DesktopSettings.Load());
        refreshTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(15) };
        refreshTimer.Tick += async (_, _) => await RefreshDevicesAsync();
        Loaded += async (_, _) =>
        {
            await RefreshDevicesAsync();
            refreshTimer.Start();
        };
        Closed += (_, _) => api.Dispose();
    }

    private async Task RefreshDevicesAsync()
    {
        try
        {
            var devices = await api.GetDevicesAsync(CancellationToken.None);
            Devices.Clear();
            foreach (var device in devices)
            {
                Devices.Add(device);
            }

            NotifyCounters();
            StatusMessage = $"Actualizado: {DateTime.Now:G}";
        }
        catch (Exception exception)
        {
            StatusMessage = "No se pudo consultar el servicio: " + exception.Message;
        }
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e)
    {
        await RefreshDevicesAsync();
    }

    private async void CheckReadiness_Click(object sender, RoutedEventArgs e)
    {
        var targets = SelectedDevice is null
            ? Devices.Where(x => x.IsActive && x.IsOnline).ToList()
            : new List<DeviceStatusDto> { SelectedDevice };

        try
        {
            foreach (var device in targets)
            {
                await api.QueueCommandAsync(device.DeviceId, AgentCommandTypes.CheckReadiness, CancellationToken.None);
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
        }
        catch (Exception exception)
        {
            StatusMessage = "No se pudo iniciar el respaldo: " + exception.Message;
        }
    }

    private void NotifyCounters()
    {
        OnPropertyChanged(nameof(ActiveCount));
        OnPropertyChanged(nameof(OnlineCount));
        OnPropertyChanged(nameof(WarningCount));
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}
