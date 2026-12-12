using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TecNM.Api.Core.Http;
using TecNM.Api.Core.Security;

namespace TecNM.Api.Modules.SystemAdmin;

[ApiController]
[Route("api/system")]
[Authorize(Roles = AppRoles.Admin)]
public sealed class SystemController(
    BackupJobCoordinator jobCoordinator,
    BackupCatalogService backupCatalog,
    SystemHealthService healthService,
    SystemMaintenanceService maintenanceService,
    ResourceMonitorService resourceMonitor,
    ICurrentUser currentUser) : ControllerBase
{
    [HttpGet("backups")]
    public async Task<ActionResult<BackupsOverviewResponse>> GetBackups(CancellationToken ct) =>
        Ok(await backupCatalog.GetOverviewAsync(ct));

    [HttpGet("backups/runs")]
    public async Task<ActionResult<PagedResponse<BackupRunItemResponse>>> GetBackupRuns(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 10,
        [FromQuery] string? scope = null,
        [FromQuery] string? status = null,
        [FromQuery] string? search = null,
        [FromQuery] DateTimeOffset? from = null,
        [FromQuery] DateTimeOffset? to = null,
        CancellationToken ct = default) =>
        Ok(await backupCatalog.GetRunsPagedAsync(
            new BackupRunsFilterQuery(page, pageSize, scope, status, search, from, to),
            ct));

    [HttpGet("backups/status")]
    public ActionResult<BackupJobStatusResponse> GetBackupStatus() =>
        Ok(jobCoordinator.GetStatus());

    [HttpPost("backups")]
    public async Task<ActionResult<BackupJobStatusResponse>> CreateBackup(
        [FromBody] CreateBackupRequest request,
        CancellationToken ct)
    {
        var status = await jobCoordinator.StartBackupAsync(request, currentUser, ct);
        return Accepted(status);
    }

    [HttpPost("backups/{kind}/{fileName}/verify")]
    public async Task<ActionResult<BackupVerificationResponse>> VerifyBackup(
        [FromRoute] string kind,
        [FromRoute] string fileName,
        CancellationToken ct) =>
        Ok(await backupCatalog.VerifyAsync(kind, fileName, ct));

    [HttpGet("backups/{kind}/{fileName}/download")]
    public async Task<IActionResult> DownloadBackup(
        [FromRoute] string kind,
        [FromRoute] string fileName)
    {
        var (stream, normalizedFileName) = await backupCatalog.OpenDownloadAsync(kind, fileName);
        return File(stream, "application/octet-stream", normalizedFileName, enableRangeProcessing: true);
    }

    [HttpDelete("backups/{kind}/{fileName}")]
    public IActionResult DeleteBackup(
        [FromRoute] string kind,
        [FromRoute] string fileName)
    {
        backupCatalog.Delete(kind, fileName);
        return NoContent();
    }

    [HttpPost("backups/purge")]
    public ActionResult<PurgeBackupsResponse> PurgeBackups([FromBody] PurgeBackupsRequest request) =>
        Ok(backupCatalog.Purge(request));

    [HttpGet("health")]
    public async Task<ActionResult<SystemHealthResponse>> GetHealth(CancellationToken ct) =>
        Ok(await healthService.GetHealthAsync(ct));

    [HttpGet("resources")]
    public async Task<ActionResult<SystemResourcesResponse>> GetResources(
        [FromQuery] bool refresh = false,
        CancellationToken ct = default) =>
        Ok(await resourceMonitor.GetSnapshotAsync(refresh, ct));

    [HttpGet("maintenance")]
    public async Task<ActionResult<SystemMaintenanceResponse>> GetMaintenance(CancellationToken ct) =>
        Ok(await maintenanceService.GetMaintenanceSummaryAsync(ct));

    [HttpPost("maintenance/storage-integrity")]
    public async Task<ActionResult<StorageIntegrityReportResponse>> CheckStorageIntegrity(CancellationToken ct) =>
        Ok(await maintenanceService.CheckStorageIntegrityAsync(ct));

    [HttpPost("maintenance/revoke-sessions")]
    public async Task<ActionResult<RevokeSessionsResponse>> RevokeOtherSessions(CancellationToken ct) =>
        Ok(await maintenanceService.RevokeAllOtherSessionsAsync(currentUser, ct));

    [HttpPost("maintenance/clear-cache")]
    public ActionResult<ClearCacheResponse> ClearCache() =>
        Ok(maintenanceService.ClearMemoryCacheAndCollect());
}
