using System.ComponentModel;
using System.Diagnostics;
using Microsoft.Win32;

namespace EroDriverPro.Services;

public sealed class StartupEntry
{
    public string Name = "", Command = "", ExePath = "", Location = "", ValueName = "", Approved = "Run";
    public bool Machine, Enabled = true;
}

public sealed class StartupRow
{
    public StartupRow(StartupEntry e, string publisher, string signature)
    { Entry = e; Name = e.Name; Publisher = publisher; Path = e.ExePath; Location = e.Location; Signature = signature; Status = e.Enabled ? "Etkin" : "Devre dışı"; }
    [Browsable(false)] public StartupEntry Entry { get; }
    [DisplayName("Uygulama")] public string Name { get; }
    [DisplayName("Yayıncı")] public string Publisher { get; }
    [DisplayName("Dosya yolu")] public string Path { get; }
    [DisplayName("Başlangıç konumu")] public string Location { get; }
    [DisplayName("Dijital imza")] public string Signature { get; }
    [DisplayName("Durum")] public string Status { get; }
}

/// <summary>Başlangıç uygulamaları. Etkin/devre dışı durumu Windows'un kendi StartupApproved mekanizmasıyla yönetilir; hiçbir dosya veya kayıt silinmez.</summary>
public static class StartupService
{
    private const string ApprovedRoot = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\";

    public static string ExtractExe(string command)
    {
        var c = Environment.ExpandEnvironmentVariables(command.Trim());
        if (c.StartsWith('"')) { var end = c.IndexOf('"', 1); return end > 1 ? c[1..end] : c.Trim('"'); }
        var idx = c.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        return idx > 0 ? c[..(idx + 4)] : c;
    }

    private static bool ReadApproved(bool machine, string sub, string valueName)
    {
        try
        {
            using var k = (machine ? Registry.LocalMachine : Registry.CurrentUser).OpenSubKey(ApprovedRoot + sub);
            if (k?.GetValue(valueName) is byte[] b && b.Length > 0) return (b[0] & 1) == 0;
        }
        catch { }
        return true;
    }

    public static List<StartupEntry> Enumerate()
    {
        var list = new List<StartupEntry>();
        void Reg(RegistryHive hive, RegistryView view, string path, string loc, string approved, bool machine)
        {
            try
            {
                using var root = RegistryKey.OpenBaseKey(hive, view);
                using var k = root.OpenSubKey(path);
                if (k is null) return;
                foreach (var n in k.GetValueNames())
                {
                    var cmd = k.GetValue(n)?.ToString() ?? "";
                    list.Add(new StartupEntry { Name = n, Command = cmd, ExePath = ExtractExe(cmd), Location = loc, ValueName = n, Approved = approved, Machine = machine, Enabled = ReadApproved(machine, approved, n) });
                }
            }
            catch { }
        }
        Reg(RegistryHive.CurrentUser, RegistryView.Default, @"Software\Microsoft\Windows\CurrentVersion\Run", "HKCU\\...\\Run", "Run", false);
        Reg(RegistryHive.LocalMachine, RegistryView.Registry64, @"Software\Microsoft\Windows\CurrentVersion\Run", "HKLM\\...\\Run", "Run", true);
        Reg(RegistryHive.LocalMachine, RegistryView.Registry32, @"Software\Microsoft\Windows\CurrentVersion\Run", "HKLM\\WOW6432Node\\...\\Run", "Run32", true);
        foreach (var (dir, machine, loc) in new[] { (Environment.GetFolderPath(Environment.SpecialFolder.Startup), false, "Başlangıç klasörü (kullanıcı)"), (Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup), true, "Başlangıç klasörü (tüm kullanıcılar)") })
        {
            try
            {
                if (!Directory.Exists(dir)) continue;
                foreach (var f in Directory.GetFiles(dir).Where(f => !f.EndsWith("desktop.ini", StringComparison.OrdinalIgnoreCase)))
                    list.Add(new StartupEntry { Name = Path.GetFileNameWithoutExtension(f), Command = f, ExePath = f, Location = loc, ValueName = Path.GetFileName(f), Approved = "StartupFolder", Machine = machine, Enabled = ReadApproved(machine, "StartupFolder", Path.GetFileName(f)) });
            }
            catch { }
        }
        return list;
    }

    public static StartupRow ToRow(StartupEntry e)
    {
        string pub = "—", sig = "Dosya bulunamadı";
        try
        {
            if (File.Exists(e.ExePath))
            {
                pub = FileVersionInfo.GetVersionInfo(e.ExePath).CompanyName ?? "—";
                if (e.ExePath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                {
                    var r = AuthenticodeVerifier.Verify(e.ExePath);
                    sig = r.Valid ? $"İmzalı ({r.Signer})" : "İmzasız veya katalog imzalı";
                }
                else sig = "Kısayol/komut dosyası";
            }
        }
        catch { }
        return new StartupRow(e, string.IsNullOrWhiteSpace(pub) ? "—" : pub, sig);
    }

    public static bool SetEnabled(StartupEntry e, bool enable, out string error)
    {
        error = "";
        try
        {
            using var k = (e.Machine ? Registry.LocalMachine : Registry.CurrentUser).CreateSubKey(ApprovedRoot + e.Approved, true);
            var data = new byte[12];
            data[0] = enable ? (byte)2 : (byte)3;
            if (!enable) BitConverter.GetBytes(DateTime.UtcNow.ToFileTimeUtc()).CopyTo(data, 4);
            k.SetValue(e.ValueName, data, RegistryValueKind.Binary);
            e.Enabled = enable;
            return true;
        }
        catch (Exception ex) { error = e.Machine ? "Tüm kullanıcılar için olan öğeleri değiştirmek yönetici yetkisi gerektirir. " + ex.Message : ex.Message; return false; }
    }
}
