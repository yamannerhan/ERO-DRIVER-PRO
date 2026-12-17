using System.Net;
using System.Net.NetworkInformation;
using System.ServiceProcess;
using EroDriverPro.Core;

namespace EroDriverPro.Services;

public static class MaintenanceService
{
    private static string Sys(string exe) => Path.Combine(Environment.SystemDirectory, exe);

    public static Task<int> Dism(string verb, Action<string> log, Action<double> pct, CancellationToken ct)
        => Run(Sys("dism.exe"), new[] { "/Online", "/Cleanup-Image", verb }, false, log, pct, ct);

    public static Task<int> Sfc(Action<string> log, Action<double> pct, CancellationToken ct)
        => Run(Sys("sfc.exe"), new[] { "/scannow" }, true, log, pct, ct);

    /// <summary>Yalnızca okuma: düzeltme yapmaz (/f yok).</summary>
    public static Task<int> ChkdskReadOnly(string drive, Action<string> log, Action<double> pct, CancellationToken ct)
        => Run(Sys("chkdsk.exe"), new[] { drive }, false, log, pct, ct);

    private static async Task<int> Run(string exe, string[] args, bool utf16, Action<string> log, Action<double> pct, CancellationToken ct)
    {
        var rx = new System.Text.RegularExpressions.Regex(@"%\s*(\d{1,3})|(\d{1,3}(?:[.,]\d)?)\s*%");
        return await ProcessRunner.RunAsync(exe, args, l =>
        {
            log(l);
            var m = rx.Match(l);
            if (m.Success && double.TryParse((m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value).Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) && v is >= 0 and <= 100) pct(v / 100);
        }, ct, null, utf16 ? System.Text.Encoding.Unicode : null);
    }

    public static async Task<List<string>> NetworkDiagnosticsAsync(CancellationToken ct)
    {
        var lines = new List<string>();
        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces().Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback))
        {
            var ip = nic.GetIPProperties();
            lines.Add($"Bağdaştırıcı: {nic.Name} ({nic.NetworkInterfaceType}) — IP: {string.Join(", ", ip.UnicastAddresses.Where(a => a.Address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork).Select(a => a.Address))} — Ağ geçidi: {string.Join(", ", ip.GatewayAddresses.Select(g => g.Address))} — DNS: {string.Join(", ", ip.DnsAddresses)}");
            foreach (var gw in ip.GatewayAddresses.Select(g => g.Address).Where(a => a.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork))
                lines.Add(await PingAsync(gw.ToString(), "Ağ geçidi"));
        }
        lines.Add(await PingAsync("1.1.1.1", "İnternet (1.1.1.1)"));
        try { var sw = System.Diagnostics.Stopwatch.StartNew(); var h = await Dns.GetHostEntryAsync("www.microsoft.com", ct); lines.Add($"DNS çözümleme: www.microsoft.com → {h.AddressList.FirstOrDefault()} ({sw.ElapsedMilliseconds} ms)"); }
        catch (Exception ex) { lines.Add("DNS çözümleme BAŞARISIZ: " + ex.Message); }
        return lines;
    }

    private static async Task<string> PingAsync(string host, string label)
    {
        try { using var p = new Ping(); var r = await p.SendPingAsync(host, 2000); return $"Ping {label} ({host}): {(r.Status == IPStatus.Success ? r.RoundtripTime + " ms" : r.Status.ToString())}"; }
        catch (Exception ex) { return $"Ping {label} ({host}) hata: {ex.Message}"; }
    }

    public static string WindowsUpdateStatus()
    {
        var parts = new List<string>();
        try { using var sc = new ServiceController("wuauserv"); parts.Add($"Windows Update hizmeti: {sc.Status}"); } catch { parts.Add("Windows Update hizmeti: okunamadı"); }
        try
        {
            using var s = new System.Management.ManagementObjectSearcher("SELECT HotFixID,InstalledOn FROM Win32_QuickFixEngineering");
            var last = s.Get().Cast<System.Management.ManagementBaseObject>()
                .Select(o => (Id: o["HotFixID"]?.ToString(), On: DateTime.TryParse(o["InstalledOn"]?.ToString(), out var d) ? d : DateTime.MinValue))
                .OrderByDescending(x => x.On).FirstOrDefault();
            parts.Add(last.Id is null ? "Yüklü güncelleme kaydı bulunamadı." : $"Son güncelleme: {last.Id} ({last.On:dd.MM.yyyy})");
        }
        catch { parts.Add("Güncelleme geçmişi okunamadı."); }
        parts.Add(HealthService.PendingRestart() ? "Yeniden başlatma gerekiyor." : "Yeniden başlatma gerekmiyor.");
        return string.Join("  •  ", parts);
    }

    /// <summary>Sistem geri yükleme noktası (WMI SystemRestore). Yönetici yetkisi ve açık Sistem Koruması gerekir.</summary>
    public static (bool Ok, string Message) CreateRestorePoint(string description)
    {
        try
        {
            using var mc = new System.Management.ManagementClass(@"\\.\root\default", "SystemRestore", null);
            var inp = mc.GetMethodParameters("CreateRestorePoint");
            inp["Description"] = description; inp["RestorePointType"] = 12; inp["EventType"] = 100;
            var res = mc.InvokeMethod("CreateRestorePoint", inp, null);
            var code = Convert.ToInt32(res?["ReturnValue"] ?? -1);
            return code == 0 ? (true, "Geri yükleme noktası oluşturuldu.") : (false, $"Geri yükleme noktası oluşturulamadı (kod {code}). Sistem Koruması kapalı olabilir veya son 24 saat içinde bir nokta oluşturulmuş olabilir.");
        }
        catch (Exception ex) { return (false, "Geri yükleme noktası oluşturulamadı: " + ex.Message + " (yönetici yetkisi gerekir)."); }
    }
}
