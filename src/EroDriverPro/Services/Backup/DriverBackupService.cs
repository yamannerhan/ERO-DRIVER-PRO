using System.ComponentModel;
using System.Management;
using System.Text.RegularExpressions;
using EroDriverPro.Core;

namespace EroDriverPro.Services;

public sealed record Oem3rdPartyDriver(string InfName, string DeviceName, string Provider, string Version, string HardwareId, string DeviceClass);

/// <summary>Üçüncü taraf sürücüleri Windows'un pnputil ve DISM araçlarıyla dışa/içe aktarır. Uyumsuz sürücü zorla kurulmaz (/force kullanılmaz).</summary>
public static class DriverBackupService
{
    public static string DefaultDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "ERO-DRIVER-PRO", "Surucu-Yedekleri");
    private static string Pnp => Path.Combine(Environment.SystemDirectory, "pnputil.exe");
    private static string Dism => Path.Combine(Environment.SystemDirectory, "dism.exe");

    public static List<Oem3rdPartyDriver> ListThirdParty()
    {
        var list = new List<Oem3rdPartyDriver>();
        using var s = new ManagementObjectSearcher("SELECT DeviceName,DriverProviderName,DriverVersion,InfName,HardWareID,DeviceClass FROM Win32_PnPSignedDriver WHERE InfName LIKE 'oem%'");
        foreach (ManagementBaseObject o in s.Get())
        {
            var inf = o["InfName"]?.ToString(); var name = o["DeviceName"]?.ToString();
            if (string.IsNullOrEmpty(inf) || string.IsNullOrEmpty(name)) continue;
            list.Add(new Oem3rdPartyDriver(inf, name, o["DriverProviderName"]?.ToString() ?? "", o["DriverVersion"]?.ToString() ?? "", o["HardWareID"]?.ToString() ?? "", o["DeviceClass"]?.ToString() ?? ""));
        }
        return list.OrderBy(d => d.Provider).ThenBy(d => d.DeviceName).ToList();
    }

    public static async Task<int> ExportInfAsync(string inf, string destDir, Action<string> log, CancellationToken ct)
    {
        Directory.CreateDirectory(destDir);
        return await ProcessRunner.RunAsync(Pnp, new[] { "/export-driver", inf, destDir }, log, ct);
    }

    public static Task<int> ExportAllAsync(string destDir, Action<string> log, CancellationToken ct)
    {
        Directory.CreateDirectory(destDir);
        return ProcessRunner.RunAsync(Dism, new[] { "/Online", "/Export-Driver", "/Destination:" + destDir }, log, ct);
    }

    /// <summary>Yedek klasörünü doğrular: her INF için varsa katalog (.cat) ve sürücü dosyalarının bulunduğunu denetler.</summary>
    public static (int Infs, int Problems, List<string> Notes) Verify(string dir)
    {
        var notes = new List<string>(); int problems = 0;
        var infs = Directory.Exists(dir) ? Directory.GetFiles(dir, "*.inf", SearchOption.AllDirectories) : Array.Empty<string>();
        foreach (var inf in infs)
        {
            var text = File.ReadAllText(inf);
            var cat = Regex.Match(text, @"^\s*CatalogFile(?:\.\w+)?\s*=\s*(\S+)", RegexOptions.Multiline | RegexOptions.IgnoreCase);
            if (cat.Success && !File.Exists(Path.Combine(Path.GetDirectoryName(inf)!, cat.Groups[1].Value.Trim()))) { problems++; notes.Add($"Katalog eksik: {Path.GetFileName(inf)} → {cat.Groups[1].Value}"); }
            if (Directory.GetFiles(Path.GetDirectoryName(inf)!).Length < 2) { problems++; notes.Add($"Sürücü dosyası eksik görünüyor: {inf}"); }
        }
        return (infs.Length, problems, notes);
    }

    public static Task<int> RestoreAsync(string dir, Action<string> log, CancellationToken ct)
        => ProcessRunner.RunAsync(Pnp, new[] { "/add-driver", Path.Combine(dir, "*.inf"), "/subdirs", "/install" }, log, ct);
}
