using System.Diagnostics;
using System.Formats.Tar;
using System.IO.Compression;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;
using TecNM.Api.Core.Entities;
using TecNM.Api.Core.Exceptions;
using TecNM.Api.Core.Security;
using TecNM.Api.Data;

namespace TecNM.Api.Modules.SystemAdmin;

public sealed class BackupJobCoordinator(
    IServiceScopeFactory scopeFactory,
    IConfiguration configuration,
    IOptions<BackupOptions> backupOptions,
    IWebHostEnvironment environment,
    ResourceMonitorService resourceMonitor,
    ILogger<BackupJobCoordinator> logger)
{
    private readonly SemaphoreSlim _executionLock = new(1, 1);
    private readonly object _stateSync = new();

    private bool _isRunning;
    private long? _activeRunId;
    private string? _activeScope;
    private string _stage = "idle";
    private DateTimeOffset? _startedAt;
    private string? _triggeredBy;
    private string? _lastOutcome;
    private string? _lastError;
    private DateTimeOffset? _lastCompletedAt;

    public BackupJobStatusResponse GetStatus()
    {
        lock (_stateSync)
        {
            return new BackupJobStatusResponse(
                _isRunning,
                _activeRunId,
                _activeScope,
                _stage,
                _startedAt,
                _triggeredBy,
                _lastOutcome,
                _lastError,
                _lastCompletedAt);
        }
    }

    public async Task<BackupJobStatusResponse> StartBackupAsync(
        CreateBackupRequest request,
        ICurrentUser currentUser,
        CancellationToken cancellationToken)
    {
        var scope = (request.Scope ?? string.Empty).Trim().ToLowerInvariant();
        if (scope is not ("database" or "storage" or "full"))
        {
            throw new ValidationException(new Dictionary<string, string[]>
            {
                ["scope"] = ["El alcance debe ser 'database', 'storage' o 'full'."]
            });
        }

        var notes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim();
        if (notes is { Length: > 500 })
        {
            throw new ValidationException(new Dictionary<string, string[]>
            {
                ["notes"] = ["Las notas no pueden superar 500 caracteres."]
            });
        }

        if (!request.Force && !resourceMonitor.CheckCanRunBackup(out var guardReason))
        {
            throw new ExternalServiceException(
                "system.resources_constrained",
                guardReason ?? "Los recursos del contenedor se encuentran en nivel crítico. Libera recursos o fuerza el respaldo bajo tu responsabilidad.");
        }

        var opts = backupOptions.Value;
        string? pgDumpPath = null;
        string? pgRestorePath = null;
        if (scope is "database" or "full")
        {
            pgDumpPath = PgToolResolver.Resolve("pg_dump", opts.PgBinPath);
            pgRestorePath = PgToolResolver.Resolve("pg_restore", opts.PgBinPath);
            if (string.IsNullOrWhiteSpace(pgDumpPath))
            {
                throw new ExternalServiceException(
                    "system.pg_tool_missing",
                    "No se encontró el binario 'pg_dump' en el servidor. Instale postgresql19-client o configure Backups:PgBinPath.");
            }
        }

        if (!await _executionLock.WaitAsync(0, cancellationToken))
        {
            throw new ConflictException(
                "system.backup_in_progress",
                "Ya existe un respaldo en ejecución. Espere a que concluya antes de iniciar otro.");
        }

        var startedAt = DateTimeOffset.UtcNow;
        var username = currentUser.Username ?? currentUser.Email ?? "admin";
        long? runId = null;

        try
        {
            await using var initScope = scopeFactory.CreateAsyncScope();
            var db = initScope.ServiceProvider.GetRequiredService<TecNMDbContext>();
            var run = new SystemBackupRun
            {
                Scope = scope,
                Status = "running",
                Notes = notes,
                StartedAt = startedAt,
                CreatedAt = startedAt,
                TriggeredByUserId = currentUser.Id,
                TriggeredByUsername = username
            };
            db.SystemBackupRuns.Add(run);
            await db.SaveChangesAsync(cancellationToken);
            runId = run.Id;
        }
        catch (Exception ex)
        {
            _executionLock.Release();
            logger.LogError(ex, "No fue posible registrar el inicio del respaldo en system_backup_runs.");
            throw;
        }

        lock (_stateSync)
        {
            _isRunning = true;
            _activeRunId = runId;
            _activeScope = scope;
            _stage = "starting";
            _startedAt = startedAt;
            _triggeredBy = username;
            _lastError = null;
        }

        var backupRoot = opts.ResolveRootPath(environment.ContentRootPath);
        var timeoutSeconds = opts.ResolveTimeoutSeconds();

        _ = Task.Run(() => ExecuteBackupJobAsync(
            runId.Value,
            scope,
            backupRoot,
            pgDumpPath,
            pgRestorePath,
            timeoutSeconds,
            startedAt));

        return GetStatus();
    }

    private async Task ExecuteBackupJobAsync(
        long runId,
        string scope,
        string backupRoot,
        string? pgDumpPath,
        string? pgRestorePath,
        int timeoutSeconds,
        DateTimeOffset startedAt)
    {
        var sw = Stopwatch.StartNew();
        string? dbFileName = null;
        long? dbSizeBytes = null;
        string? dbSha256 = null;
        string? storageFileName = null;
        long? storageSizeBytes = null;
        string? storageSha256 = null;
        string? errorMessage = null;

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(timeoutSeconds));
        var ct = cts.Token;

        try
        {
            var logicalDir = Path.Combine(backupRoot, "logical");
            var storageOutDir = Path.Combine(backupRoot, "storage");
            Directory.CreateDirectory(logicalDir);
            Directory.CreateDirectory(storageOutDir);

            var ts = DateTimeOffset.UtcNow.ToString("yyyyMMdd_HHmmss");

            if (scope is "database" or "full")
            {
                UpdateStage("dumping_database");
                var dbResult = await RunDatabaseDumpAsync(logicalDir, ts, pgDumpPath!, pgRestorePath, ct);
                dbFileName = dbResult.FileName;
                dbSizeBytes = dbResult.SizeBytes;
                dbSha256 = dbResult.Sha256;
            }

            if (scope is "storage" or "full")
            {
                UpdateStage("archiving_storage");
                var storageRoot = configuration["Storage:RootPath"]
                    ?? Path.Combine(environment.ContentRootPath, "storage");
                var storageResult = await RunStorageArchiveAsync(storageRoot, storageOutDir, ts, ct);
                storageFileName = storageResult.FileName;
                storageSizeBytes = storageResult.SizeBytes;
                storageSha256 = storageResult.Sha256;
            }

            UpdateStage("finalizing");
        }
        catch (Exception ex)
        {
            errorMessage = ex is OperationCanceledException
                ? $"El respaldo excedió el tiempo máximo de {timeoutSeconds} segundos."
                : ex.Message;
            logger.LogError(ex, "Error al ejecutar respaldo administrativo #{RunId} (scope={Scope}).", runId, scope);
        }
        finally
        {
            sw.Stop();
            var completedAt = DateTimeOffset.UtcNow;
            var finalStatus = errorMessage is null ? "completed" : "failed";

            try
            {
                await using var finishScope = scopeFactory.CreateAsyncScope();
                var db = finishScope.ServiceProvider.GetRequiredService<TecNMDbContext>();
                var entity = await db.SystemBackupRuns.SingleOrDefaultAsync(x => x.Id == runId, CancellationToken.None);
                if (entity is not null)
                {
                    entity.Status = finalStatus;
                    entity.DatabaseFileName = dbFileName;
                    entity.DatabaseSizeBytes = dbSizeBytes;
                    entity.DatabaseSha256 = dbSha256;
                    entity.StorageFileName = storageFileName;
                    entity.StorageSizeBytes = storageSizeBytes;
                    entity.StorageSha256 = storageSha256;
                    entity.ErrorMessage = errorMessage;
                    entity.CompletedAt = completedAt;
                    entity.DurationMs = sw.ElapsedMilliseconds;
                    await db.SaveChangesAsync(CancellationToken.None);
                }
            }
            catch (Exception persistEx)
            {
                logger.LogError(persistEx, "No se pudo actualizar el resultado del respaldo #{RunId} en BD.", runId);
            }

            lock (_stateSync)
            {
                _isRunning = false;
                _activeRunId = null;
                _activeScope = null;
                _stage = "idle";
                _startedAt = null;
                _triggeredBy = null;
                _lastOutcome = finalStatus;
                _lastError = errorMessage;
                _lastCompletedAt = completedAt;
            }

            _executionLock.Release();
        }
    }

    private void UpdateStage(string stage)
    {
        lock (_stateSync)
        {
            _stage = stage;
        }
    }

    private async Task<(string FileName, long SizeBytes, string Sha256)> RunDatabaseDumpAsync(
        string logicalDir,
        string timestamp,
        string pgDumpPath,
        string? pgRestorePath,
        CancellationToken ct)
    {
        var connString = configuration.GetConnectionString("DefaultConnection")
            ?? throw new InvalidOperationException("No se encontró ConnectionStrings:DefaultConnection.");

        var csb = new NpgsqlConnectionStringBuilder(connString);
        var dbName = string.IsNullOrWhiteSpace(csb.Database) ? "tecnm_sspp" : csb.Database;
        var safeDbName = new string(dbName.Select(ch => char.IsLetterOrDigit(ch) || ch is '_' or '-' ? ch : '_').ToArray());
        var fileName = $"{safeDbName}_{timestamp}.dump";
        var finalPath = Path.Combine(logicalDir, fileName);
        var tempPath = $"{finalPath}.tmp";

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = pgDumpPath,
                RedirectStandardOutput = false,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            psi.ArgumentList.Add("-h");
            psi.ArgumentList.Add(string.IsNullOrWhiteSpace(csb.Host) ? "127.0.0.1" : csb.Host);
            psi.ArgumentList.Add("-p");
            psi.ArgumentList.Add((csb.Port > 0 ? csb.Port : 5432).ToString());
            psi.ArgumentList.Add("-U");
            psi.ArgumentList.Add(csb.Username ?? string.Empty);
            psi.ArgumentList.Add("-d");
            psi.ArgumentList.Add(dbName);
            psi.ArgumentList.Add("-Fc");
            psi.ArgumentList.Add("-Z");
            psi.ArgumentList.Add("6");
            psi.ArgumentList.Add("-f");
            psi.ArgumentList.Add(tempPath);

            if (!string.IsNullOrEmpty(csb.Password))
            {
                psi.Environment["PGPASSWORD"] = csb.Password;
            }

            psi.Environment["PGSSLMODE"] = MapSslMode(csb.SslMode);

            using var process = Process.Start(psi)
                ?? throw new InvalidOperationException("No se pudo iniciar el proceso pg_dump.");

            var stderrTask = process.StandardError.ReadToEndAsync(ct);
            await process.WaitForExitAsync(ct);
            var stderr = await stderrTask;

            if (process.ExitCode != 0)
            {
                var detail = string.IsNullOrWhiteSpace(stderr) ? $"Código de salida {process.ExitCode}." : stderr.Trim();
                throw new InvalidOperationException($"pg_dump falló: {detail}");
            }

            if (!string.IsNullOrWhiteSpace(pgRestorePath))
            {
                UpdateStage("verifying_database_dump");
                await ValidateDumpWithPgRestoreAsync(pgRestorePath, tempPath, ct);
            }

            File.Move(tempPath, finalPath, overwrite: true);

            var sha256 = await ComputeAndWriteSha256Async(finalPath, fileName, ct);
            var sizeBytes = new FileInfo(finalPath).Length;
            return (fileName, sizeBytes, sha256);
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                try { File.Delete(tempPath); } catch { /* ignore */ }
            }
        }
    }

    private static async Task ValidateDumpWithPgRestoreAsync(string pgRestorePath, string dumpPath, CancellationToken ct)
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

        using var process = Process.Start(psi)
            ?? throw new InvalidOperationException("No se pudo iniciar pg_restore para verificar el respaldo.");

        var stdoutTask = process.StandardOutput.ReadToEndAsync(ct);
        var stderrTask = process.StandardError.ReadToEndAsync(ct);
        await process.WaitForExitAsync(ct);
        await stdoutTask;
        var stderr = await stderrTask;

        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException($"pg_restore --list rechazó el respaldo generado: {stderr.Trim()}");
        }
    }

    private static async Task<(string FileName, long SizeBytes, string Sha256)> RunStorageArchiveAsync(
        string storageRoot,
        string storageOutDir,
        string timestamp,
        CancellationToken ct)
    {
        Directory.CreateDirectory(storageRoot);
        var fileName = $"storage_full_{timestamp}.tar.gz";
        var finalPath = Path.Combine(storageOutDir, fileName);
        var tempPath = $"{finalPath}.tmp";

        try
        {
            await using (var fs = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
            await using (var gzip = new GZipStream(fs, CompressionLevel.Optimal, leaveOpen: false))
            await using (var tarWriter = new TarWriter(gzip, TarEntryFormat.Pax, leaveOpen: false))
            {
                var rootFull = Path.GetFullPath(storageRoot);
                foreach (var filePath in Directory.EnumerateFiles(rootFull, "*", SearchOption.AllDirectories))
                {
                    ct.ThrowIfCancellationRequested();
                    var relativePath = Path.GetRelativePath(rootFull, filePath).Replace('\\', '/');
                    await tarWriter.WriteEntryAsync(filePath, relativePath, ct);
                }
            }

            File.Move(tempPath, finalPath, overwrite: true);
            var sha256 = await ComputeAndWriteSha256Async(finalPath, fileName, ct);
            var sizeBytes = new FileInfo(finalPath).Length;
            return (fileName, sizeBytes, sha256);
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                try { File.Delete(tempPath); } catch { /* ignore */ }
            }
        }
    }

    public static async Task<string> ComputeSha256HexAsync(string filePath, CancellationToken ct)
    {
        await using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);
        var hash = await SHA256.HashDataAsync(stream, ct);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private static async Task<string> ComputeAndWriteSha256Async(string filePath, string fileName, CancellationToken ct)
    {
        var hex = await ComputeSha256HexAsync(filePath, ct);
        await File.WriteAllTextAsync($"{filePath}.sha256", $"{hex}  {fileName}\n", ct);
        return hex;
    }

    private static string MapSslMode(SslMode sslMode) => sslMode switch
    {
        SslMode.Disable => "disable",
        SslMode.Allow => "allow",
        SslMode.Prefer => "prefer",
        SslMode.Require => "require",
        SslMode.VerifyCA => "verify-ca",
        SslMode.VerifyFull => "verify-full",
        _ => "prefer"
    };
}
