namespace TecNM.Api.Modules.SystemAdmin;

public sealed class BackupOptions
{
    public const string SectionName = "Backups";

    public string RootPath { get; set; } = string.Empty;
    public string PgBinPath { get; set; } = string.Empty;
    public int RetentionDays { get; set; } = 28;
    public int TimeoutSeconds { get; set; } = 600;

    public string ResolveRootPath(string contentRootPath)
    {
        if (!string.IsNullOrWhiteSpace(RootPath))
        {
            return Path.GetFullPath(RootPath.Trim());
        }

        var parentBackups = Path.GetFullPath(Path.Combine(contentRootPath, "..", "backups"));
        if (Directory.Exists(parentBackups))
        {
            return parentBackups;
        }

        return Path.GetFullPath(Path.Combine(contentRootPath, "backups"));
    }

    public int ResolveRetentionDays() => Math.Clamp(RetentionDays <= 0 ? 28 : RetentionDays, 1, 3650);
    public int ResolveTimeoutSeconds() => Math.Clamp(TimeoutSeconds <= 0 ? 600 : TimeoutSeconds, 30, 3600);
}
