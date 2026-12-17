using System.Diagnostics;
using System.Management;
using EroDriverPro.Core;
using EroDriverPro.Models;

namespace EroDriverPro.Services;

/// <summary>
/// Gerçek sistem taraması. İlerleme yüzdesi yalnızca fiilen tamamlanan işten hesaplanır.
/// Aşama 1'de çalışan aşamalar: Donanım Algılama, Sürücü Taraması, Sistem Temizliği (yalnızca boyut ölçümü, silme yok).
/// DLL Analizi, Oyun Optimizasyonu ve Sistem Onarımı henüz yazılmadığı için "Yakında" olarak işaretlenir.
/// </summary>
public sealed class ScanService
{
    public static readonly string[] StageNames =
        { "Donanım Algılama", "Sürücü Taraması", "DLL Analizi", "Sistem Temizliği", "Oyun Optimizasyonu", "Sistem Onarımı" };

    private readonly HardwareInfoService _hardware;
    public ScanService(HardwareInfoService hardware) => _hardware = hardware;

    public Task<ScanResult> RunAsync(IProgress<ScanProgress> progress, CancellationToken ct)
        => Task.Run(() => Run(progress, ct), ct);

    private ScanResult Run(IProgress<ScanProgress> progress, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        long items = 0;
        double overall = 0;
        var lastReport = TimeSpan.Zero;

        void Report(int stage, ItemState state, bool force = true)
        {
            if (!force && sw.Elapsed - lastReport < TimeSpan.FromMilliseconds(80)) return;
            lastReport = sw.Elapsed;
            var secs = sw.Elapsed.TotalSeconds;
            var rate = secs > 0.2 ? items / secs : 0;
            TimeSpan? rem = overall > 0.03 && overall < 1 ? TimeSpan.FromSeconds(secs * (1 - overall) / overall) : null;
            progress.Report(new ScanProgress(stage, state, overall, items, rate, rem));
        }

        // 0 — Donanım algılama
        Report(0, ItemState.Running);
        _hardware.Read();
        items += 5;
        overall = 0.05;
        Report(0, ItemState.Done);
        ct.ThrowIfCancellationRequested();

        // 1 — Sürücü taraması (Win32_PnPEntity)
        Report(1, ItemState.Running);
        var devices = new List<(string Name, int Code)>();
        try
        {
            using var s = new ManagementObjectSearcher("SELECT Name,ConfigManagerErrorCode FROM Win32_PnPEntity");
            foreach (ManagementBaseObject o in s.Get())
                devices.Add((o["Name"]?.ToString() ?? "Bilinmeyen aygıt", Convert.ToInt32(o["ConfigManagerErrorCode"] ?? 0)));
        }
        catch (Exception ex) { Log.Error("PnP sorgusu başarısız", ex); }

        var problems = new List<DeviceProblem>();
        for (int i = 0; i < devices.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var (name, code) = devices[i];
            // 0 = sorunsuz, 22 = kullanıcı tarafından devre dışı (hata değil), 28 = sürücü yüklü değil
            if (code == 28) problems.Add(new DeviceProblem(name, code, ProblemKind.Missing));
            else if (code != 0 && code != 22) problems.Add(new DeviceProblem(name, code, ProblemKind.Failed));
            items++;
            overall = 0.05 + 0.35 * (i + 1) / devices.Count;
            Report(1, ItemState.Running, force: false);
        }
        overall = 0.40;
        Report(1, ItemState.Done);

        // 2 — DLL analizi (Aşama 3'te eklenecek)
        Report(2, ItemState.Unavailable);

        // 3 — Sistem temizliği (yalnızca ölçüm)
        Report(3, ItemState.Running);
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var roots = new[]
        {
            Path.GetTempPath(),
            Path.Combine(windows, "Temp"),
            Path.Combine(windows, "SoftwareDistribution", "Download")
        };
        var sizes = new long[roots.Length];
        var entryLists = roots.Select(SafeTopLevel).ToArray();
        int totalEntries = Math.Max(1, entryLists.Sum(l => l.Count));
        int doneEntries = 0;
        var opt = new System.IO.EnumerationOptions { IgnoreInaccessible = true, RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint };

        for (int r = 0; r < roots.Length; r++)
        {
            foreach (var entry in entryLists[r])
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    if (Directory.Exists(entry))
                    {
                        foreach (var f in new DirectoryInfo(entry).EnumerateFiles("*", opt))
                        {
                            try { sizes[r] += f.Length; items++; } catch { }
                            if ((items & 63) == 0) Report(3, ItemState.Running, force: false);
                        }
                    }
                    else { sizes[r] += new FileInfo(entry).Length; items++; }
                }
                catch (Exception ex) when (ex is UnauthorizedAccessException or IOException) { }
                doneEntries++;
                overall = 0.40 + 0.60 * doneEntries / totalEntries;
                Report(3, ItemState.Running, force: false);
            }
        }
        overall = 1.0;
        Report(3, ItemState.Done);

        // 4, 5 — sonraki aşamalar
        Report(4, ItemState.Unavailable);
        Report(5, ItemState.Unavailable);

        sw.Stop();
        Log.Info($"Tarama tamamlandı: {devices.Count} aygıt, {problems.Count} sorun, {items} öğe, {sw.Elapsed.TotalSeconds:0.0} sn");
        return new ScanResult(DateTime.Now, sw.Elapsed, items, devices.Count, problems, sizes[0], sizes[1], sizes[2]);
    }

    private static List<string> SafeTopLevel(string root)
    {
        try
        {
            if (!Directory.Exists(root)) return new List<string>();
            return Directory.EnumerateFileSystemEntries(root, "*", new System.IO.EnumerationOptions { IgnoreInaccessible = true }).ToList();
        }
        catch { return new List<string>(); }
    }
}
