namespace TecNM.Api.Core.Entities;

public sealed class SystemBackupRun
{
    public long Id { get; set; }
    public string Scope { get; set; } = "full";
    public string Status { get; set; } = "running";
    public string? DatabaseFileName { get; set; }
    public long? DatabaseSizeBytes { get; set; }
    public string? DatabaseSha256 { get; set; }
    public string? StorageFileName { get; set; }
    public long? StorageSizeBytes { get; set; }
    public string? StorageSha256 { get; set; }
    public string? Notes { get; set; }
    public string? ErrorMessage { get; set; }
    public DateTimeOffset StartedAt { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
    public long? DurationMs { get; set; }
    public long? TriggeredByUserId { get; set; }
    public string? TriggeredByUsername { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}
