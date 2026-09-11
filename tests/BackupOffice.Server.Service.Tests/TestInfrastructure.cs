using BackupOffice.Server.Service.Api;
using BackupOffice.Server.Service.Data;
using BackupOffice.Server.Service.Domain;
using BackupOffice.Server.Service.Security;
using BackupOffice.Server.Service.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using System.Net;

namespace BackupOffice.Server.Service.Tests;

internal sealed class ApiTestHost : IAsyncDisposable
{
    private readonly string storageRoot;

    private ApiTestHost(WebApplication application, HttpClient client, string storageRoot)
    {
        Application = application;
        Client = client;
        this.storageRoot = storageRoot;
    }

    public WebApplication Application { get; }
    public HttpClient Client { get; }

    public static async Task<ApiTestHost> CreateAsync(IPAddress? remoteAddress = null)
    {
        var storageRoot = Path.Combine(Path.GetTempPath(), "BackupOffice.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(storageRoot);

        var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();

        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = "Testing"
        });
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["BackupOffice:EnrollmentCode"] = "TEST-ENROLLMENT-CODE",
            ["BackupOffice:OfflineAfterSeconds"] = "90",
            ["BackupOffice:StorageRoot"] = storageRoot
        });
        builder.Services.AddSingleton(connection);
        builder.Services.AddDbContext<BackupDbContext>((services, options) =>
            options.UseSqlite(services.GetRequiredService<SqliteConnection>()));
        builder.Services.AddSingleton<AgentTokenService>();
        builder.Services.AddSingleton<SnapshotStorageService>();
        builder.Services.AddSingleton<IncrementalManifestService>();
        builder.Services.AddSingleton<BackupSetCoordinator>();
        builder.Services.AddSingleton<ChunkComparisonService>();
        builder.Services.AddSingleton<RestoreManager>();
        builder.Services.AddSingleton<IncrementalBackupRecoveryService>();
        builder.Services.AddSingleton<BackupDatabaseSchemaMigrator>();
        builder.Services.AddSingleton<IBackupStorageProvider, LegacySnapshotBackupStorageProvider>();
        builder.Services.AddSingleton<IBackupStorageProvider, VhdxBackupStorageProvider>();
        builder.Services.AddSingleton<BackupStorageProviderRegistry>();
        builder.Services.AddSingleton<BackupSetLock>();
        builder.Services.AddSingleton<FileUploadLock>();
        builder.Services.Configure<IncrementalBackupOptions>(builder.Configuration.GetSection(IncrementalBackupOptions.SectionName));
        builder.Services.ConfigureHttpJsonOptions(options =>
            options.SerializerOptions.PropertyNamingPolicy = null);

        var application = builder.Build();
        application.Use(async (context, next) =>
        {
            context.Connection.RemoteIpAddress = remoteAddress ?? IPAddress.Loopback;
            await next();
        });
        application.MapBackupOfficeApi();

        await using (var scope = application.Services.CreateAsyncScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<BackupDbContext>();
            await database.Database.EnsureCreatedAsync();
            database.BackupSchedules.Add(new BackupSchedule { ScheduleId = Guid.NewGuid() });
            await database.SaveChangesAsync();
        }

        await application.StartAsync();
        return new ApiTestHost(application, application.GetTestClient(), storageRoot);
    }

    public async Task<T> WithDatabaseAsync<T>(Func<BackupDbContext, Task<T>> action)
    {
        await using var scope = Application.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<BackupDbContext>();
        return await action(database);
    }

    public async ValueTask DisposeAsync()
    {
        Client.Dispose();
        await Application.StopAsync();
        await Application.DisposeAsync();
        if (Directory.Exists(storageRoot))
        {
            Directory.Delete(storageRoot, true);
        }
    }
}

internal sealed class WorkerTestHost : IAsyncDisposable
{
    private readonly SqliteConnection connection;
    private readonly ServiceProvider serviceProvider;

    private WorkerTestHost(SqliteConnection connection, ServiceProvider serviceProvider)
    {
        this.connection = connection;
        this.serviceProvider = serviceProvider;
    }

    public IServiceProvider Services => serviceProvider;

    public static async Task<WorkerTestHost> CreateAsync()
    {
        var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var services = new ServiceCollection();
        services.AddSingleton(connection);
        services.AddDbContext<BackupDbContext>((provider, options) =>
            options.UseSqlite(provider.GetRequiredService<SqliteConnection>()));
        var serviceProvider = services.BuildServiceProvider();
        var host = new WorkerTestHost(connection, serviceProvider);
        await host.WithDatabaseAsync(async database =>
        {
            await database.Database.EnsureCreatedAsync();
            return 0;
        });
        return host;
    }

    public async Task<T> WithDatabaseAsync<T>(Func<BackupDbContext, Task<T>> action)
    {
        await using var scope = serviceProvider.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<BackupDbContext>());
    }

    public async ValueTask DisposeAsync()
    {
        await serviceProvider.DisposeAsync();
        await connection.DisposeAsync();
    }
}

internal sealed class TemporaryDirectory : IDisposable
{
    public TemporaryDirectory()
    {
        Path = System.IO.Path.Combine(
            System.IO.Path.GetTempPath(),
            "BackupOffice.Tests",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path);
    }

    public string Path { get; }

    public void Dispose()
    {
        if (Directory.Exists(Path))
        {
            Directory.Delete(Path, true);
        }
    }
}
