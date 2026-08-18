using BackupOffice.Server.Service.Api;
using BackupOffice.Server.Service.Data;
using BackupOffice.Server.Service.Domain;
using BackupOffice.Server.Service.Security;
using BackupOffice.Server.Service.Services;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);
builder.Host.UseWindowsService(options => options.ServiceName = "BackupOffice Server");

var connectionString = builder.Configuration.GetConnectionString("BackupDatabase")
    ?? throw new InvalidOperationException("Falta ConnectionStrings:BackupDatabase.");

var databasePath = new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder(connectionString).DataSource;
var databaseDirectory = string.IsNullOrWhiteSpace(databasePath)
    ? null
    : Path.GetDirectoryName(databasePath);
if (!string.IsNullOrWhiteSpace(databaseDirectory))
{
    Directory.CreateDirectory(databaseDirectory);
}

builder.Services.AddDbContext<BackupDbContext>(options => options.UseSqlite(connectionString));
builder.Services.AddSingleton<AgentTokenService>();
builder.Services.AddSingleton<SnapshotStorageService>();
builder.Services.AddSingleton<FileUploadLock>();
builder.Services.AddHostedService<ScheduleWorker>();
builder.Services.AddHostedService<JobDispatcherWorker>();
builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.PropertyNamingPolicy = null);

var app = builder.Build();

await using (var scope = app.Services.CreateAsyncScope())
{
    var database = scope.ServiceProvider.GetRequiredService<BackupDbContext>();
    await database.Database.EnsureCreatedAsync();
    if (!await database.BackupSchedules.AnyAsync())
    {
        database.BackupSchedules.Add(new BackupSchedule
        {
            ScheduleId = Guid.NewGuid()
        });
        await database.SaveChangesAsync();
    }
}

app.MapBackupOfficeApi();
await app.RunAsync();
