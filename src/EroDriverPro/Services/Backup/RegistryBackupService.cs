using System.ComponentModel;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using EroDriverPro.Core;

namespace EroDriverPro.Services;

public sealed record RegBackupMeta(string Key, string File, DateTime ExportedAt, string WindowsVersion, string Architecture, string MachineName, long SizeBytes, string Sha256);

public sealed record RegBackupRow(
    [property: DisplayName("Kayıt defteri dalı")] string Key,
    [property: DisplayName("Tarih")] string Date,
    [property: DisplayName("Windows")] string Windows,
    [property: DisplayName("Boyut")] string Size,
    [property: DisplayName("Doğrulama")] string Valid,
    [property: Browsable(false)] RegBackupMeta Meta,
    [property: Browsable(false)] string MetaPath);

/// <summary>Seçili kayıt defteri dallarını Windows'un reg.exe aracıyla dışa/içe aktarır. Tüm kayıt defterini körlemesine dışa aktarmaz.</summary>
public static class RegistryBackupService
{
    public static string DefaultDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "EroDriverPro", "registry-backups");
    private static string RegExe => Path.Combine(Environment.SystemDirectory, "reg.exe");

    private static readonly string[] BlockedHklm = { "SAM", "SECURITY", "SYSTEM", "HARDWARE", "BCD00000000", "COMPONENTS", "DRIVERS" };

    /// <summary>Anahtarı normalleştirir; izin verilmeyen dalları reddeder. Dönüş: (geçerli, ileti, tam anahtar, geniş uyarısı)</summary>
    public static (bool Ok, string Message, string Key, bool Wide) Validate(string raw)
    {
        var k = (raw ?? "").Trim().Trim('"').TrimEnd('\\');
        if (k.Length == 0) return (false, "Anahtar boş.", "", false);
        k = k.Replace("HKCU\\", "HKEY_CURRENT_USER\\", StringComparison.OrdinalIgnoreCase).Replace("HKLM\\", "HKEY_LOCAL_MACHINE\\", StringComparison.OrdinalIgnoreCase);
        if (k.Equals("HKCU", StringComparison.OrdinalIgnoreCase)) k = "HKEY_CURRENT_USER";
        if (k.Equals("HKEY_CURRENT_USER", StringComparison.OrdinalIgnoreCase)) return (true, "", "HKEY_CURRENT_USER", true);
        if (k.StartsWith("HKEY_CURRENT_USER\\", StringComparison.OrdinalIgnoreCase)) return (true, "", k, false);
        if (k.StartsWith("HKEY_LOCAL_MACHINE\\", StringComparison.OrdinalIgnoreCase))
        {
            var rest = k["HKEY_LOCAL_MACHINE\\".Length..];
            var top = rest.Split('\\')[0];
            if (BlockedHklm.Contains(top, StringComparer.OrdinalIgnoreCase)) return (false, $"HKLM\\{top} dışa aktarılamaz (korumalı sistem dalı).", "", false);
            if (!top.Equals("SOFTWARE", StringComparison.OrdinalIgnoreCase)) return (false, "HKLM altında yalnızca SOFTWARE dalı desteklenir.", "", false);
            return (true, "", k, rest.Equals("SOFTWARE", StringComparison.OrdinalIgnoreCase));
        }
        return (false, "Yalnızca HKEY_CURRENT_USER ve HKEY_LOCAL_MACHINE\\SOFTWARE altındaki dallar desteklenir. Kök dalların tamamı dışa aktarılmaz.", "", false);
    }

    public static async Task<RegBackupMeta> ExportAsync(string key, string dir, Action<string> log, CancellationToken ct)
    {
        Directory.CreateDirectory(dir);
        var safe = new string(key.Select(c => char.IsLetterOrDigit(c) ? c : '_').ToArray());
        var file = Path.Combine(dir, $"{safe}-{DateTime.Now:yyyyMMdd-HHmmss}.reg");
        int rc = await ProcessRunner.RunAsync(RegExe, new[] { "export", key, file, "/y" }, log, ct);
        if (rc != 0) throw new InvalidOperationException($"reg export başarısız (kod {rc}). Anahtar yok veya erişim engelli olabilir.");
        var (ok, msg) = ValidateFile(file);
        if (!ok) { try { File.Delete(file); } catch { } throw new InvalidOperationException("Dışa aktarılan dosya doğrulanamadı: " + msg); }
        var meta = new RegBackupMeta(key, file, DateTime.Now, Environment.OSVersion.VersionString, Environment.Is64BitOperatingSystem ? "x64" : "x86", Environment.MachineName, new FileInfo(file).Length, Sha(file));
        File.WriteAllText(file + ".json", JsonSerializer.Serialize(meta, new JsonSerializerOptions { WriteIndented = true }));
        return meta;
    }

    public static (bool Ok, string Message) ValidateFile(string file)
    {
        try
        {
            var fi = new FileInfo(file);
            if (!fi.Exists || fi.Length < 20) return (false, "dosya boş veya yok");
            using var sr = new StreamReader(file, Encoding.Unicode, true);
            var first = sr.ReadLine() ?? "";
            return first.Contains("Windows Registry Editor", StringComparison.OrdinalIgnoreCase) ? (true, "geçerli .reg başlığı") : (false, "geçerli bir .reg başlığı yok");
        }
        catch (Exception ex) { return (false, ex.Message); }
    }

    public static string Sha(string file) { using var fs = File.OpenRead(file); return Convert.ToHexString(SHA256.HashData(fs)); }

    public static List<RegBackupRow> List(string dir)
    {
        var rows = new List<RegBackupRow>();
        if (!Directory.Exists(dir)) return rows;
        foreach (var mp in Directory.GetFiles(dir, "*.reg.json").OrderByDescending(f => f))
        {
            try
            {
                var m = JsonSerializer.Deserialize<RegBackupMeta>(File.ReadAllText(mp))!;
                var file = Path.Combine(Path.GetDirectoryName(mp)!, Path.GetFileName(m.File));
                string valid = !File.Exists(file) ? "Dosya yok" : Sha(file) == m.Sha256 && ValidateFile(file).Ok ? "Geçerli" : "BOZUK / değiştirilmiş";
                rows.Add(new RegBackupRow(m.Key, m.ExportedAt.ToString("dd.MM.yyyy HH:mm"), m.WindowsVersion, Fmt.Bytes(m.SizeBytes), valid, m with { File = file }, mp));
            }
            catch { }
        }
        return rows;
    }

    public static Task<int> ImportAsync(string file, Action<string> log, CancellationToken ct)
        => ProcessRunner.RunAsync(RegExe, new[] { "import", file }, log, ct);
}
