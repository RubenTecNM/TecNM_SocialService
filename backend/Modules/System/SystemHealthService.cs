using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Extensions.Options;
using Npgsql;
using TecNM.Api.Core.Security;
using TecNM.Api.Data;
using TecNM.Api.Modules.Auth;
using TecNM.Api.Modules.Companies;
using TecNM.Api.Modules.Expedients.Pdf;

namespace TecNM.Api.Modules.SystemAdmin;

public sealed class SystemHealthService(
    IConfiguration configuration,
    ReadReplicaHealthGuard replicaGuard,
    LoginControlOptions loginControlOptions,
    IOptions<IntegrationOptions> integrationOptions,
    IOptions<PostalCodeServiceOptions> postalCodeOptions,
    IOptions<BackupOptions> backupOptions,
    IWebHostEnvironment environment)
{
    public async Task<SystemHealthResponse> GetHealthAsync(CancellationToken ct)
    {
        var dbHealth = await ProbeDatabaseAsync(ct);

        var replicaMode = !replicaGuard.UsesDedicatedReplica
            ? "Instancia única (Primario)"
            : replicaGuard.IsReplicaHealthy
                ? "Réplica dedicada activa"
                : "Fallback temporal al Primario";

        var replica = new ReplicaHealthResponse(
            replicaGuard.UsesDedicatedReplica,
            !replicaGuard.UsesDedicatedReplica || replicaGuard.IsReplicaHealthy,
            Math.Round(replicaGuard.LastLagSeconds, 2),
            replicaMode);

        var storageRoot = configuration["Storage:RootPath"]
            ?? Path.Combine(environment.ContentRootPath, "storage");
        var backupsRoot = backupOptions.Value.ResolveRootPath(environment.ContentRootPath);

        var docsStorage = InspectDirectory(storageRoot);
        var backupsStorage = InspectDirectory(backupsRoot);

        var tlsMode = !loginControlOptions.IsConfigured
            ? "No configurado"
            : loginControlOptions.AllowInvalidServerCertificate
                ? "Desarrollo (certificado no validado)"
                : loginControlOptions.PinnedCertificateSha256 is { Length: > 0 }
                    ? "Certificate Pinning SHA-256"
                    : !string.IsNullOrWhiteSpace(loginControlOptions.TrustedCaCertPath)
                        ? "CA Institucional"
                        : "CA Pública estándar";

        var enabledClients = integrationOptions.Value.Clients?.Count(c => c.Enabled && !string.IsNullOrWhiteSpace(c.Key)) ?? 0;
        var integrations = new IntegrationsHealthResponse(
            loginControlOptions.IsConfigured,
            tlsMode,
            enabledClients > 0,
            enabledClients,
            configuration.GetValue<bool>("OpenApi:ExposePublicSpec", true),
            postalCodeOptions.Value.Enabled);

        var pgDump = PgToolResolver.Resolve("pg_dump", backupOptions.Value.PgBinPath);
        var pgRestore = PgToolResolver.Resolve("pg_restore", backupOptions.Value.PgBinPath);

        var (fontsOk, fontsDetail) = CheckPdfFonts();

        using var proc = Process.GetCurrentProcess();
        var runtime = new RuntimeHealthResponse(
            environment.EnvironmentName,
            RuntimeInformation.FrameworkDescription,
            RuntimeInformation.OSDescription,
            new DateTimeOffset(proc.StartTime.ToUniversalTime(), TimeSpan.Zero),
            proc.WorkingSet64,
            !string.IsNullOrWhiteSpace(pgDump),
            !string.IsNullOrWhiteSpace(pgRestore),
            fontsOk,
            fontsDetail);

        return new SystemHealthResponse(
            DateTimeOffset.UtcNow,
            dbHealth,
            replica,
            docsStorage,
            backupsStorage,
            integrations,
            runtime);
    }

    private async Task<DatabaseHealthResponse> ProbeDatabaseAsync(CancellationToken ct)
    {
        var connString = configuration.GetConnectionString("DefaultConnection");
        if (string.IsNullOrWhiteSpace(connString))
        {
            return new DatabaseHealthResponse(false, null, null, null, null, null, null, "Sin cadena de conexión.");
        }

        try
        {
            var csb = new NpgsqlConnectionStringBuilder(connString)
            {
                Timeout = 5,
                CommandTimeout = 5
            };

            await using var conn = new NpgsqlConnection(csb.ConnectionString);
            await conn.OpenAsync(ct);

            const string sql = """
                SELECT
                    version(),
                    current_database(),
                    pg_database_size(current_database()),
                    (SELECT count(*)::int FROM pg_stat_activity WHERE datname = current_database()),
                    current_setting('max_connections')::int,
                    pg_postmaster_start_time();
                """;

            await using var cmd = new NpgsqlCommand(sql, conn);
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            if (!await reader.ReadAsync(ct))
            {
                return new DatabaseHealthResponse(false, null, null, null, null, null, null, "Sin respuesta de diagnóstico.");
            }

            var fullVersion = reader.GetString(0);
            var shortVersion = fullVersion.Split(',')[0].Trim();
            var dbName = reader.GetString(1);
            var dbSize = reader.GetInt64(2);
            var activeConns = reader.GetInt32(3);
            var maxConns = reader.GetInt32(4);
            var startTime = reader.GetFieldValue<DateTimeOffset>(5);

            return new DatabaseHealthResponse(true, shortVersion, dbName, dbSize, activeConns, maxConns, startTime, null);
        }
        catch (Exception ex)
        {
            return new DatabaseHealthResponse(false, null, null, null, null, null, null, ex.Message);
        }
    }

    private static StorageUsageResponse InspectDirectory(string path)
    {
        var fullPath = Path.GetFullPath(path);
        var exists = Directory.Exists(fullPath);
        int fileCount = 0;
        long totalBytes = 0;

        if (exists)
        {
            try
            {
                foreach (var file in Directory.EnumerateFiles(fullPath, "*", SearchOption.AllDirectories))
                {
                    fileCount++;
                    totalBytes += new FileInfo(file).Length;
                }
            }
            catch
            {
                // Ignorar errores puntuales de acceso en subarchivos
            }
        }

        long? freeBytes = null;
        long? totalDriveBytes = null;
        try
        {
            var root = Path.GetPathRoot(fullPath);
            if (!string.IsNullOrWhiteSpace(root))
            {
                var drive = new DriveInfo(root);
                if (drive.IsReady)
                {
                    freeBytes = drive.AvailableFreeSpace;
                    totalDriveBytes = drive.TotalSize;
                }
            }
        }
        catch
        {
            // DriveInfo puede no aplicar en ciertos montajes
        }

        return new StorageUsageResponse(fullPath, exists, fileCount, totalBytes, freeBytes, totalDriveBytes);
    }

    private (bool Ok, string Detail) CheckPdfFonts()
    {
        try
        {
            var fontsRoot = configuration["Documents:FontsRootPath"]
                ?? Path.Combine(environment.ContentRootPath, "Resources", "Documents", "fonts");
            var bundledFontsRoot = Path.Combine(environment.ContentRootPath, "Resources", "Documents", "fonts", "bundled");
            var resolver = new OfficialFontResolver(fontsRoot, bundledFontsRoot);
            var results = resolver.ValidateRequiredFonts(["Arial", "Century Gothic"]);
            return (true, string.Join(", ", results.Select(r => $"{r.Family} ({r.Source})")));
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }
}
