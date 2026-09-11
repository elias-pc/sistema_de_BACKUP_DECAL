using BackupOffice.Contracts;
using Microsoft.EntityFrameworkCore;
using System.Net;
using System.Net.Http.Json;

namespace BackupOffice.Server.Service.Tests;

public sealed class ApiIntegrationTests
{
    [Fact]
    public async Task EnrollmentSupportsDynamicDeviceCountsAndReusesMachineIdentity()
    {
        await using var host = await ApiTestHost.CreateAsync();
        var enrolled = new Dictionary<string, AgentEnrollmentResponse>();

        for (var index = 1; index <= 12; index++)
        {
            var machineName = $"PILOT-{index:00}";
            using var response = await host.Client.PostAsJsonAsync(
                ApiConstants.VersionPrefix + "/agents/enroll",
                CreateEnrollment(machineName));
            response.EnsureSuccessStatusCode();
            enrolled[machineName] = (await response.Content.ReadFromJsonAsync<AgentEnrollmentResponse>())!;
        }

        using var reenrollment = await host.Client.PostAsJsonAsync(
            ApiConstants.VersionPrefix + "/agents/enroll",
            CreateEnrollment("PILOT-01"));
        reenrollment.EnsureSuccessStatusCode();
        var repeated = (await reenrollment.Content.ReadFromJsonAsync<AgentEnrollmentResponse>())!;

        var count = await host.WithDatabaseAsync(database => database.Devices.CountAsync());
        Assert.Equal(12, count);
        Assert.Equal(enrolled["PILOT-01"].DeviceId, repeated.DeviceId);
        Assert.Equal(12, enrolled.Values.Select(item => item.DeviceId).Distinct().Count());
    }

    [Fact]
    public async Task MachineIdentityIsCaseInsensitive()
    {
        await using var host = await ApiTestHost.CreateAsync();
        var first = await EnrollAsync(host, "PILOT-PC");
        var second = await EnrollAsync(host, "pilot-pc");

        var count = await host.WithDatabaseAsync(database => database.Devices.CountAsync());
        Assert.Equal(first.DeviceId, second.DeviceId);
        Assert.Equal(1, count);
    }

    [Fact]
    public async Task EnrollmentRejectsWrongCodeAndHeartbeatRequiresIssuedToken()
    {
        await using var host = await ApiTestHost.CreateAsync();
        var invalid = CreateEnrollment("PILOT-PC");
        invalid.EnrollmentCode = "WRONG";
        using var rejected = await host.Client.PostAsJsonAsync(
            ApiConstants.VersionPrefix + "/agents/enroll",
            invalid);
        Assert.Equal(HttpStatusCode.Unauthorized, rejected.StatusCode);

        var enrollment = await EnrollAsync(host, "PILOT-PC");
        var heartbeatPath = ApiConstants.VersionPrefix + $"/agents/{enrollment.DeviceId}/heartbeat";
        var heartbeat = new AgentHeartbeatRequest
        {
            SentAtUtc = DateTimeOffset.UtcNow,
            IpAddress = "192.0.2.10",
            AgentVersion = "1.0.0",
            DesktopFound = true,
            PstFound = true,
            CurrentState = AgentStates.Ready
        };

        using var unauthorized = await host.Client.PostAsJsonAsync(heartbeatPath, heartbeat);
        Assert.Equal(HttpStatusCode.Unauthorized, unauthorized.StatusCode);

        using var request = new HttpRequestMessage(HttpMethod.Post, heartbeatPath)
        {
            Content = JsonContent.Create(heartbeat)
        };
        request.Headers.Add(ApiConstants.AgentTokenHeader, enrollment.AgentToken);
        using var accepted = await host.Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.NoContent, accepted.StatusCode);

        var saved = await host.WithDatabaseAsync(database => database.Devices
            .AsNoTracking()
            .SingleAsync(item => item.DeviceId == enrollment.DeviceId));
        Assert.True(saved.DesktopFound);
        Assert.True(saved.PstFound);
        Assert.NotNull(saved.LastHeartbeatUtc);
    }

    [Fact]
    public async Task ScheduleApiRejectsValuesOutsidePanelSafetyLimits()
    {
        await using var host = await ApiTestHost.CreateAsync();
        var invalid = new BackupScheduleDto
        {
            DayOfWeek = (DayOfWeek)99,
            ReminderTime = TimeSpan.FromMinutes(-1),
            StartTime = TimeSpan.FromHours(25),
            CutoffTime = TimeSpan.FromHours(24),
            RetryDelayMinutes = 30,
            MaxConcurrentDevices = 2
        };

        using var response = await host.Client.PutAsJsonAsync(
            ApiConstants.VersionPrefix + "/schedule",
            invalid);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task AdminEndpointsRejectNonLocalAddresses()
    {
        await using var host = await ApiTestHost.CreateAsync(IPAddress.Parse("203.0.113.20"));
        using var response = await host.Client.GetAsync(ApiConstants.VersionPrefix + "/devices");
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    private static AgentEnrollmentRequest CreateEnrollment(string machineName)
    {
        return new AgentEnrollmentRequest
        {
            EnrollmentCode = "TEST-ENROLLMENT-CODE",
            MachineName = machineName,
            DisplayName = machineName,
            WindowsUser = "pilot-user",
            AgentVersion = "1.0.0",
            OperatingSystem = "Windows 10"
        };
    }

    private static async Task<AgentEnrollmentResponse> EnrollAsync(ApiTestHost host, string machineName)
    {
        using var response = await host.Client.PostAsJsonAsync(
            ApiConstants.VersionPrefix + "/agents/enroll",
            CreateEnrollment(machineName));
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<AgentEnrollmentResponse>())!;
    }
}
