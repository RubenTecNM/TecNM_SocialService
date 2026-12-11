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
