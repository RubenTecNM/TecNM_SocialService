using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TecNM.Api.Core.Entities;

namespace TecNM.Api.Data.Configurations;

public sealed class SystemBackupRunConfiguration : IEntityTypeConfiguration<SystemBackupRun>
{
    public void Configure(EntityTypeBuilder<SystemBackupRun> builder)
    {
        builder.ToTable("system_backup_runs");
        builder.HasKey(x => x.Id);

        builder.Property(x => x.Id).HasColumnName("id").UseIdentityByDefaultColumn();
        builder.Property(x => x.Scope).HasColumnName("scope").HasMaxLength(16).IsRequired();
        builder.Property(x => x.Status).HasColumnName("status").HasMaxLength(16).IsRequired();
        builder.Property(x => x.DatabaseFileName).HasColumnName("database_file_name").HasMaxLength(260);
        builder.Property(x => x.DatabaseSizeBytes).HasColumnName("database_size_bytes");
        builder.Property(x => x.DatabaseSha256).HasColumnName("database_sha256").HasMaxLength(64);
        builder.Property(x => x.StorageFileName).HasColumnName("storage_file_name").HasMaxLength(260);
        builder.Property(x => x.StorageSizeBytes).HasColumnName("storage_size_bytes");
        builder.Property(x => x.StorageSha256).HasColumnName("storage_sha256").HasMaxLength(64);
        builder.Property(x => x.Notes).HasColumnName("notes").HasMaxLength(500);
        builder.Property(x => x.ErrorMessage).HasColumnName("error_message");
        builder.Property(x => x.StartedAt).HasColumnName("started_at").HasDefaultValueSql("CURRENT_TIMESTAMP").IsRequired();
        builder.Property(x => x.CompletedAt).HasColumnName("completed_at");
        builder.Property(x => x.DurationMs).HasColumnName("duration_ms");
        builder.Property(x => x.TriggeredByUserId).HasColumnName("triggered_by_user_id");
        builder.Property(x => x.TriggeredByUsername).HasColumnName("triggered_by_username").HasMaxLength(254);
        builder.Property(x => x.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("CURRENT_TIMESTAMP").IsRequired();

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(x => x.TriggeredByUserId)
            .OnDelete(DeleteBehavior.SetNull);
    }
}
