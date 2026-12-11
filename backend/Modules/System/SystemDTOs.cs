namespace TecNM.Api.Modules.SystemAdmin;

public sealed record CreateBackupRequest(string Scope, string? Notes);

public sealed record BackupJobStatusResponse(
    bool IsRunning,
    long? RunId,
    string? Scope,
    string Stage,
    DateTimeOffset? StartedAt,
    string? TriggeredByUsername,
    string? LastOutcome,
    string? LastError,
    DateTimeOffset? LastCompletedAt);

public sealed record BackupArtifactItemResponse(
    string Kind,
    string FileName,
    long SizeBytes,
    DateTimeOffset CreatedAtUtc,
    bool HasChecksumFile,
    string? Sha256,
    string Source,
    long? RunId,
    string? TriggeredByUsername,
    string? Notes);

public sealed record BackupRunItemResponse(
    long Id,
    string Scope,
    string Status,
    string? DatabaseFileName,
    long? DatabaseSizeBytes,
    string? StorageFileName,
    long? StorageSizeBytes,
    string? Notes,
    string? ErrorMessage,
    DateTimeOffset StartedAt,
    DateTimeOffset? CompletedAt,
    long? DurationMs,
    string? TriggeredByUsername);

public sealed record BackupToolsStatusResponse(
    bool PgDumpAvailable,
    bool PgRestoreAvailable,
    string? PgDumpPath,
    string? PgRestorePath,
    string BackupsRootPath,
    int DefaultRetentionDays);

public sealed record BackupsOverviewResponse(
    BackupJobStatusResponse JobStatus,
    BackupToolsStatusResponse Tools,
    long TotalLogicalSizeBytes,
    long TotalStorageSizeBytes,
    IReadOnlyList<BackupArtifactItemResponse> Artifacts,
    IReadOnlyList<BackupRunItemResponse> RecentRuns);

public sealed record BackupVerificationResponse(
    string Kind,
    string FileName,
    bool IsValid,
    bool HasChecksumFile,
    bool? ChecksumMatches,
    string ComputedSha256,
    string? ExpectedSha256,
    bool? PgRestoreListValid,
    int? TocEntriesCount,
    string? ErrorMessage,
    DateTimeOffset VerifiedAtUtc);

public sealed record PurgeBackupsRequest(int RetentionDays, bool DryRun = true);

public sealed record PurgeCandidateItemResponse(
    string Kind,
    string FileName,
    long SizeBytes,
    DateTimeOffset CreatedAtUtc);

public sealed record PurgeBackupsResponse(
    bool DryRun,
    int RetentionDays,
    DateTimeOffset CutoffUtc,
    int AffectedFilesCount,
    long FreedBytes,
    IReadOnlyList<PurgeCandidateItemResponse> Files);

public sealed record DatabaseHealthResponse(
    bool Connected,
    string? Version,
    string? DatabaseName,
    long? DatabaseSizeBytes,
    int? ActiveConnections,
    int? MaxConnections,
    DateTimeOffset? ServerStartedAtUtc,
    string? Error);

public sealed record ReplicaHealthResponse(
    bool UsesDedicatedReplica,
    bool IsHealthy,
    double LastLagSeconds,
    string ModeLabel);

public sealed record StorageUsageResponse(
    string Path,
    bool Exists,
    int FileCount,
    long TotalBytes,
    long? DriveFreeBytes,
    long? DriveTotalBytes);

public sealed record IntegrationsHealthResponse(
    bool LoginControlConfigured,
    string LoginControlTlsMode,
    bool IntegrationApiEnabled,
    int EnabledIntegrationClients,
    bool PublicOpenApiExposed,
    bool PostalCodeLookupEnabled);

public sealed record RuntimeHealthResponse(
    string EnvironmentName,
    string DotNetVersion,
    string OsDescription,
    DateTimeOffset ProcessStartedAtUtc,
    long WorkingSetBytes,
    bool PgDumpAvailable,
    bool PgRestoreAvailable,
    bool RequiredPdfFontsOk,
    string? PdfFontsDetail);

public sealed record SystemHealthResponse(
    DateTimeOffset CheckedAtUtc,
    DatabaseHealthResponse Database,
    ReplicaHealthResponse Replica,
    StorageUsageResponse DocumentsStorage,
    StorageUsageResponse BackupsStorage,
    IntegrationsHealthResponse Integrations,
    RuntimeHealthResponse Runtime);

public sealed record SchemaMigrationItemResponse(
    string Filename,
    string ChecksumSha256,
    DateTimeOffset AppliedAt,
    string AppliedBy);

public sealed record TableSizeItemResponse(
    string TableName,
    long EstimatedRows,
    long TotalBytes);

public sealed record ActiveReviewLockItemResponse(
    long DocumentId,
    string TramiteType,
    long ReviewerUserId,
    string ReviewerName,
    DateTimeOffset StartedAt);

public sealed record SystemMaintenanceResponse(
    bool SchemaMigrationsTableExists,
    IReadOnlyList<SchemaMigrationItemResponse> Migrations,
    IReadOnlyList<TableSizeItemResponse> TopTables,
    IReadOnlyList<ActiveReviewLockItemResponse> ActiveReviewLocks);

public sealed record StorageIntegrityReportResponse(
    DateTimeOffset CheckedAtUtc,
    int TotalActiveDatabaseDocuments,
    int TotalDiskFiles,
    int MissingFilesCount,
    int OrphanFilesCount,
    IReadOnlyList<string> MissingFilePaths,
    IReadOnlyList<string> OrphanFilePaths);

public sealed record RevokeSessionsResponse(
    int AffectedUsersCount,
    DateTimeOffset RevokedAtUtc);
