using BackupOffice.Server.Service.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace BackupOffice.Server.Service.Data;

public sealed class BackupDbContext(DbContextOptions<BackupDbContext> options) : DbContext(options)
{
    public DbSet<Device> Devices => Set<Device>();
    public DbSet<AgentCommand> AgentCommands => Set<AgentCommand>();
    public DbSet<BackupSchedule> BackupSchedules => Set<BackupSchedule>();
    public DbSet<BackupJob> BackupJobs => Set<BackupJob>();
    public DbSet<BackupAttempt> BackupAttempts => Set<BackupAttempt>();
    public DbSet<BackupFileRecord> BackupFiles => Set<BackupFileRecord>();
    public DbSet<BackupSet> BackupSets => Set<BackupSet>();
    public DbSet<BackupRun> BackupRuns => Set<BackupRun>();
    public DbSet<BackupFileManifestEntry> BackupFileManifestEntries => Set<BackupFileManifestEntry>();
    public DbSet<BackupFileChunk> BackupFileChunks => Set<BackupFileChunk>();
    public DbSet<Alert> Alerts => Set<Alert>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        var dateTimeOffsetConverter = new ValueConverter<DateTimeOffset, long>(
            value => value.UtcTicks,
            value => new DateTimeOffset(value, TimeSpan.Zero));
        var nullableDateTimeOffsetConverter = new ValueConverter<DateTimeOffset?, long?>(
            value => value.HasValue ? value.Value.UtcTicks : null,
            value => value.HasValue ? new DateTimeOffset(value.Value, TimeSpan.Zero) : null);
        foreach (var property in modelBuilder.Model.GetEntityTypes().SelectMany(entity => entity.GetProperties()))
        {
            if (property.ClrType == typeof(DateTimeOffset))
            {
                property.SetValueConverter(dateTimeOffsetConverter);
            }
            else if (property.ClrType == typeof(DateTimeOffset?))
            {
                property.SetValueConverter(nullableDateTimeOffsetConverter);
            }
        }

        modelBuilder.Entity<Device>(entity =>
        {
            entity.HasKey(x => x.DeviceId);
            entity.HasIndex(x => x.MachineName).IsUnique();
            entity.Property(x => x.MachineName).HasMaxLength(128).UseCollation("NOCASE");
            entity.Property(x => x.DisplayName).HasMaxLength(128);
            entity.Property(x => x.WindowsUser).HasMaxLength(128);
            entity.Property(x => x.TokenHash).HasMaxLength(128);
        });

        modelBuilder.Entity<AgentCommand>(entity =>
        {
            entity.HasKey(x => x.CommandId);
            entity.HasIndex(x => new { x.DeviceId, x.Status });
            entity.HasOne(x => x.Device)
                .WithMany(x => x.Commands)
                .HasForeignKey(x => x.DeviceId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<BackupSchedule>().HasKey(x => x.ScheduleId);

        modelBuilder.Entity<BackupJob>(entity =>
        {
            entity.HasKey(x => x.JobId);
            entity.HasMany(x => x.Attempts)
                .WithOne(x => x.Job)
                .HasForeignKey(x => x.JobId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<BackupAttempt>(entity =>
        {
            entity.HasKey(x => x.AttemptId);
            entity.HasIndex(x => new { x.DeviceId, x.Status });
            entity.HasOne(x => x.Device)
                .WithMany(x => x.BackupAttempts)
                .HasForeignKey(x => x.DeviceId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasMany(x => x.Files)
                .WithOne(x => x.Attempt)
                .HasForeignKey(x => x.AttemptId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<BackupFileRecord>(entity =>
        {
            entity.HasKey(x => x.FileId);
            entity.HasIndex(x => new { x.AttemptId, x.SourceKind, x.RelativePath }).IsUnique();
            entity.HasIndex(x => new { x.SourceKind, x.Sha256, x.SizeBytes });
        });

        modelBuilder.Entity<BackupSet>(entity =>
        {
            entity.HasKey(x => x.BackupSetId);
            entity.HasIndex(x => new { x.DeviceId, x.UserIdentity }).IsUnique();
            entity.Property(x => x.UserIdentity).HasMaxLength(256);
            entity.Property(x => x.DisplayName).HasMaxLength(256);
            entity.Property(x => x.StorageProvider).HasMaxLength(64);
            entity.Property(x => x.ContainerId).HasMaxLength(256);
            entity.Property(x => x.ContainerPath).HasMaxLength(2048);
            entity.Property(x => x.Status).HasMaxLength(64);
            entity.HasOne(x => x.Device)
                .WithMany(x => x.BackupSets)
                .HasForeignKey(x => x.DeviceId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<BackupRun>(entity =>
        {
            entity.HasKey(x => x.BackupRunId);
            entity.HasIndex(x => new { x.BackupSetId, x.Status });
            entity.HasIndex(x => x.AttemptId).IsUnique();
            entity.Property(x => x.RunType).HasMaxLength(32);
            entity.Property(x => x.Status).HasMaxLength(64);
            entity.Property(x => x.StagingPath).HasMaxLength(2048);
            entity.HasOne(x => x.BackupSet)
                .WithMany(x => x.Runs)
                .HasForeignKey(x => x.BackupSetId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<BackupFileManifestEntry>(entity =>
        {
            entity.HasKey(x => x.ManifestEntryId);
            entity.HasIndex(x => new { x.BackupSetId, x.SourceKind, x.RelativePath }).IsUnique();
            entity.Property(x => x.SourceKind).HasMaxLength(64);
            entity.Property(x => x.RelativePath).HasMaxLength(2048);
            entity.Property(x => x.Sha256).HasMaxLength(64);
            entity.Property(x => x.StoredPath).HasMaxLength(2048);
            entity.HasOne(x => x.BackupSet)
                .WithMany(x => x.ManifestEntries)
                .HasForeignKey(x => x.BackupSetId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<BackupFileChunk>(entity =>
        {
            entity.HasKey(x => x.ChunkId);
            entity.HasIndex(x => new { x.ManifestEntryId, x.ContentSha256, x.ChunkIndex }).IsUnique();
            entity.Property(x => x.ContentSha256).HasMaxLength(64);
            entity.Property(x => x.Sha256).HasMaxLength(64);
            entity.HasOne(x => x.ManifestEntry)
                .WithMany(x => x.Chunks)
                .HasForeignKey(x => x.ManifestEntryId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Alert>(entity =>
        {
            entity.HasKey(x => x.AlertId);
            entity.HasIndex(x => new { x.DeviceId, x.CreatedAtUtc });
        });
    }
}
