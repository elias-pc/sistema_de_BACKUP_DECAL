using BackupOffice.Contracts;
using BackupOffice.Server.Desktop.Configuration;
using System.Net.Http.Json;

namespace BackupOffice.Server.Desktop.Services;

public sealed class ServerApiClient : IDisposable
{
    private readonly HttpClient client;

    public ServerApiClient(DesktopSettings settings)
    {
        client = new HttpClient
        {
            BaseAddress = new Uri(settings.ServerBaseUrl.TrimEnd('/') + ApiConstants.VersionPrefix + "/"),
            Timeout = TimeSpan.FromSeconds(30)
        };
    }

    public async Task<IReadOnlyList<DeviceStatusDto>> GetDevicesAsync(CancellationToken cancellationToken)
    {
        return await client.GetFromJsonAsync<List<DeviceStatusDto>>("devices", cancellationToken)
            ?? new List<DeviceStatusDto>();
    }

    public async Task QueueCommandAsync(Guid deviceId, string commandType, CancellationToken cancellationToken)
    {
        using var response = await client.PostAsync(
            $"devices/{deviceId}/commands/{commandType}",
            null,
            cancellationToken);
        response.EnsureSuccessStatusCode();
    }

    public async Task CreateManualJobAsync(CancellationToken cancellationToken)
    {
        using var response = await client.PostAsync("jobs/manual", null, cancellationToken);
        response.EnsureSuccessStatusCode();
    }

    public void Dispose()
    {
        client.Dispose();
    }
}
