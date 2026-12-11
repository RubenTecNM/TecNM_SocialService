using System.Runtime.InteropServices;

namespace TecNM.Api.Modules.SystemAdmin;

public static class PgToolResolver
{
    public static string? Resolve(string toolName, string? configuredBinPath)
    {
        var exeName = RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
            ? $"{toolName}.exe"
            : toolName;

        if (!string.IsNullOrWhiteSpace(configuredBinPath))
        {
            var configuredCandidate = Path.Combine(configuredBinPath.Trim(), exeName);
            if (File.Exists(configuredCandidate))
            {
                return configuredCandidate;
            }
        }

        var pathEnv = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        foreach (var segment in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            try
            {
                var candidate = Path.Combine(segment, exeName);
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
            catch
            {
                // Ignorar segmentos inválidos en PATH
            }
        }

        var fallbackDirs = RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
            ? new[]
            {
                @"C:\Program Files\PostgreSQL\19\bin",
                @"C:\Program Files\PostgreSQL\18\bin",
                @"C:\Program Files\PostgreSQL\17\bin",
                @"C:\Program Files\PostgreSQL\16\bin"
            }
            : new[]
            {
                "/usr/lib/postgresql/19/bin",
                "/usr/lib/postgresql/18/bin",
                "/usr/libexec/postgresql19",
                "/usr/bin",
                "/usr/local/bin"
            };

        foreach (var dir in fallbackDirs)
        {
            var candidate = Path.Combine(dir, exeName);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }
}
