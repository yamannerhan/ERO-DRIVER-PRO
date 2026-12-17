using System.Runtime.InteropServices;
using EroDriverPro.Core;

namespace EroDriverPro.Services;

public sealed record CleanFile(string Path, long Size);

public sealed class CleanCategory
{
    public required string Key { get; init; }
    public required string Title { get; init; }
    public required string Description { get; init; }
    public bool RequiresAdmin { get; init; }
    public bool DefaultSelected { get; init; }
    public bool IsRecycleBin { get; init; }
    public List<string> Roots { get; } = new();
    public List<CleanFile> Files { get; } = new();
    public long RecycleBytes { get; set; }
    public long Bytes => IsRecycleBin ? RecycleBytes : Files.Sum(f => f.Size);
}

/// <summary>
/// Disk temizleyici. Önce tarar, silmeden önce önizleme verir. Yeniden ayrışma noktalarını (symlink/junction) takip etmez,
/// son 24 saatte değişen dosyalara dokunmaz ve yalnızca kategori kökünün altındaki dosyaları siler. Kişisel klasörlere (Belgeler, Masaüstü, İndirilenler, Resimler) hiç bakmaz.
/// </summary>
public static class CleanerService
{
    [StructLayout(LayoutKind.Sequential, Pack = 4)] private struct SHQUERYRBINFO { public int cbSize; public long i64Size; public long i64NumItems; }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern int SHQueryRecycleBin(string? root, ref SHQUERYRBINFO info);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern int SHEmptyRecycleBin(IntPtr hwnd, string? root, uint flags);

    private static readonly System.IO.EnumerationOptions Walk = new() { IgnoreInaccessible = true, RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint };

    private static string Env(Environment.SpecialFolder f) => Environment.GetFolderPath(f);

    public static List<CleanCategory> Define()
    {
        var local = Env(Environment.SpecialFolder.LocalApplicationData);
        var win = Env(Environment.SpecialFolder.Windows);
        var list = new List<CleanCategory>
        {
            new() { Key = "usertemp", Title = "Kullanıcı geçici dosyaları", Description = "Geçerli kullanıcının TEMP klasörü (son 24 saatte değişenler korunur).", DefaultSelected = true },
            new() { Key = "wintemp", Title = "Windows geçici dosyaları", Description = "Windows\\Temp (yönetici yetkisi gerekir; son 24 saatte değişenler korunur).", RequiresAdmin = true, DefaultSelected = true },
            new() { Key = "thumbs", Title = "Küçük resim ve simge önbelleği", Description = "Gezgin küçük resim önbelleği; kullanımdaki dosyalar atlanır, Windows yeniden oluşturur.", DefaultSelected = true },
            new() { Key = "dumps", Title = "Eski çökme dökümleri", Description = "CrashDumps, Minidump ve MEMORY.DMP dosyaları.", DefaultSelected = true },
            new() { Key = "wer", Title = "Windows hata raporları", Description = "Hata raporlama arşivi ve kuyruğu.", DefaultSelected = false },
            new() { Key = "chrome", Title = "Google Chrome önbelleği", Description = "Yalnızca önbellek; geçmiş, şifre ve çerezlere dokunulmaz. Tarayıcıyı kapatın.", DefaultSelected = false },
            new() { Key = "edge", Title = "Microsoft Edge önbelleği", Description = "Yalnızca önbellek; geçmiş, şifre ve çerezlere dokunulmaz. Tarayıcıyı kapatın.", DefaultSelected = false },
            new() { Key = "firefox", Title = "Mozilla Firefox önbelleği", Description = "Yalnızca cache2 önbelleği. Tarayıcıyı kapatın.", DefaultSelected = false },
            new() { Key = "cbslogs", Title = "Eski Windows servis günlükleri", Description = "Windows\\Logs\\CBS içindeki 30 günden eski .log dosyaları (yönetici yetkisi gerekir).", RequiresAdmin = true, DefaultSelected = false },
            new() { Key = "recycle", Title = "Geri Dönüşüm Kutusu", Description = "Kutudaki dosyalar kalıcı silinir. Kişisel dosya içerebilir; varsayılan olarak seçili gelmez.", IsRecycleBin = true, DefaultSelected = false },
        };
        void R(string key, params string[] roots) => list.First(c => c.Key == key).Roots.AddRange(roots.Where(r => !string.IsNullOrEmpty(r)));
        R("usertemp", Path.GetTempPath());
        R("wintemp", Path.Combine(win, "Temp"));
        R("thumbs", Path.Combine(local, "Microsoft", "Windows", "Explorer"));
        R("dumps", Path.Combine(local, "CrashDumps"), Path.Combine(win, "Minidump"), Path.Combine(win, "MEMORY.DMP"));
        R("wer", Path.Combine(local, "Microsoft", "Windows", "WER", "ReportArchive"), Path.Combine(local, "Microsoft", "Windows", "WER", "ReportQueue"));
        R("cbslogs", Path.Combine(win, "Logs", "CBS"));
        foreach (var (key, userData) in new[] { ("chrome", Path.Combine(local, "Google", "Chrome", "User Data")), ("edge", Path.Combine(local, "Microsoft", "Edge", "User Data")) })
        {
            if (!Directory.Exists(userData)) continue;
            foreach (var prof in SafeDirs(userData).Where(d => Path.GetFileName(d) is "Default" || Path.GetFileName(d).StartsWith("Profile ")))
                foreach (var sub in new[] { Path.Combine("Cache", "Cache_Data"), "Code Cache", "GPUCache" }) R(key, Path.Combine(prof, sub));
        }
        var ff = Path.Combine(local, "Mozilla", "Firefox", "Profiles");
        if (Directory.Exists(ff)) foreach (var p in SafeDirs(ff)) R("firefox", Path.Combine(p, "cache2"));
        return list;
    }

    private static IEnumerable<string> SafeDirs(string p) { try { return Directory.GetDirectories(p); } catch { return Array.Empty<string>(); } }

    public static void Scan(CleanCategory c, CancellationToken ct)
    {
        c.Files.Clear();
        if (c.IsRecycleBin)
        {
            var info = new SHQUERYRBINFO { cbSize = Marshal.SizeOf<SHQUERYRBINFO>() };
            c.RecycleBytes = SHQueryRecycleBin(null, ref info) == 0 ? info.i64Size : 0;
            return;
        }
        var cutoff = DateTime.Now.AddHours(-24);
        foreach (var root in c.Roots)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                if (File.Exists(root)) { Consider(c, new FileInfo(root), cutoff, root); continue; }
                if (!Directory.Exists(root)) continue;
                var di = new DirectoryInfo(root);
                IEnumerable<FileInfo> files = c.Key == "thumbs"
                    ? di.EnumerateFiles("*.db", Walk).Where(f => f.Name.StartsWith("thumbcache_", StringComparison.OrdinalIgnoreCase) || f.Name.StartsWith("iconcache_", StringComparison.OrdinalIgnoreCase))
                    : c.Key == "cbslogs" ? di.EnumerateFiles("*.log", Walk) : di.EnumerateFiles("*", Walk);
                foreach (var f in files) { ct.ThrowIfCancellationRequested(); Consider(c, f, cutoff, root); }
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException) { }
        }
    }

    private static void Consider(CleanCategory c, FileInfo f, DateTime cutoff, string root)
    {
        try
        {
            if ((f.Attributes & FileAttributes.ReparsePoint) != 0) return;
            if (c.Key is "usertemp" or "wintemp" && f.LastWriteTime > cutoff) return;
            if (c.Key == "cbslogs" && f.LastWriteTime > DateTime.Now.AddDays(-30)) return;
            c.Files.Add(new CleanFile(f.FullName, f.Length));
        }
        catch { }
    }

    public sealed record CleanResult(int Deleted, int Skipped, long FreedBytes);

    public static CleanResult Clean(IEnumerable<CleanCategory> cats, Action<string> log, Action<double> progress, CancellationToken ct)
    {
        var chosen = cats.ToList();
        int total = Math.Max(1, chosen.Sum(c => c.Files.Count + (c.IsRecycleBin ? 1 : 0)));
        int done = 0, deleted = 0, skipped = 0; long freed = 0;
        bool admin = SystemRepairService.IsElevated();
        foreach (var c in chosen)
        {
            ct.ThrowIfCancellationRequested();
            if (c.RequiresAdmin && !admin) { log($"Atlandı (yönetici yetkisi yok): {c.Title}"); skipped += c.Files.Count; done += c.Files.Count; continue; }
            if (c.IsRecycleBin)
            {
                int rc = SHEmptyRecycleBin(IntPtr.Zero, null, 1 | 2 | 4);
                log(rc == 0 ? $"Geri Dönüşüm Kutusu boşaltıldı ({Fmt.Bytes(c.RecycleBytes)})." : $"Geri Dönüşüm Kutusu boşaltılamadı (kod 0x{rc:X}).");
                if (rc == 0) freed += c.RecycleBytes;
                progress((double)++done / total); continue;
            }
            foreach (var f in c.Files)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    var attr = File.GetAttributes(f.Path);
                    bool underRoot = c.Roots.Any(r => f.Path.StartsWith(r, StringComparison.OrdinalIgnoreCase));
                    if ((attr & FileAttributes.ReparsePoint) != 0 || !underRoot) { skipped++; }
                    else { File.Delete(f.Path); deleted++; freed += f.Size; }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { skipped++; }
                if (++done % 50 == 0) progress((double)done / total);
            }
            log($"{c.Title}: tamamlandı.");
        }
        progress(1);
        return new CleanResult(deleted, skipped, freed);
    }
}
