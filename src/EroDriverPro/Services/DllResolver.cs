using System.Text.RegularExpressions;
using EroDriverPro.Models;

namespace EroDriverPro.Services;

/// <summary>Windows DLL arama sırasını taklit eder (yürütülemez dosyaları yüklemeden): API set, uygulama klasörü, sistem klasörü, Windows klasörü, PATH, WinSxS.</summary>
public sealed class DllResolver
{
    private readonly string[] _pathDirs;
    private readonly string _win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
    private readonly HashSet<string>? _apiSets;
    private readonly Dictionary<string, string?> _sxsCache = new(StringComparer.OrdinalIgnoreCase);

    public DllResolver(HashSet<string>? apiSets)
    {
        _apiSets = apiSets;
        _pathDirs = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries).Select(p => p.Trim('"')).ToArray();
    }

    public static bool IsApiSet(string name) => name.StartsWith("api-ms-", StringComparison.OrdinalIgnoreCase) || name.StartsWith("ext-ms-", StringComparison.OrdinalIgnoreCase);

    private string SystemDirFor(PeMachine m) => m == PeMachine.X86 && Environment.Is64BitOperatingSystem ? Environment.GetFolderPath(Environment.SpecialFolder.SystemX86) : Environment.SystemDirectory;

    public (string Strategy, string? Path) Resolve(string name, string appDir, PeMachine machine)
    {
        if (IsApiSet(name))
        {
            var key = Regex.Replace(name, @"\.dll$", "", RegexOptions.IgnoreCase).ToLowerInvariant();
            return _apiSets is null || _apiSets.Contains(key) ? ("ApiSetSchema", "") : ("NOT_FOUND", null);
        }
        var n = name.Contains('.') ? name : name + ".dll";
        string? hit = Try(appDir, n);
        if (hit is not null) return ("ApplicationDirectory", hit);
        if ((hit = Try(SystemDirFor(machine), n)) is not null) return ("System32", hit);
        if ((hit = Try(_win, n)) is not null) return ("WindowsFolder", hit);
        foreach (var d in _pathDirs) if ((hit = Try(d, n)) is not null) return ("PATH", hit);
        if ((hit = Sxs(n)) is not null) return ("WinSxS", hit);
        return ("NOT_FOUND", null);
    }

    private static string? Try(string dir, string name)
    {
        try { var p = Path.Combine(dir, name); return File.Exists(p) ? p : null; } catch { return null; }
    }

    private string? Sxs(string name)
    {
        if (_sxsCache.TryGetValue(name, out var c)) return c;
        string? found = null;
        try
        {
            var sxs = Path.Combine(_win, "WinSxS");
            if (Directory.Exists(sxs))
                found = Directory.EnumerateFiles(sxs, name, new System.IO.EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, MaxRecursionDepth = 2 }).FirstOrDefault();
        }
        catch { }
        _sxsCache[name] = found;
        return found;
    }
}
