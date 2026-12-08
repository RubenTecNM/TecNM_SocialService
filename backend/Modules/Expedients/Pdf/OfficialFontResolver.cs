using PdfSharp.Fonts;
using TecNM.Api.Core.Exceptions;

namespace TecNM.Api.Modules.Expedients.Pdf;

public sealed record FontResolutionDiagnostic(string Family, string FilePath, string Source);

public sealed class OfficialFontResolver : IFontResolver
{
    private readonly string _institutionalRoot;
    private readonly string[] _fallbackRoots;

    public OfficialFontResolver(string root, string? bundledRoot = null)
    {
        _institutionalRoot = root;
        var fallbacks = new List<string>();
        if (!string.IsNullOrWhiteSpace(bundledRoot))
            fallbacks.Add(bundledRoot);

        var defaultBundled = Path.Combine(AppContext.BaseDirectory, "Resources", "Documents", "fonts", "bundled");
        if (!fallbacks.Contains(defaultBundled, StringComparer.OrdinalIgnoreCase))
            fallbacks.Add(defaultBundled);

        fallbacks.Add("/usr/share/fonts/liberation");
        fallbacks.Add("/usr/share/fonts/truetype/liberation");
        _fallbackRoots = [.. fallbacks];
    }

    public FontResolverInfo? ResolveTypeface(string familyName, bool bold, bool italic)
    {
        var diagnostic = ResolveDiagnostic(familyName, bold, italic, out var simulateBold, out var simulateItalic);
        return new FontResolverInfo(diagnostic.FilePath, simulateBold, simulateItalic);
    }

    public byte[] GetFont(string faceName)
    {
        if (string.IsNullOrWhiteSpace(faceName) || !File.Exists(faceName))
            throw FontUnavailable();
        return File.ReadAllBytes(faceName);
    }

    public FontResolutionDiagnostic ResolveDiagnostic(string familyName) =>
        ResolveDiagnostic(familyName, false, false, out _, out _);

    public FontResolutionDiagnostic ResolveDiagnostic(string familyName, bool bold, bool italic, out bool simulateBold, out bool simulateItalic)
    {
        simulateBold = false;
        simulateItalic = false;
        var normalized = familyName.Trim().ToUpperInvariant();
        var (institutionalCandidates, fallbackCandidates) = GetCandidates(normalized, bold, italic);

        var institutionalPath = FindFileCaseInsensitive(_institutionalRoot, institutionalCandidates);
        if (institutionalPath is not null)
            return new FontResolutionDiagnostic(familyName, institutionalPath, "institutional");

        foreach (var fallbackRoot in _fallbackRoots)
        {
            var fallbackPath = FindFileCaseInsensitive(fallbackRoot, fallbackCandidates);
            if (fallbackPath is not null)
                return new FontResolutionDiagnostic(familyName, fallbackPath, "bundled-ofl");
        }

        if (bold || italic)
        {
            var regular = ResolveDiagnostic(familyName, false, false, out _, out _);
            simulateBold = bold;
            simulateItalic = italic;
            return regular;
        }

        throw FontUnavailable();
    }

    private static (string[] Institutional, string[] Fallback) GetCandidates(string normalized, bool bold, bool italic) => (normalized, bold, italic) switch
    {
        ("ARIAL", true, true) => (
            ["arialbi.ttf", "ArialBI.ttf", "ARIALBI.TTF"],
            ["LiberationSans-BoldItalic.ttf", "Arimo-BoldItalic.ttf"]),
        ("ARIAL", true, false) => (
            ["arialbd.ttf", "ArialBD.ttf", "ARIALBD.TTF"],
            ["LiberationSans-Bold.ttf", "Arimo-Bold.ttf"]),
        ("ARIAL", false, true) => (
            ["ariali.ttf", "ArialI.ttf", "ARIALI.TTF"],
            ["LiberationSans-Italic.ttf", "Arimo-Italic.ttf"]),
        ("ARIAL", false, false) => (
            ["arial.ttf", "Arial.ttf", "ARIAL.TTF"],
            ["LiberationSans-Regular.ttf", "Arimo-Regular.ttf"]),
        ("CENTURY GOTHIC", true, true) => (
            ["GOTHICBI.TTF", "gothicbi.ttf", "GothicBI.ttf"],
            ["LiberationSans-BoldItalic.ttf", "Arimo-BoldItalic.ttf"]),
        ("CENTURY GOTHIC", true, false) => (
            ["GOTHICB.TTF", "gothicb.ttf", "GothicB.ttf"],
            ["LiberationSans-Bold.ttf", "Arimo-Bold.ttf"]),
        ("CENTURY GOTHIC", false, true) => (
            ["GOTHICI.TTF", "gothici.ttf", "GothicI.ttf"],
            ["LiberationSans-Italic.ttf", "Arimo-Italic.ttf"]),
        ("CENTURY GOTHIC", false, false) => (
            ["GOTHIC.TTF", "gothic.ttf", "Gothic.ttf"],
            ["Questrial-Regular.ttf", "LiberationSans-Regular.ttf", "Arimo-Regular.ttf"]),
        _ => throw FontUnavailable()
    };

    public IReadOnlyList<FontResolutionDiagnostic> ValidateRequiredFonts(IEnumerable<string> families)
    {
        var results = new List<FontResolutionDiagnostic>();
        foreach (var family in families.Where(f => !string.IsNullOrWhiteSpace(f)).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var diag = ResolveDiagnostic(family);
            var bytes = GetFont(diag.FilePath);
            if (bytes.Length == 0) throw FontUnavailable();
            results.Add(diag);
        }
        return results;
    }

    private static string? FindFileCaseInsensitive(string directory, string[] candidates)
    {
        if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
            return null;

        foreach (var candidate in candidates)
        {
            var exact = Path.Combine(directory, candidate);
            if (File.Exists(exact)) return exact;
        }

        var wanted = new HashSet<string>(candidates, StringComparer.OrdinalIgnoreCase);
        foreach (var file in Directory.EnumerateFiles(directory, "*.ttf", SearchOption.TopDirectoryOnly))
        {
            if (wanted.Contains(Path.GetFileName(file)))
                return file;
        }

        return null;
    }

    private static ConflictException FontUnavailable() => new("documents.font_unavailable",
        "Configura las fuentes autorizadas para generar este formato.");
}
