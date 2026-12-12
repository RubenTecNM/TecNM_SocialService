using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Npgsql;
using TecNM.Api.Core.Exceptions;
using TecNM.Api.Core.Security;
using TecNM.Api.Data;
using TecNM.Api.Modules.Realtime;

namespace TecNM.Api.Modules.SystemAdmin;

public sealed class SystemMaintenanceService(
    TecNMDbContext writeDb,
    TecNMReadOnlyDbContext readDb,
    IConfiguration configuration,
    IWebHostEnvironment environment,
    DocumentReviewPresenceRegistry presenceRegistry,
    IMemoryCache memoryCache)
{
    public async Task<SystemMaintenanceResponse> GetMaintenanceSummaryAsync(CancellationToken ct)
    {
        var migrations = new List<SchemaMigrationItemResponse>();
        var topTables = new List<TableSizeItemResponse>();
        var migrationsTableExists = false;

        var connString = configuration.GetConnectionString("DefaultConnection");
        if (!string.IsNullOrWhiteSpace(connString))
        {
            await using var conn = new NpgsqlConnection(connString);
            await conn.OpenAsync(ct);

            await using (var checkCmd = new NpgsqlCommand("SELECT to_regclass('public.schema_migrations') IS NOT NULL;", conn))
            {
                migrationsTableExists = (bool)(await checkCmd.ExecuteScalarAsync(ct) ?? false);
            }

            if (migrationsTableExists)
            {
                const string migSql = """
                    SELECT filename, checksum_sha256, applied_at, applied_by
                    FROM schema_migrations
                    ORDER BY applied_at DESC, filename DESC;
                    """;
                await using var migCmd = new NpgsqlCommand(migSql, conn);
                await using var reader = await migCmd.ExecuteReaderAsync(ct);
                while (await reader.ReadAsync(ct))
                {
                    migrations.Add(new SchemaMigrationItemResponse(
                        reader.GetString(0),
                        reader.GetString(1),
                        reader.GetFieldValue<DateTimeOffset>(2),
                        reader.GetString(3)));
                }
            }

            const string tablesSql = """
                SELECT
                    relname::text AS table_name,
                    GREATEST(n_live_tup, 0)::bigint AS estimated_rows,
                    pg_total_relation_size(relid)::bigint AS total_bytes
                FROM pg_stat_user_tables
                WHERE schemaname = 'public'
                ORDER BY total_bytes DESC, relname ASC;
                """;
            await using (var tblCmd = new NpgsqlCommand(tablesSql, conn))
            await using (var reader = await tblCmd.ExecuteReaderAsync(ct))
            {
                while (await reader.ReadAsync(ct))
                {
                    topTables.Add(new TableSizeItemResponse(
                        reader.GetString(0),
                        reader.GetInt64(1),
                        reader.GetInt64(2)));
                }
            }
        }

        var locks = presenceRegistry
            .GetLocksForTramiteTypes(["social_service", "internship"])
            .Select(l => new ActiveReviewLockItemResponse(
                l.DocumentId,
                l.TramiteType,
                l.ReviewerUserId,
                l.ReviewerName,
                l.StartedAt))
            .ToList();

        return new SystemMaintenanceResponse(
            migrationsTableExists,
            migrations,
            topTables,
            locks);
    }

    public async Task<StorageIntegrityReportResponse> CheckStorageIntegrityAsync(CancellationToken ct)
    {
        var dbPaths = await readDb.ExpedientDocuments
            .Where(d => d.DeletedAt == null && d.StoragePath != null && d.StoragePath != "")
            .Select(d => d.StoragePath)
            .ToListAsync(ct);

        var normalizedDbPaths = new HashSet<string>(
            dbPaths.Select(NormalizeRelativePath),
            StringComparer.OrdinalIgnoreCase);

        var storageRoot = Path.GetFullPath(
            configuration["Storage:RootPath"] ?? Path.Combine(environment.ContentRootPath, "storage"));

        var diskPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (Directory.Exists(storageRoot))
        {
            foreach (var file in Directory.EnumerateFiles(storageRoot, "*", SearchOption.AllDirectories))
            {
                var rel = NormalizeRelativePath(Path.GetRelativePath(storageRoot, file));
                diskPaths.Add(rel);
            }
        }

        var missing = normalizedDbPaths
            .Where(p => !diskPaths.Contains(p))
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var orphans = diskPaths
            .Where(p => !normalizedDbPaths.Contains(p))
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new StorageIntegrityReportResponse(
            DateTimeOffset.UtcNow,
            normalizedDbPaths.Count,
            diskPaths.Count,
            missing.Count,
            orphans.Count,
            missing.Take(100).ToList(),
            orphans.Take(100).ToList());
    }

    public async Task<RevokeSessionsResponse> RevokeAllOtherSessionsAsync(
        ICurrentUser currentUser,
        CancellationToken ct)
    {
        var currentUserId = currentUser.Id
            ?? throw new BusinessRuleException("system.invalid_actor", "No se pudo identificar al administrador actual.");

        var affected = await writeDb.Users
            .Where(u => u.IsActive && u.DeletedAt == null && u.Id != currentUserId)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(u => u.SessionVersion, u => u.SessionVersion + 1),
                ct);

        return new RevokeSessionsResponse(affected, DateTimeOffset.UtcNow);
    }

    public ClearCacheResponse ClearMemoryCacheAndCollect()
    {
        using var proc = Process.GetCurrentProcess();
        var before = proc.WorkingSet64;

        if (memoryCache is MemoryCache concreteCache)
        {
            concreteCache.Compact(1.0);
        }

        GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
        GC.WaitForPendingFinalizers();
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);

        proc.Refresh();
        var after = proc.WorkingSet64;
        var freed = Math.Max(0, before - after);

        return new ClearCacheResponse(before, after, freed, DateTimeOffset.UtcNow);
    }

    private static string NormalizeRelativePath(string path) =>
        path.Replace('\\', '/').Trim().TrimStart('/');
}
