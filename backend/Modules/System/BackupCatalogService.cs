using System.Diagnostics;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using TecNM.Api.Core.Exceptions;
using TecNM.Api.Core.Http;
using TecNM.Api.Data;

namespace TecNM.Api.Modules.SystemAdmin;

public sealed partial class BackupCatalogService(
    TecNMReadOnlyDbContext readDb,
    BackupJobCoordinator coordinator,
    IOptions<BackupOptions> backupOptions,
    IWebHostEnvironment environment)
{
    [GeneratedRegex(@"^[A-Za-z0-9._-]+$", RegexOptions.Compiled)]
    private static partial Regex SafeFileNameRegex();

    public async Task<BackupsOverviewResponse> GetOverviewAsync(CancellationToken ct)
    {
        var opts = backupOptions.Value;
        var root = opts.ResolveRootPath(environment.ContentRootPath);
        var pgDump = PgToolResolver.Resolve("pg_dump", opts.PgBinPath);
        var pgRestore = PgToolResolver.Resolve("pg_restore", opts.PgBinPath);

        var recentRuns = await readDb.SystemBackupRuns
            .OrderByDescending(r => r.StartedAt)
            .ThenByDescending(r => r.Id)
            .Take(50)
            .ToListAsync(ct);

        var runByLogicalFile = recentRuns
            .Where(r => !string.IsNullOrWhiteSpace(r.DatabaseFileName))
            .GroupBy(r => r.DatabaseFileName!, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        var runByStorageFile = recentRuns
            .Where(r => !string.IsNullOrWhiteSpace(r.StorageFileName))
            .GroupBy(r => r.StorageFileName!, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        var artifacts = new List<BackupArtifactItemResponse>();
        long totalLogicalBytes = 0;
        long totalStorageBytes = 0;

        foreach (var item in ScanDirectory(Path.Combine(root, "logical"), "logical", ".dump", runByLogicalFile))
        {
            totalLogicalBytes += item.SizeBytes;
            artifacts.Add(item);
        }

        foreach (var item in ScanDirectory(Path.Combine(root, "storage"), "storage", ".tar.gz", runByStorageFile))
        {
            totalStorageBytes += item.SizeBytes;
            artifacts.Add(item);
        }

        var orderedArtifacts = artifacts
            .OrderByDescending(a => a.CreatedAtUtc)
            .ThenBy(a => a.FileName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var runDtos = recentRuns
            .Select(r => new BackupRunItemResponse(
                r.Id,
                r.Scope,
                r.Status,
                r.DatabaseFileName,
                r.DatabaseSizeBytes,
                r.StorageFileName,
                r.StorageSizeBytes,
                r.Notes,
                r.ErrorMessage,
                r.StartedAt,
                r.CompletedAt,
                r.DurationMs,
                r.TriggeredByUsername))
            .ToList();

        return new BackupsOverviewResponse(
            coordinator.GetStatus(),
            new BackupToolsStatusResponse(
                !string.IsNullOrWhiteSpace(pgDump),
                !string.IsNullOrWhiteSpace(pgRestore),
                pgDump,
                pgRestore,
                root,
                opts.ResolveRetentionDays()),
            totalLogicalBytes,
            totalStorageBytes,
            orderedArtifacts,
            runDtos);
    }

    public async Task<PagedResponse<BackupRunItemResponse>> GetRunsPagedAsync(
        BackupRunsFilterQuery query,
        CancellationToken ct)
    {
        var page = Math.Max(1, query.Page);
        var pageSize = Math.Clamp(query.PageSize, 1, 100);

        var q = readDb.SystemBackupRuns.AsQueryable();

        if (!string.IsNullOrWhiteSpace(query.Scope))
        {
            var scope = query.Scope.Trim().ToLowerInvariant();
            q = q.Where(r => r.Scope == scope);
        }

        if (!string.IsNullOrWhiteSpace(query.Status))
        {
            var status = query.Status.Trim().ToLowerInvariant();
            q = q.Where(r => r.Status == status);
        }

        if (query.From.HasValue)
        {
            q = q.Where(r => r.StartedAt >= query.From.Value);
        }

        if (query.To.HasValue)
        {
            q = q.Where(r => r.StartedAt <= query.To.Value);
        }

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var pattern = $"%{query.Search.Trim()}%";
            q = q.Where(r =>
                (r.DatabaseFileName != null && EF.Functions.ILike(r.DatabaseFileName, pattern))
                || (r.StorageFileName != null && EF.Functions.ILike(r.StorageFileName, pattern))
                || (r.TriggeredByUsername != null && EF.Functions.ILike(r.TriggeredByUsername, pattern))
                || (r.Notes != null && EF.Functions.ILike(r.Notes, pattern))
                || (r.ErrorMessage != null && EF.Functions.ILike(r.ErrorMessage, pattern)));
        }

        return await q
            .OrderByDescending(r => r.StartedAt)
            .ThenByDescending(r => r.Id)
            .Select(r => new BackupRunItemResponse(
                r.Id,
                r.Scope,
                r.Status,
                r.DatabaseFileName,
                r.DatabaseSizeBytes,
                r.StorageFileName,
                r.StorageSizeBytes,
                r.Notes,
                r.ErrorMessage,
                r.StartedAt,
                r.CompletedAt,
                r.DurationMs,
                r.TriggeredByUsername))
            .ToPagedResponseAsync(page, pageSize, ct);
    }

    public Task<(Stream Stream, string FileName)> OpenDownloadAsync(string kind, string fileName)
    {
        var (_, fullPath, normalizedFileName) = ResolveExistingBackupPath(kind, fileName);
        Stream stream = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read);
        return Task.FromResult((stream, normalizedFileName));
    }

    public async Task<BackupVerificationResponse> VerifyAsync(string kind, string fileName, CancellationToken ct)
    {
        var (normalizedKind, fullPath, normalizedFileName) = ResolveExistingBackupPath(kind, fileName);
        var shaPath = $"{fullPath}.sha256";
        var hasChecksumFile = File.Exists(shaPath);
        string? expectedSha256 = hasChecksumFile ? ParseExpectedSha256(await File.ReadAllTextAsync(shaPath, ct)) : null;

        var computedSha256 = await BackupJobCoordinator.ComputeSha256HexAsync(fullPath, ct);
        bool? checksumMatches = expectedSha256 is null
            ? null
            : string.Equals(computedSha256, expectedSha256, StringComparison.OrdinalIgnoreCase);

        bool? pgRestoreValid = null;
        int? tocEntries = null;
        string? error = null;

        if (normalizedKind == "logical")
        {
            var pgRestore = PgToolResolver.Resolve("pg_restore", backupOptions.Value.PgBinPath);
            if (string.IsNullOrWhiteSpace(pgRestore))
            {
                pgRestoreValid = null;
                error = "No se encontró pg_restore en el servidor; solo se verificó el checksum SHA-256.";
            }
            else
            {
                var (ok, count, stderr) = await RunPgRestoreListAsync(pgRestore, fullPath, ct);
                pgRestoreValid = ok;
                tocEntries = count;
                if (!ok)
                {
                    error = string.IsNullOrWhiteSpace(stderr)
                        ? "pg_restore --list reportó un error de integridad en el respaldo."
                        : stderr.Trim();
                }
            }
        }

        var isValid = (checksumMatches ?? true) && (pgRestoreValid ?? true);
        if (checksumMatches == false)
        {
            error = "El checksum SHA-256 no coincide con el archivo .sha256 registrado.";
        }

        return new BackupVerificationResponse(
            normalizedKind,
            normalizedFileName,
            isValid,
            hasChecksumFile,
            checksumMatches,
            computedSha256,
            expectedSha256,
            pgRestoreValid,
            tocEntries,
            error,
            DateTimeOffset.UtcNow);
    }

    public void Delete(string kind, string fileName)
    {
        var (_, fullPath, _) = ResolveExistingBackupPath(kind, fileName);
        DeleteFileWithPermissionCheck(fullPath);

        var shaPath = $"{fullPath}.sha256";
        if (File.Exists(shaPath))
        {
            DeleteFileWithPermissionCheck(shaPath);
        }
    }

    public PurgeBackupsResponse Purge(PurgeBackupsRequest request)
    {
        if (request.RetentionDays is < 1 or > 3650)
        {
            throw new ValidationException(new Dictionary<string, string[]>
            {
                ["retentionDays"] = ["Los días de retención deben estar entre 1 y 3650."]
            });
        }

        var root = backupOptions.Value.ResolveRootPath(environment.ContentRootPath);
        var cutoff = DateTimeOffset.UtcNow.AddDays(-request.RetentionDays);
        var candidates = new List<(string Kind, string FullPath, string FileName, long SizeBytes, DateTimeOffset CreatedAtUtc)>();

        CollectPurgeCandidates(Path.Combine(root, "logical"), "logical", ".dump", cutoff, candidates);
        CollectPurgeCandidates(Path.Combine(root, "storage"), "storage", ".tar.gz", cutoff, candidates);

        if (!request.DryRun)
        {
            foreach (var item in candidates)
            {
                if (File.Exists(item.FullPath))
                {
                    DeleteFileWithPermissionCheck(item.FullPath);
                }

                var shaPath = $"{item.FullPath}.sha256";
                if (File.Exists(shaPath))
                {
                    DeleteFileWithPermissionCheck(shaPath);
                }
            }
        }

        var ordered = candidates
            .OrderBy(c => c.CreatedAtUtc)
            .Select(c => new PurgeCandidateItemResponse(c.Kind, c.FileName, c.SizeBytes, c.CreatedAtUtc))
            .ToList();

        return new PurgeBackupsResponse(
            request.DryRun,
            request.RetentionDays,
            cutoff,
            ordered.Count,
            ordered.Sum(c => c.SizeBytes),
            ordered);
    }

    private static void DeleteFileWithPermissionCheck(string fullPath)
    {
        try
        {
            File.Delete(fullPath);
        }
        catch (UnauthorizedAccessException)
        {
            throw new AppException(
                StatusCodes.Status403Forbidden,
                "system.backup_permission_denied",
                $"El proceso del backend no tiene permisos para eliminar '{Path.GetFileName(fullPath)}'. Asigna permisos de escritura al UID 1654 (APP_UID) sobre el directorio BACKUP_DIR en el servidor.",
                "Permisos insuficientes en directorio de respaldos");
        }
    }

    private (string Kind, string FullPath, string FileName) ResolveExistingBackupPath(string kind, string fileName)
    {
        var normalizedKind = (kind ?? string.Empty).Trim().ToLowerInvariant();
        var expectedExtension = normalizedKind switch
        {
            "logical" => ".dump",
            "storage" => ".tar.gz",
            _ => throw new ValidationException(new Dictionary<string, string[]>
            {
                ["kind"] = ["El tipo de respaldo debe ser 'logical' o 'storage'."]
            })
        };

        var normalizedName = (fileName ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(normalizedName)
            || normalizedName.Contains("..", StringComparison.Ordinal)
            || normalizedName.Contains('/')
            || normalizedName.Contains('\\')
            || !SafeFileNameRegex().IsMatch(normalizedName)
            || !normalizedName.EndsWith(expectedExtension, StringComparison.OrdinalIgnoreCase))
        {
            throw new ValidationException(new Dictionary<string, string[]>
            {
                ["fileName"] = ["El nombre de archivo de respaldo no es válido."]
            });
        }

        var root = backupOptions.Value.ResolveRootPath(environment.ContentRootPath);
        var kindRoot = Path.GetFullPath(Path.Combine(root, normalizedKind));
        var fullPath = Path.GetFullPath(Path.Combine(kindRoot, normalizedName));

        var prefix = kindRoot.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (!fullPath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            throw new ValidationException(new Dictionary<string, string[]>
            {
                ["fileName"] = ["La ruta del respaldo está fuera del directorio permitido."]
            });
        }

        if (!File.Exists(fullPath))
        {
            throw new NotFoundException("system.backup_not_found", "El archivo de respaldo solicitado no existe.");
        }

        return (normalizedKind, fullPath, normalizedName);
    }

    private static IEnumerable<BackupArtifactItemResponse> ScanDirectory(
        string directoryPath,
        string kind,
        string extension,
        Dictionary<string, Core.Entities.SystemBackupRun> runLookup)
    {
        if (!Directory.Exists(directoryPath))
        {
            yield break;
        }

        foreach (var filePath in Directory.EnumerateFiles(directoryPath, $"*{extension}", SearchOption.TopDirectoryOnly))
        {
            var info = new FileInfo(filePath);
            var shaPath = $"{filePath}.sha256";
            var hasSha = File.Exists(shaPath);
            string? shaValue = null;
            if (hasSha)
            {
                try
                {
                    shaValue = ParseExpectedSha256(File.ReadAllText(shaPath));
                }
                catch
                {
                    shaValue = null;
                }
            }

            runLookup.TryGetValue(info.Name, out var run);

            yield return new BackupArtifactItemResponse(
                kind,
                info.Name,
                info.Length,
                new DateTimeOffset(info.LastWriteTimeUtc, TimeSpan.Zero),
                hasSha,
                shaValue ?? (kind == "logical" ? run?.DatabaseSha256 : run?.StorageSha256),
                run is not null ? "ui" : "cli",
                run?.Id,
                run?.TriggeredByUsername,
                run?.Notes);
        }
    }

    private static void CollectPurgeCandidates(
        string directoryPath,
        string kind,
        string extension,
        DateTimeOffset cutoff,
        List<(string Kind, string FullPath, string FileName, long SizeBytes, DateTimeOffset CreatedAtUtc)> sink)
    {
        if (!Directory.Exists(directoryPath))
        {
            return;
        }

        foreach (var filePath in Directory.EnumerateFiles(directoryPath, $"*{extension}", SearchOption.TopDirectoryOnly))
        {
            var info = new FileInfo(filePath);
            var modifiedUtc = new DateTimeOffset(info.LastWriteTimeUtc, TimeSpan.Zero);
            if (modifiedUtc < cutoff)
            {
                sink.Add((kind, filePath, info.Name, info.Length, modifiedUtc));
            }
        }
    }

    private static string? ParseExpectedSha256(string content)
    {
        var token = content.Trim().Split([' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        return token is { Length: 64 } ? token.ToLowerInvariant() : null;
    }

    private static async Task<(bool Ok, int TocEntries, string Stderr)> RunPgRestoreListAsync(
        string pgRestorePath,
        string dumpPath,
        CancellationToken ct)
    {
        var psi = new ProcessStartInfo
        {
            FileName = pgRestorePath,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        psi.ArgumentList.Add("--list");
        psi.ArgumentList.Add(dumpPath);

        using var process = Process.Start(psi);
        if (process is null)
        {
            return (false, 0, "No se pudo iniciar pg_restore.");
        }

        var stdoutTask = process.StandardOutput.ReadToEndAsync(ct);
        var stderrTask = process.StandardError.ReadToEndAsync(ct);
        await process.WaitForExitAsync(ct);
        var stdout = await stdoutTask;
        var stderr = await stderrTask;

        if (process.ExitCode != 0)
        {
            return (false, 0, stderr);
        }

        var count = stdout
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Count(line => !line.TrimStart().StartsWith(';'));
        return (true, count, stderr);
    }
}
