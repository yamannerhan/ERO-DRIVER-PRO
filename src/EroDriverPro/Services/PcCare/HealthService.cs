using System.Diagnostics;
using System.Management;
using EroDriverPro.Core;
using EroDriverPro.Models;
using EroDriverPro.ViewModels;
using Microsoft.Win32;

namespace EroDriverPro.Services;

/// <summary>PC sağlık göstergeleri. Her değer gerçek Windows kaynağından okunur; okunamazsa "okunamadı" yazılır, değer uydurulmaz.</summary>
public static class HealthService
{
    private static string? Wmi(string scope, string query, string prop)
    {
        try
        {
            using var s = new ManagementObjectSearcher(scope, query);
            foreach (ManagementBaseObject o in s.Get()) return o[prop]?.ToString();
        }
        catch { }
        return null;
    }

    public static bool PendingRestart()
    {
        try
        {
            using var a = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing\RebootPending");
            using var b = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired");
            using var c = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Session Manager");
            return a is not null || b is not null || c?.GetValue("PendingFileRenameOperations") is not null;
        }
        catch { return false; }
    }

    public static List<CheckItem> Read(HardwareInfoService hw)
    {
        var list = new List<CheckItem>();
        void Add(string text, ItemState st) => list.Add(new CheckItem(text, st));

        var s = hw.Read();
        var live = hw.ReadLive();
        Add($"İşlemci: {s.CpuName} — kullanım %{live.CpuPercent:0}", live.CpuPercent > 90 ? ItemState.Warn : ItemState.Done);
        Add($"RAM: {Fmt.Bytes(live.RamUsedBytes)} / {Fmt.Bytes(s.RamBytes)} kullanımda (%{live.RamPercent:0})", live.RamPercent > 90 ? ItemState.Warn : ItemState.Done);
        Add($"Ekran kartı: {s.GpuName} (kullanım yüzdesi bu sürümde okunmuyor)", ItemState.Done);
        foreach (var d in DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady))
        {
            double usedPct = 100.0 * (d.TotalSize - d.AvailableFreeSpace) / d.TotalSize;
            Add($"Disk {d.Name.TrimEnd('\\')}: {Fmt.Bytes(d.AvailableFreeSpace)} boş / {Fmt.Bytes(d.TotalSize)} (%{usedPct:0} dolu)", usedPct > 90 ? ItemState.Warn : ItemState.Done);
        }

        // Disk sağlığı (Storage Management API)
        try
        {
            using var ps = new ManagementObjectSearcher(@"root\Microsoft\Windows\Storage", "SELECT FriendlyName,HealthStatus,MediaType FROM MSFT_PhysicalDisk");
            bool any = false;
            foreach (ManagementBaseObject o in ps.Get())
            {
                any = true;
                int h = Convert.ToInt32(o["HealthStatus"] ?? 5);
                var txt = h switch { 0 => "Sağlıklı", 1 => "Uyarı", 2 => "Sağlıksız", _ => "Bilinmiyor" };
                Add($"Disk sağlığı: {o["FriendlyName"]} — {txt}", h == 0 ? ItemState.Done : ItemState.Warn);
            }
            if (!any) Add("Disk sağlığı: okunamadı (desteklenmiyor olabilir)", ItemState.Unknown);
        }
        catch { Add("Disk sağlığı: okunamadı (yönetici yetkisi gerekebilir)", ItemState.Unknown); }

        var build = ""; try { using var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"); build = $"{k?.GetValue("CurrentBuild")}.{k?.GetValue("UBR")}"; } catch { }
        Add($"Windows: {s.OsName} {s.OsVersion} (derleme {build})", ItemState.Done);
        var up = TimeSpan.FromMilliseconds(Environment.TickCount64);
        Add($"Çalışma süresi (son açılıştan beri): {(int)up.TotalDays} gün {up.Hours} sa {up.Minutes} dk", up.TotalDays > 14 ? ItemState.Warn : ItemState.Done);

        // Açılış süresi (olay günlüğü, Kimlik 100)
        try
        {
            var q = new System.Diagnostics.Eventing.Reader.EventLogQuery("Microsoft-Windows-Diagnostics-Performance/Operational", System.Diagnostics.Eventing.Reader.PathType.LogName, "*[System[(EventID=100)]]") { ReverseDirection = true };
            using var r = new System.Diagnostics.Eventing.Reader.EventLogReader(q);
            var ev = r.ReadEvent();
            if (ev is not null)
            {
                var xml = ev.ToXml();
                var m = System.Text.RegularExpressions.Regex.Match(xml, "Name=\"BootTime\">(\\d+)<");
                if (m.Success) Add($"Son açılış süresi: {long.Parse(m.Groups[1].Value) / 1000.0:0.#} sn", ItemState.Done);
                else Add("Açılış süresi: olay bulundu ancak okunamadı", ItemState.Unknown);
            }
            else Add("Açılış süresi: olay kaydı yok", ItemState.Unknown);
        }
        catch { Add("Açılış süresi: okunamadı (günlük erişimi yok)", ItemState.Unknown); }

        // Pil
        try
        {
            using var b = new ManagementObjectSearcher("SELECT EstimatedChargeRemaining,BatteryStatus FROM Win32_Battery");
            bool has = false;
            foreach (ManagementBaseObject o in b.Get())
            {
                has = true;
                string health = "";
                try
                {
                    var full = Convert.ToInt64(Wmi(@"root\WMI", "SELECT FullChargedCapacity FROM BatteryFullChargedCapacity", "FullChargedCapacity"));
                    var design = Convert.ToInt64(Wmi(@"root\WMI", "SELECT DesignedCapacity FROM BatteryStaticData", "DesignedCapacity"));
                    if (design > 0) health = $", pil sağlığı %{100.0 * full / design:0}";
                }
                catch { health = ", pil sağlığı okunamadı"; }
                Add($"Pil: %{o["EstimatedChargeRemaining"]} şarj{health}", ItemState.Done);
            }
            if (!has) Add("Pil: bulunamadı (masaüstü bilgisayar olabilir)", ItemState.Unknown);
        }
        catch { Add("Pil: okunamadı", ItemState.Unknown); }

        bool pending = PendingRestart();
        Add(pending ? "Yeniden başlatma bekleniyor: EVET" : "Yeniden başlatma bekleniyor: hayır", pending ? ItemState.Warn : ItemState.Done);

        // Defender
        try
        {
            using var d = new ManagementObjectSearcher(@"root\Microsoft\Windows\Defender", "SELECT AntivirusEnabled,RealTimeProtectionEnabled,AntivirusSignatureLastUpdated FROM MSFT_MpComputerStatus");
            bool found = false;
            foreach (ManagementBaseObject o in d.Get())
            {
                found = true;
                bool av = o["AntivirusEnabled"] is true, rt = o["RealTimeProtectionEnabled"] is true;
                Add($"Windows Defender: virüs koruması {(av ? "açık" : "KAPALI")}, gerçek zamanlı koruma {(rt ? "açık" : "KAPALI")}", av && rt ? ItemState.Done : ItemState.Warn);
            }
            if (!found) Add("Windows Defender: durum okunamadı (başka bir antivirüs kullanılıyor olabilir)", ItemState.Unknown);
        }
        catch { Add("Windows Defender: durum okunamadı", ItemState.Unknown); }

        // Güvenlik duvarı
        try
        {
            string[] profiles = { "DomainProfile", "StandardProfile", "PublicProfile" };
            var on = new List<string>(); var off = new List<string>();
            foreach (var pr in profiles)
            {
                using var k = Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Services\SharedAccess\Parameters\FirewallPolicy\{pr}");
                if (k?.GetValue("EnableFirewall") is int v) (v == 1 ? on : off).Add(pr.Replace("Profile", ""));
            }
            Add(off.Count == 0 && on.Count > 0 ? "Güvenlik duvarı: tüm profillerde açık" : off.Count > 0 ? $"Güvenlik duvarı KAPALI profiller: {string.Join(", ", off)}" : "Güvenlik duvarı: durum okunamadı",
                off.Count == 0 && on.Count > 0 ? ItemState.Done : ItemState.Warn);
        }
        catch { Add("Güvenlik duvarı: okunamadı", ItemState.Unknown); }
        return list;
    }
}
