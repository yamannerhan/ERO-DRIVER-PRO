using System.Runtime.InteropServices;
using System.Text.Json;
using EroDriverPro.Core;

namespace EroDriverPro.Services;

public sealed class BackupConfig
{
    public string Destination { get; set; } = "";
    public string? PasswordProtected { get; set; }
    public List<string> Folders { get; set; } = new();
    public bool ScheduleEnabled { get; set; }
    public string ScheduleTime { get; set; } = "21:00";
    public string ScheduleFrequency { get; set; } = "GÜNLÜK";

    public static string FilePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "EroDriverPro", "backup-config.json");

    public static BackupConfig Load()
    {
        try { return File.Exists(FilePath) ? JsonSerializer.Deserialize<BackupConfig>(File.ReadAllText(FilePath)) ?? new() : new(); }
        catch (Exception ex) { Log.Warn("Yedek ayarı okunamadı", ex); return new(); }
    }

    public void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
    }

    public string? Password => SecretStore.Unprotect(PasswordProtected);
    public void SetPassword(string pw) => PasswordProtected = SecretStore.Protect(pw);
}

public static class DestinationCheck
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool GetDiskFreeSpaceEx(string dir, out ulong freeAvail, out ulong total, out ulong totalFree);

    public static string RootOf(string path)
    {
        var full = Path.GetFullPath(path);
        return Path.GetPathRoot(full) ?? full;
    }

    /// <summary>Hedefi denetler. Bağlantı kopmuşsa ASLA başka hedefe geçmez; yalnızca bildirir.</summary>
    public static (bool Ok, string Message, long Free) Check(string dest, long needBytes)
    {
        if (string.IsNullOrWhiteSpace(dest)) return (false, "Yedek hedefi seçilmedi.", 0);
        string root;
        try { root = RootOf(dest); } catch { return (false, "Hedef yolu geçersiz.", 0); }
        if (!Directory.Exists(root)) return (false, $"Hedef bulunamadı: {root} (USB disk çıkarılmış veya ağ bağlantısı kopmuş olabilir). Hedef otomatik olarak değiştirilmedi.", 0);
        var probe = Directory.Exists(dest) ? dest : root;
        if (!GetDiskFreeSpaceEx(probe, out var free, out _, out _)) return (true, "Boş alan okunamadı; yine de devam edilebilir.", -1);
        if (needBytes > 0 && (long)free < needBytes) return (false, $"Hedefte yeterli alan yok: boş {Fmt.Bytes((long)free)}, gereken tahmini {Fmt.Bytes(needBytes)}.", (long)free);
        return (true, $"Hedef hazır, boş alan {Fmt.Bytes((long)free)}.", (long)free);
    }

    public static long EstimateBytes(IEnumerable<string> folders, int budgetSeconds, out bool complete)
    {
        long total = 0; complete = true;
        var deadline = DateTime.UtcNow.AddSeconds(budgetSeconds);
        var opt = new System.IO.EnumerationOptions { IgnoreInaccessible = true, RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint };
        foreach (var f in folders.Where(Directory.Exists))
            foreach (var fi in new DirectoryInfo(f).EnumerateFiles("*", opt))
            {
                try { total += fi.Length; } catch { }
                if (DateTime.UtcNow > deadline) { complete = false; return total; }
            }
        return total;
    }
}
