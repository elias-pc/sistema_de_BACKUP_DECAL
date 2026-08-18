using BackupOffice.Server.Service.Domain;
using Microsoft.EntityFrameworkCore;

namespace BackupOffice.Server.Service.Data;

public sealed class BackupDbContext(DbContextOptions<BackupDbContext> options) : DbContext(options)
{
    public DbSet<Device> Devices => Set<Device>();
    public DbSet<AgentCommand> AgentCommands => Set<AgentCommand>();
    public DbSet<BackupSchedule> BackupSchedules => Set<BackupSchedule>();
    public DbSet<BackupJob> BackupJobs => Set<BackupJob>();
    public DbSet<BackupAttempt> BackupAttempts => Set<BackupAttempt>();
    public DbSet<BackupFileRecord> BackupFiles => Set<BackupFileRecord>();
    public DbSet<Alert> Alerts => Set<Alert>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Device>(entity =>
        {
            entity.HasKey(x => x.DeviceId);
            entity.HasIndex(x => x.MachineName).IsUnique();
            entity.Property(x => x.MachineName).HasMaxLength(128);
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

        modelBuilder.Entity<Alert>(entity =>
        {
            entity.HasKey(x => x.AlertId);
            entity.HasIndex(x => new { x.DeviceId, x.CreatedAtUtc });
        });
    }
}
