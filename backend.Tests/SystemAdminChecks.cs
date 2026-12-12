using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;
using TecNM.Api.Core.Exceptions;
using TecNM.Api.Core.Security;
using TecNM.Api.Modules.SystemAdmin;

static class SystemAdminChecks
{
    public static void Run()
    {
        // 1. Verificar que SystemController exige exclusivamente AppRoles.Admin
        var authAttr = typeof(SystemController)
            .GetCustomAttributes(typeof(AuthorizeAttribute), false)
            .Cast<AuthorizeAttribute>()
            .SingleOrDefault();
        Check(authAttr is not null && authAttr.Roles == AppRoles.Admin,
            "SystemController must require exclusively admin role.");

        // 2. Verificar protección anti path-traversal, verificación SHA-256 y purga en directorio temporal
        var tempDir = Path.Combine(Path.GetTempPath(), $"tecnm-system-checks-{Guid.NewGuid():N}");
        var logicalDir = Path.Combine(tempDir, "logical");
        var storageDir = Path.Combine(tempDir, "storage");
        Directory.CreateDirectory(logicalDir);
        Directory.CreateDirectory(storageDir);

        try
        {
            var sampleArchive = Path.Combine(storageDir, "storage_full_20260101_000000.tar.gz");
            File.WriteAllText(sampleArchive, "sample-backup-payload");
            var sha = BackupJobCoordinator.ComputeSha256HexAsync(sampleArchive, CancellationToken.None).GetAwaiter().GetResult();
            File.WriteAllText($"{sampleArchive}.sha256", $"{sha}  storage_full_20260101_000000.tar.gz\n");
            File.SetLastWriteTimeUtc(sampleArchive, DateTime.UtcNow.AddDays(-40));

            var env = new TestEnvironment { ContentRootPath = tempDir };
            var options = Options.Create(new BackupOptions { RootPath = tempDir, RetentionDays = 28 });
            var catalog = new BackupCatalogService(null!, null!, options, env);

            // Rechazar path traversal
            var traversalRejected = false;
            try
            {
                catalog.Delete("storage", "../evil.tar.gz");
            }
            catch (ValidationException)
            {
                traversalRejected = true;
            }
            Check(traversalRejected, "BackupCatalogService must reject path traversal filenames.");

            // Rechazar extensión incorrecta
            var wrongExtRejected = false;
            try
            {
                catalog.Delete("logical", "test.tar.gz");
            }
            catch (ValidationException)
            {
                wrongExtRejected = true;
            }
            Check(wrongExtRejected, "BackupCatalogService must reject mismatched extension for kind.");

            // Verificar integridad SHA-256
            var verify = catalog.VerifyAsync("storage", "storage_full_20260101_000000.tar.gz", CancellationToken.None)
                .GetAwaiter().GetResult();
            Check(verify.IsValid && verify.ChecksumMatches == true && verify.ComputedSha256 == sha,
                "BackupCatalogService.VerifyAsync must validate matching SHA-256.");

            // Purga en modo dryRun no elimina el archivo
            var dryPurge = catalog.Purge(new PurgeBackupsRequest(RetentionDays: 28, DryRun: true));
            Check(dryPurge.DryRun && dryPurge.AffectedFilesCount == 1 && File.Exists(sampleArchive),
                "Purge dryRun must report candidate without deleting.");

            // Purga real elimina archivo y .sha256
            var realPurge = catalog.Purge(new PurgeBackupsRequest(RetentionDays: 28, DryRun: false));
            Check(!realPurge.DryRun && realPurge.AffectedFilesCount == 1 && !File.Exists(sampleArchive) && !File.Exists($"{sampleArchive}.sha256"),
                "Purge real must delete expired backup and its .sha256 file.");

            // 3. Verificar lectura simulada de cgroups v2
            var cgroupDir = Path.Combine(tempDir, "cgroup");
            Directory.CreateDirectory(cgroupDir);
            File.WriteAllText(Path.Combine(cgroupDir, "memory.current"), "419430400\n");
            File.WriteAllText(Path.Combine(cgroupDir, "memory.max"), "536870912\n");
            File.WriteAllText(Path.Combine(cgroupDir, "memory.events"), "low 0\nhigh 0\noom 1\noom_kill 0\n");
            File.WriteAllText(Path.Combine(cgroupDir, "cpu.max"), "100000 100000\n");
            File.WriteAllText(Path.Combine(cgroupDir, "cpu.stat"), "usage_usec 2500000\nnr_throttled 4\n");
            File.WriteAllText(Path.Combine(cgroupDir, "pids.current"), "42\n");
            File.WriteAllText(Path.Combine(cgroupDir, "pids.max"), "128\n");

            var cg = CgroupReader.Read(cgroupDir);
            Check(cg.Detected
                  && cg.MemoryCurrentBytes == 419430400
                  && cg.MemoryMaxBytes == 536870912
                  && cg.OomEventsCount == 1
                  && cg.CpuLimitCores == 1.0
                  && cg.CpuThrottledPeriods == 4
                  && cg.PidsCurrent == 42
                  && cg.PidsMax == 128,
                "CgroupReader must parse Linux cgroups v2 files accurately.");

            // 4. Verificar guardia anti-OOM
            var (_, blockedOk, _) = ResourceMonitorService.EvaluateGuardAndStatus(60, 40, 2L * 1024 * 1024 * 1024);
            Check(!blockedOk, "Backup guard must allow backups under normal resources.");

            var (_, blockedRam, reasonRam) = ResourceMonitorService.EvaluateGuardAndStatus(91.5, 40, 2L * 1024 * 1024 * 1024);
            Check(blockedRam && !string.IsNullOrWhiteSpace(reasonRam), "Backup guard must block when RAM >= 90%.");

            var (_, blockedDisk, reasonDisk) = ResourceMonitorService.EvaluateGuardAndStatus(50, 30, 100L * 1024 * 1024);
            Check(blockedDisk && !string.IsNullOrWhiteSpace(reasonDisk), "Backup guard must block when free disk < 500 MB.");
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    private static void Check(bool condition, string message)
    {
        if (!condition)
        {
            throw new Exception($"SystemAdminChecks failed: {message}");
        }
    }
}
