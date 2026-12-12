using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Options;
using Npgsql;
using TecNM.Api.Modules.Realtime;

namespace TecNM.Api.Modules.SystemAdmin;

public sealed record CgroupReading(
    bool Detected,
    long? MemoryCurrentBytes,
    long? MemoryMaxBytes,
    long OomEventsCount,
    double? CpuLimitCores,
    long? CpuUsageUsec,
    long CpuThrottledPeriods,
    long? PidsCurrent,
    long? PidsMax);

public static class CgroupReader
{
    public static CgroupReading Read(string cgroupRoot = "/sys/fs/cgroup")
    {
        if (!Directory.Exists(cgroupRoot))
        {
            return new CgroupReading(false, null, null, 0, null, null, 0, null, null);
        }

        var memCurrent = ReadLongFile(Path.Combine(cgroupRoot, "memory.current"));
        var memMax = ReadLongFile(Path.Combine(cgroupRoot, "memory.max"));
        var pidsCurrent = ReadLongFile(Path.Combine(cgroupRoot, "pids.current"));
        var pidsMax = ReadLongFile(Path.Combine(cgroupRoot, "pids.max"));

        double? cpuLimitCores = null;
        var cpuMaxRaw = ReadTextFile(Path.Combine(cgroupRoot, "cpu.max"));
        if (!string.IsNullOrWhiteSpace(cpuMaxRaw))
        {
            var parts = cpuMaxRaw.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 2
                && !string.Equals(parts[0], "max", StringComparison.OrdinalIgnoreCase)
                && long.TryParse(parts[0], CultureInfo.InvariantCulture, out var quota)
                && long.TryParse(parts[1], CultureInfo.InvariantCulture, out var period)
                && period > 0)
            {
                cpuLimitCores = (double)quota / period;
            }
        }

        long? cpuUsageUsec = null;
        long cpuThrottled = 0;
        var cpuStat = ReadKeyValueFile(Path.Combine(cgroupRoot, "cpu.stat"));
        if (cpuStat.TryGetValue("usage_usec", out var usage)) cpuUsageUsec = usage;
        if (cpuStat.TryGetValue("nr_throttled", out var throttled)) cpuThrottled = throttled;

        long oomEvents = 0;
        var memEvents = ReadKeyValueFile(Path.Combine(cgroupRoot, "memory.events"));
        if (memEvents.TryGetValue("oom", out var oom)) oomEvents += oom;
        if (memEvents.TryGetValue("oom_kill", out var oomKill)) oomEvents += oomKill;

        var detected = memCurrent.HasValue || cpuUsageUsec.HasValue || pidsCurrent.HasValue;
        return new CgroupReading(
            detected,
            memCurrent,
            memMax,
            oomEvents,
            cpuLimitCores,
            cpuUsageUsec,
            cpuThrottled,
            pidsCurrent,
            pidsMax);
    }

    private static string? ReadTextFile(string path)
    {
        try
        {
            return File.Exists(path) ? File.ReadAllText(path).Trim() : null;
        }
        catch
        {
            return null;
        }
    }

    private static long? ReadLongFile(string path)
    {
        var text = ReadTextFile(path);
        if (string.IsNullOrWhiteSpace(text) || string.Equals(text, "max", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return long.TryParse(text, CultureInfo.InvariantCulture, out var value) ? value : null;
    }

    private static Dictionary<string, long> ReadKeyValueFile(string path)
    {
        var map = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        var text = ReadTextFile(path);
        if (string.IsNullOrWhiteSpace(text)) return map;

        foreach (var line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 2 && long.TryParse(parts[1], CultureInfo.InvariantCulture, out var value))
            {
                map[parts[0]] = value;
            }
        }

        return map;
    }
}

public sealed class ResourceMonitorService(
    IConfiguration configuration,
    IOptions<BackupOptions> backupOptions,
    IWebHostEnvironment environment,
    IServiceScopeFactory scopeFactory,
    ILogger<ResourceMonitorService> logger) : BackgroundService
{
    private const long MinFreeDiskBytesForBackup = 500L * 1024 * 1024; // 500 MB
    private static readonly TimeSpan AutoMitigationCooldown = TimeSpan.FromMinutes(10);
    private static readonly HttpClient PrometheusHttp = new() { Timeout = TimeSpan.FromSeconds(2) };

    private readonly object _sync = new();
    private readonly Dictionary<string, string> _lastSeverities = new(StringComparer.OrdinalIgnoreCase);

    private SystemResourcesResponse? _latestSnapshot;
    private DateTimeOffset _prevSampleAt = DateTimeOffset.MinValue;
    private DateTimeOffset _lastAutoMitigationAt = DateTimeOffset.MinValue;
    private long? _prevCgroupCpuUsec;
    private TimeSpan? _prevProcCpuTime;

    public async Task<SystemResourcesResponse> GetSnapshotAsync(bool forceRefresh, CancellationToken ct)
    {
        if (!forceRefresh)
        {
            lock (_sync)
            {
                if (_latestSnapshot is not null
                    && DateTimeOffset.UtcNow - _latestSnapshot.SampledAtUtc < TimeSpan.FromSeconds(10))
                {
                    return _latestSnapshot;
                }
            }
        }

        return await SampleAndEvaluateAsync(notifyTransitions: false, ct);
    }

    public bool CheckCanRunBackup(out string? reason)
    {
        SystemResourcesResponse? snap;
        lock (_sync)
        {
            snap = _latestSnapshot;
        }

        if (snap is null)
        {
            reason = null;
            return true;
        }

        reason = snap.BackupGuardReason;
        return !snap.BackupGuardBlocked;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Primera muestra tras arranque breve
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
            await SampleAndEvaluateAsync(notifyTransitions: true, stoppingToken);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Error en la muestra inicial de ResourceMonitorService.");
        }

        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(30));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await SampleAndEvaluateAsync(notifyTransitions: true, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Error periódico en ResourceMonitorService.");
            }
        }
    }

    public static (string Status, bool BackupBlocked, string? BackupBlockReason) EvaluateGuardAndStatus(
        double? ramPercent,
        double? pidsPercent,
        long? diskFreeBytes)
    {
        if (ramPercent is >= 90)
        {
            return ("critical", true, $"Memoria del contenedor en {ramPercent:F1}% (>= 90%). Libera caché o incrementa BACKEND_MEMORY_LIMIT antes de respaldar.");
        }

        if (pidsPercent is >= 85)
        {
            return ("critical", true, $"Uso de PIDs en {pidsPercent:F1}% (>= 85%). Espera a que terminen procesos activos o incrementa BACKEND_PIDS_LIMIT.");
        }

        if (diskFreeBytes.HasValue && diskFreeBytes.Value < MinFreeDiskBytesForBackup)
        {
            var freeMb = diskFreeBytes.Value / (1024.0 * 1024.0);
            return ("critical", true, $"Espacio libre en disco insuficiente ({freeMb:F0} MB < 500 MB). Purga respaldos antiguos antes de generar uno nuevo.");
        }

        return ("ok", false, null);
    }

    private async Task<SystemResourcesResponse> SampleAndEvaluateAsync(bool notifyTransitions, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var cgroup = CgroupReader.Read();
        using var proc = Process.GetCurrentProcess();

        // 1. RAM
        var gcInfo = GC.GetGCMemoryInfo();
        double memUsedBytes = cgroup.MemoryCurrentBytes ?? proc.WorkingSet64;
        double? memLimitBytes = cgroup.MemoryMaxBytes
            ?? (gcInfo.TotalAvailableMemoryBytes > 0 ? gcInfo.TotalAvailableMemoryBytes : null);
        double? memPercent = memLimitBytes is > 0 ? Math.Round(memUsedBytes / memLimitBytes.Value * 100.0, 1) : null;

        // 2. CPU
        double cpuLimitCores = cgroup.CpuLimitCores ?? Environment.ProcessorCount;
        double? cpuPercent = ComputeCpuPercent(now, cgroup.CpuUsageUsec, proc.TotalProcessorTime, cpuLimitCores);

        // 3. PIDs
        double pidsCurrent = cgroup.PidsCurrent ?? proc.Threads.Count;
        double? pidsLimit = cgroup.PidsMax;
        double? pidsPercent = pidsLimit is > 0 ? Math.Round(pidsCurrent / pidsLimit.Value * 100.0, 1) : null;

        // 4. Disco
        var backupsRoot = backupOptions.Value.ResolveRootPath(environment.ContentRootPath);
        var (diskUsedBytes, diskTotalBytes, diskFreeBytes, diskPercent) = ReadDiskUsage(backupsRoot);

        // 5. Conexiones PostgreSQL
        var (dbActive, dbMax, dbPercent) = await ReadDbConnectionsAsync(ct);

        var gauges = new List<ResourceGaugeResponse>
        {
            BuildGauge(
                "memory",
                "Memoria RAM (tecnm_backend)",
                "bytes",
                memUsedBytes,
                memLimitBytes,
                memPercent,
                75,
                85,
                cgroup.Detected
                    ? $"cgroup v2 · OOM registrados: {cgroup.OomEventsCount}"
                    : "Runtime .NET (sin cgroups Linux)"),
            BuildGauge(
                "cpu",
                "CPU (tecnm_backend)",
                "percent",
                cpuPercent ?? 0,
                100,
                cpuPercent,
                75,
                85,
                $"Límite: {cpuLimitCores:F2} vCPU · Throttling: {cgroup.CpuThrottledPeriods}"),
            BuildGauge(
                "pids",
                "Procesos / Hilos (PIDs)",
                "count",
                pidsCurrent,
                pidsLimit,
                pidsPercent,
                75,
                90,
                pidsLimit.HasValue ? $"Límite contenedor: {pidsLimit.Value:F0} PIDs" : "Sin límite cgroup de PIDs"),
            BuildGauge(
                "disk",
                "Disco (Volumen de Respaldos)",
                "bytes",
                diskUsedBytes ?? 0,
                diskTotalBytes,
                diskPercent,
                80,
                90,
                diskFreeBytes.HasValue
                    ? $"Libre: {diskFreeBytes.Value / (1024.0 * 1024.0 * 1024.0):F2} GB"
                    : "No disponible"),
            BuildGauge(
                "db_connections",
                "Conexiones PostgreSQL",
                "count",
                dbActive ?? 0,
                dbMax,
                dbPercent,
                75,
                90,
                dbActive.HasValue && dbMax.HasValue ? $"{dbActive} activas de {dbMax} permitidas" : "Sin respuesta de BD")
        };

        var alerts = BuildAlerts(gauges, now);
        var (_, backupBlocked, backupReason) = EvaluateGuardAndStatus(memPercent, pidsPercent, diskFreeBytes);

        // 6. Prometheus opcional
        var (promConnected, extContainers) = await TryQueryPrometheusAsync(ct);

        var sourceMode = (cgroup.Detected, promConnected) switch
        {
            (true, true) => "Linux cgroups v2 + Prometheus",
            (true, false) => "Linux cgroups v2 (Autónomo)",
            (false, true) => "Runtime .NET + Prometheus",
            _ => "Runtime .NET (Local)"
        };

        var snapshot = new SystemResourcesResponse(
            now,
            sourceMode,
            cgroup.Detected,
            promConnected,
            backupBlocked,
            backupReason,
            cgroup.CpuThrottledPeriods,
            cgroup.OomEventsCount,
            gauges,
            alerts,
            extContainers);

        lock (_sync)
        {
            _latestSnapshot = snapshot;
        }

        // Auto-mitigación automática si RAM >= 85% (con enfriamiento de 10 min)
        if (notifyTransitions && memPercent is >= 85)
        {
            var shouldMitigate = false;
            lock (_sync)
            {
                if (now - _lastAutoMitigationAt >= AutoMitigationCooldown)
                {
                    _lastAutoMitigationAt = now;
                    shouldMitigate = true;
                }
            }

            if (shouldMitigate)
            {
                try
                {
                    await using var mitigationScope = scopeFactory.CreateAsyncScope();
                    var maintenance = mitigationScope.ServiceProvider.GetRequiredService<SystemMaintenanceService>();
                    var freed = maintenance.ClearMemoryCacheAndCollect();
                    logger.LogWarning(
                        "Auto-mitigación de RAM ejecutada automáticamente ({RamPercent:F1}% >= 85%): {Before} -> {After} bytes ({Freed} bytes liberados).",
                        memPercent,
                        freed.WorkingSetBeforeBytes,
                        freed.WorkingSetAfterBytes,
                        freed.FreedBytes);
                }
                catch (Exception ex)
                {
                    logger.LogWarning(ex, "Error durante la auto-mitigación automática de RAM.");
                }
            }
        }

        if (notifyTransitions)
        {
            await NotifyAlertTransitionsAsync(gauges, alerts, ct);
        }

        return snapshot;
    }

    private double? ComputeCpuPercent(DateTimeOffset now, long? cgroupCpuUsec, TimeSpan procCpuTime, double limitCores)
    {
        lock (_sync)
        {
            if (_prevSampleAt == DateTimeOffset.MinValue)
            {
                _prevSampleAt = now;
                _prevCgroupCpuUsec = cgroupCpuUsec;
                _prevProcCpuTime = procCpuTime;
                return null;
            }

            var elapsedSeconds = (now - _prevSampleAt).TotalSeconds;
            if (elapsedSeconds < 0.5)
            {
                return _latestSnapshot?.Gauges.FirstOrDefault(g => g.Code == "cpu")?.UsagePercent;
            }

            double? pct = null;
            if (cgroupCpuUsec.HasValue && _prevCgroupCpuUsec.HasValue)
            {
                var deltaSec = Math.Max(0, (cgroupCpuUsec.Value - _prevCgroupCpuUsec.Value) / 1_000_000.0);
                pct = Math.Clamp(deltaSec / (elapsedSeconds * Math.Max(0.1, limitCores)) * 100.0, 0, 100);
            }
            else if (_prevProcCpuTime.HasValue)
            {
                var deltaSec = Math.Max(0, (procCpuTime - _prevProcCpuTime.Value).TotalSeconds);
                pct = Math.Clamp(deltaSec / (elapsedSeconds * Math.Max(0.1, limitCores)) * 100.0, 0, 100);
            }

            _prevSampleAt = now;
            _prevCgroupCpuUsec = cgroupCpuUsec;
            _prevProcCpuTime = procCpuTime;
            return pct.HasValue ? Math.Round(pct.Value, 1) : null;
        }
    }

    private static (double? Used, double? Total, long? Free, double? Percent) ReadDiskUsage(string path)
    {
        try
        {
            var root = Path.GetPathRoot(Path.GetFullPath(path));
            if (string.IsNullOrWhiteSpace(root)) return (null, null, null, null);
            var drive = new DriveInfo(root);
            if (!drive.IsReady || drive.TotalSize <= 0) return (null, null, null, null);
            var used = drive.TotalSize - drive.AvailableFreeSpace;
            var pct = Math.Round((double)used / drive.TotalSize * 100.0, 1);
            return (used, drive.TotalSize, drive.AvailableFreeSpace, pct);
        }
        catch
        {
            return (null, null, null, null);
        }
    }

    private async Task<(int? Active, int? Max, double? Percent)> ReadDbConnectionsAsync(CancellationToken ct)
    {
        var connString = configuration.GetConnectionString("DefaultConnection");
        if (string.IsNullOrWhiteSpace(connString)) return (null, null, null);

        try
        {
            var csb = new NpgsqlConnectionStringBuilder(connString) { Timeout = 3, CommandTimeout = 3 };
            await using var conn = new NpgsqlConnection(csb.ConnectionString);
            await conn.OpenAsync(ct);
            const string sql = """
                SELECT
                    (SELECT count(*)::int FROM pg_stat_activity WHERE datname = current_database()),
                    current_setting('max_connections')::int;
                """;
            await using var cmd = new NpgsqlCommand(sql, conn);
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            if (await reader.ReadAsync(ct))
            {
                var active = reader.GetInt32(0);
                var max = reader.GetInt32(1);
                var pct = max > 0 ? Math.Round((double)active / max * 100.0, 1) : 0;
                return (active, max, pct);
            }
        }
        catch
        {
            // Ignorar si BD no responde en esta muestra
        }

        return (null, null, null);
    }

    private async Task<(bool Connected, IReadOnlyList<ExternalContainerMetricResponse> Containers)> TryQueryPrometheusAsync(CancellationToken ct)
    {
        var baseUrl = configuration["Monitoring:PrometheusUrl"]?.Trim();
        if (string.IsNullOrWhiteSpace(baseUrl))
        {
            return (false, []);
        }

        try
        {
            var cleanBase = baseUrl.TrimEnd('/');
            var memQuery = Uri.EscapeDataString("container_memory_working_set_bytes{name=~\"tecnm_.*\"}");
            var limQuery = Uri.EscapeDataString("container_spec_memory_limit_bytes{name=~\"tecnm_.*\"}");

            var memMap = await QueryPrometheusVectorAsync($"{cleanBase}/api/v1/query?query={memQuery}", ct);
            var limMap = await QueryPrometheusVectorAsync($"{cleanBase}/api/v1/query?query={limQuery}", ct);

            var list = new List<ExternalContainerMetricResponse>();
            foreach (var name in memMap.Keys.Union(limMap.Keys).OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
            {
                memMap.TryGetValue(name, out var used);
                limMap.TryGetValue(name, out var limit);
                double? pct = limit > 0 ? Math.Round(used / limit * 100.0, 1) : null;
                var status = pct is >= 85 ? "critical" : pct is >= 75 ? "warning" : "ok";
                list.Add(new ExternalContainerMetricResponse(name, used, limit > 0 ? limit : null, pct, null, status));
            }

            return (true, list);
        }
        catch
        {
            return (false, []);
        }
    }

    private static async Task<Dictionary<string, double>> QueryPrometheusVectorAsync(string url, CancellationToken ct)
    {
        var result = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        using var resp = await PrometheusHttp.GetAsync(url, ct);
        resp.EnsureSuccessStatusCode();
        await using var stream = await resp.Content.ReadAsStreamAsync(ct);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
        if (!doc.RootElement.TryGetProperty("data", out var data)
            || !data.TryGetProperty("result", out var items))
        {
            return result;
        }

        foreach (var item in items.EnumerateArray())
        {
            if (item.TryGetProperty("metric", out var metric)
                && metric.TryGetProperty("name", out var nameProp)
                && item.TryGetProperty("value", out var valArr)
                && valArr.GetArrayLength() >= 2)
            {
                var name = nameProp.GetString();
                var raw = valArr[1].GetString();
                if (!string.IsNullOrWhiteSpace(name)
                    && double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed))
                {
                    result[name] = parsed;
                }
            }
        }

        return result;
    }

    private static ResourceGaugeResponse BuildGauge(
        string code,
        string label,
        string unit,
        double current,
        double? limit,
        double? percent,
        int warnPct,
        int critPct,
        string detail)
    {
        var status = !percent.HasValue
            ? "unknown"
            : percent.Value >= critPct
                ? "critical"
                : percent.Value >= warnPct
                    ? "warning"
                    : "ok";

        return new ResourceGaugeResponse(code, label, unit, current, limit, percent, warnPct, critPct, status, detail);
    }

    private static List<ResourceAlertResponse> BuildAlerts(List<ResourceGaugeResponse> gauges, DateTimeOffset now)
    {
        var alerts = new List<ResourceAlertResponse>();
        foreach (var g in gauges)
        {
            if (g.Status is not ("warning" or "critical") || !g.UsagePercent.HasValue) continue;

            var isCrit = g.Status == "critical";
            var actions = g.Code switch
            {
                "memory" => new[]
                {
                    "Ejecuta 'Liberar caché / GC' en el Panel de Contingencia.",
                    "Evita lanzar respaldos pesados o exportaciones 911 simultáneas.",
                    "Si persiste, incrementa BACKEND_MEMORY_LIMIT (ej. 768M o 1G) en .env y reinicia con sspp-ctl.sh (opción 6)."
                },
                "cpu" => new[]
                {
                    "Verifica si hay un respaldo o generación masiva de PDFs en ejecución.",
                    "Revisa logs en vivo con sspp-ctl.sh (opción 9).",
                    "Si el throttling persiste, incrementa BACKEND_CPU_LIMIT (ej. 1.5 o 2.0) en .env."
                },
                "pids" => new[]
                {
                    "Espera a que finalicen subprocesos activos (pg_dump / pg_restore).",
                    "Cierra sesiones inactivas desde Mantenimiento si hay picos de tráfico.",
                    "Incrementa BACKEND_PIDS_LIMIT (ej. 256) en .env si el campus creció en concurrencia."
                },
                "disk" => new[]
                {
                    "Aplica 'Purgar antiguos' en la pestaña Respaldos y Retención.",
                    "Descarga respaldos históricos a almacenamiento externo institucional.",
                    "Verifica el tamaño de /app/storage y /app/backups en el servidor host."
                },
                "db_connections" => new[]
                {
                    "Cierra sesiones globales desde Mantenimiento si hay clientes bloqueados.",
                    "Revisa consultas lentas en PostgreSQL 19 (pg_stat_activity).",
                    "Coordina con el administrador del servidor para ajustar max_connections si aplica."
                },
                _ => new[] { "Revisa el estado del servidor con sspp-ctl.sh (opción 8)." }
            };

            alerts.Add(new ResourceAlertResponse(
                $"resource.{g.Code}",
                g.Label,
                g.Status,
                g.UsagePercent.Value,
                isCrit ? $"Límite crítico en {g.Label}" : $"Uso elevado en {g.Label}",
                $"{g.Label} alcanzó {g.UsagePercent.Value:F1}% (umbral {(isCrit ? g.CriticalThresholdPercent : g.WarningThresholdPercent)}%).",
                actions,
                now));
        }

        return alerts;
    }

    private async Task NotifyAlertTransitionsAsync(
        List<ResourceGaugeResponse> gauges,
        List<ResourceAlertResponse> alerts,
        CancellationToken ct)
    {
        var alertByCode = alerts.ToDictionary(a => a.Code, StringComparer.OrdinalIgnoreCase);
        var toNotify = new List<(string Code, string Severity, string Title, string Message)>();

        lock (_sync)
        {
            foreach (var g in gauges)
            {
                var code = $"resource.{g.Code}";
                var currentSeverity = g.Status is "warning" or "critical" ? g.Status : "ok";
                _lastSeverities.TryGetValue(code, out var prevSeverity);
                prevSeverity ??= "ok";

                if (string.Equals(prevSeverity, currentSeverity, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                _lastSeverities[code] = currentSeverity;

                if (currentSeverity is "warning" or "critical" && alertByCode.TryGetValue(code, out var alert))
                {
                    toNotify.Add((code, currentSeverity, alert.Title, alert.Message));
                }
                else if (currentSeverity == "ok" && prevSeverity is "warning" or "critical")
                {
                    toNotify.Add((code, "ok", $"Recurso normalizado: {g.Label}", $"{g.Label} volvió a niveles normales ({g.UsagePercent?.ToString("F1") ?? "—"}%)."));
                }
            }
        }

        if (toNotify.Count == 0) return;

        await using var scope = scopeFactory.CreateAsyncScope();
        var notifier = scope.ServiceProvider.GetRequiredService<IRealtimeNotifier>();
        foreach (var item in toNotify)
        {
            logger.LogWarning("Transición de alerta de recurso {Code} -> {Severity}: {Message}", item.Code, item.Severity, item.Message);
            await notifier.NotifySystemResourceAlertAsync(item.Code, item.Severity, item.Title, item.Message, ct);
        }
    }
}
