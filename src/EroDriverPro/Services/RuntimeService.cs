using EroDriverPro.Models;
using Microsoft.Win32;

namespace EroDriverPro.Services;

/// <summary>Kurulu Visual C++ çalışma zamanlarını kayıt defterinden okur. İndirme yalnızca Microsoft'un resmî adreslerinden yapılır.</summary>
public static class RuntimeService
{
    public const string OfficialSigner = "Microsoft Corporation";
    // Resmî Microsoft kısa bağlantıları (aka.ms). İndirilen dosyanın imzası ayrıca doğrulanır.
    public const string Vc2015x64 = "https://aka.ms/vs/17/release/vc_redist.x64.exe";
    public const string Vc2015x86 = "https://aka.ms/vs/17/release/vc_redist.x86.exe";
    public const string Vc2013x64 = "https://aka.ms/highdpimfc2013x64enu";
    public const string Vc2013x86 = "https://aka.ms/highdpimfc2013x86enu";

    public static List<(string Name, string Version)> ReadInstalled()
    {
        var list = new List<(string, string)>();
        foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
        {
            try
            {
                using var hk = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
                using var key = hk.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall");
                if (key is null) continue;
                foreach (var sub in key.GetSubKeyNames())
                {
                    using var k = key.OpenSubKey(sub);
                    var name = k?.GetValue("DisplayName") as string;
                    if (string.IsNullOrWhiteSpace(name)) continue;
                    list.Add((name, k!.GetValue("DisplayVersion") as string ?? ""));
                }
            }
            catch { }
        }
        return list;
    }

    public static List<RuntimeFamily> Evaluate(IReadOnlyList<(string Name, string Version)>? installed = null)
    {
        installed ??= ReadInstalled();
        RuntimeFamily Family(string label, string arch, bool rec, string[] years, string? url)
        {
            var hit = installed.FirstOrDefault(i =>
                i.Name.Contains("Visual C++", StringComparison.OrdinalIgnoreCase) &&
                i.Name.Contains("Redistributable", StringComparison.OrdinalIgnoreCase) &&
                i.Name.Contains($"({arch})", StringComparison.OrdinalIgnoreCase) &&
                years.Any(y => i.Name.Contains(y, StringComparison.OrdinalIgnoreCase)));
            return new RuntimeFamily(label, arch, rec, hit.Name is not null, hit.Version ?? "", url);
        }
        var y1522 = new[] { "2015", "2017", "2019", "2022" };
        return new List<RuntimeFamily>
        {
            Family("Visual C++ 2015-2022", "x64", true, y1522, Vc2015x64),
            Family("Visual C++ 2015-2022", "x86", true, y1522, Vc2015x86),
            Family("Visual C++ 2013", "x64", false, new[] { "2013" }, Vc2013x64),
            Family("Visual C++ 2013", "x86", false, new[] { "2013" }, Vc2013x86),
            Family("Visual C++ 2012", "x64", false, new[] { "2012" }, null),
            Family("Visual C++ 2012", "x86", false, new[] { "2012" }, null),
            Family("Visual C++ 2010", "x64", false, new[] { "2010" }, null),
            Family("Visual C++ 2010", "x86", false, new[] { "2010" }, null),
        };
    }

    public static async Task DownloadAsync(string url, string dest, IProgress<double> progress, CancellationToken ct)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        http.DefaultRequestHeaders.Add("User-Agent", "ERO-DRIVER-PRO");
        using var resp = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
        resp.EnsureSuccessStatusCode();
        long total = resp.Content.Headers.ContentLength ?? -1;
        await using var src = await resp.Content.ReadAsStreamAsync(ct);
        await using var dst = File.Create(dest);
        var buf = new byte[81920]; long done = 0; int n;
        while ((n = await src.ReadAsync(buf, ct)) > 0)
        {
            await dst.WriteAsync(buf.AsMemory(0, n), ct);
            done += n;
            if (total > 0) progress.Report((double)done / total);
        }
        progress.Report(1);
    }
}
