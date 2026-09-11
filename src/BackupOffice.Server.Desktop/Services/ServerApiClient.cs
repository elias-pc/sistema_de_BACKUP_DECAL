using BackupOffice.Contracts;
using BackupOffice.Server.Desktop.Configuration;
using System.IO;
using System.Net.Http;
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

    public async Task<BackupScheduleDto> GetScheduleAsync(CancellationToken cancellationToken)
    {
        return await client.GetFromJsonAsync<BackupScheduleDto>("schedule", cancellationToken)
            ?? throw new InvalidDataException("El servicio devolvió una programación vacía.");
    }

    public async Task UpdateScheduleAsync(
        BackupScheduleDto schedule,
        CancellationToken cancellationToken)
    {
        using var response = await client.PutAsJsonAsync("schedule", schedule, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
    }

    public async Task<IReadOnlyList<BackupJobSummaryDto>> GetJobsAsync(
        CancellationToken cancellationToken)
    {
        return await client.GetFromJsonAsync<List<BackupJobSummaryDto>>("jobs", cancellationToken)
            ?? new List<BackupJobSummaryDto>();
    }

    public async Task<IReadOnlyList<AlertDto>> GetAlertsAsync(CancellationToken cancellationToken)
    {
        return await client.GetFromJsonAsync<List<AlertDto>>("alerts", cancellationToken)
            ?? new List<AlertDto>();
    }

    public async Task<bool> CheckHealthAsync(CancellationToken cancellationToken)
    {
        using var response = await client.GetAsync("health", cancellationToken);
        return response.IsSuccessStatusCode;
    }

    public async Task QueueCommandAsync(Guid deviceId, string commandType, CancellationToken cancellationToken)
    {
        using var response = await client.PostAsync(
            $"devices/{deviceId}/commands/{commandType}",
            null,
            cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
    }

    public async Task SetDeviceActiveAsync(
        Guid deviceId,
        bool active,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(
            HttpMethod.Patch,
            $"devices/{deviceId}/active?active={active.ToString().ToLowerInvariant()}");
        using var response = await client.SendAsync(request, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
    }

    public async Task CreateManualJobAsync(CancellationToken cancellationToken)
    {
        using var response = await client.PostAsync("jobs/manual", null, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
    }

    public async Task AcknowledgeAlertAsync(Guid alertId, CancellationToken cancellationToken)
    {
        using var response = await client.PostAsync(
            $"alerts/{alertId}/acknowledge",
            null,
            cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
    }

    private static async Task EnsureSuccessAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        if (response.IsSuccessStatusCode)
        {
            return;
        }

        var details = await response.Content.ReadAsStringAsync(cancellationToken);
        if (string.IsNullOrWhiteSpace(details))
        {
            details = response.ReasonPhrase ?? "Error sin detalles.";
        }

        throw new HttpRequestException(
            $"El servicio respondió {(int)response.StatusCode}: {details}");
    }

    public void Dispose()
    {
        client.Dispose();
    }
}
