using System.Text.Json;
using System.Text.RegularExpressions;
using EroDriverPro.Core;
using Microsoft.Win32;

namespace EroDriverPro.Services;

public sealed record OptProfile(string Key, string Name, string Description, string PlanGuid, bool? GameMode, string[] Documented);

/// <summary>
/// Güvenli optimizasyon profilleri. Yalnızca belgelenmiş iki ayar değişir: etkin güç planı (powercfg) ve Windows Oyun Modu (kullanıcı ayarı).
/// Değişiklikten önce özgün değerler kaydedilir ve "Varsayılanlara dön" ile geri yüklenir. Güvenlik özelliklerine dokunulmaz.
/// </summary>
public static class OptimizationService
{
    public const string Balanced = "381b4222-f694-41f0-9685-ff5bb260df2e";
    public const string HighPerf = "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c";
    public const string Saver = "a1841308-3541-4fab-bc81-f71556f20b4a";
    private static string BackupPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "EroDriverPro", "optimization-backup.json");
    private static string PowerCfg => Path.Combine(Environment.SystemDirectory, "powercfg.exe");

    public static readonly OptProfile[] Profiles =
    {
        new("normal", "Normal Kullanım", "Windows'un önerdiği dengeli düzen.", Balanced, null,
            new[] { "Güç planı: Dengeli", "Oyun Modu: değiştirilmez" }),
        new("gaming", "Oyun", "Oyun sırasında yüksek performans.", HighPerf, true,
            new[] { "Güç planı: Yüksek performans", "Oyun Modu: açık (Windows'un belgelenmiş kullanıcı ayarı)" }),
        new("performance", "Performans", "Güç tasarrufunu azaltır.", HighPerf, null,
            new[] { "Güç planı: Yüksek performans", "Oyun Modu: değiştirilmez" }),
        new("saving", "Güç Tasarrufu", "Pil ve enerji tüketimini azaltır.", Saver, false,
            new[] { "Güç planı: Güç tasarrufu", "Oyun Modu: kapalı" }),
    };

    private sealed record Saved(string? ActiveScheme, int? GameMode, DateTime Time);

    public static async Task<string?> ActiveSchemeAsync()
    {
        string? guid = null;
        await ProcessRunner.RunAsync(PowerCfg, new[] { "/getactivescheme" }, l => { var m = Regex.Match(l, @"[0-9a-fA-F]{8}-([0-9a-fA-F]{4}-){3}[0-9a-fA-F]{12}"); if (m.Success) guid ??= m.Value; }, CancellationToken.None);
        return guid;
    }

    private static int? ReadGameMode() => Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\GameBar")?.GetValue("AutoGameModeEnabled") as int?;

    public static bool HasSavedOriginal => File.Exists(BackupPath);

    private static async Task<string> EnsurePlanAsync(string guid, Action<string> log)
    {
        var list = new List<string>();
        await ProcessRunner.RunAsync(PowerCfg, new[] { "/list" }, list.Add, CancellationToken.None);
        if (list.Any(l => l.Contains(guid, StringComparison.OrdinalIgnoreCase))) return guid;
        if (guid != HighPerf) return guid;   // Dengeli ve Güç tasarrufu her sistemde bulunur
        string? created = null;
        await ProcessRunner.RunAsync(PowerCfg, new[] { "/duplicatescheme", HighPerf }, l => { var m = Regex.Match(l, @"[0-9a-fA-F]{8}-([0-9a-fA-F]{4}-){3}[0-9a-fA-F]{12}"); if (m.Success) created ??= m.Value; }, CancellationToken.None);
        log(created is null ? "Yüksek performans planı bu sistemde oluşturulamadı." : "Yüksek performans planı oluşturuldu.");
        return created ?? guid;
    }

    public static async Task ApplyAsync(OptProfile p, Action<string> log)
    {
        if (!HasSavedOriginal)
        {
            var saved = new Saved(await ActiveSchemeAsync(), ReadGameMode(), DateTime.Now);
            Directory.CreateDirectory(Path.GetDirectoryName(BackupPath)!);
            File.WriteAllText(BackupPath, JsonSerializer.Serialize(saved));
            log($"Özgün ayarlar kaydedildi (güç planı {saved.ActiveScheme}, Oyun Modu {saved.GameMode?.ToString() ?? "ayarlı değil"}).");
        }
        var plan = await EnsurePlanAsync(p.PlanGuid, log);
        int rc = await ProcessRunner.RunAsync(PowerCfg, new[] { "/setactive", plan }, log, CancellationToken.None);
        log(rc == 0 ? $"Güç planı etkinleştirildi: {plan}" : $"Güç planı değiştirilemedi (kod {rc}).");
        if (p.GameMode is bool gm)
        {
            using var k = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\GameBar", true);
            k.SetValue("AutoGameModeEnabled", gm ? 1 : 0, RegistryValueKind.DWord);
            log($"Oyun Modu {(gm ? "açıldı" : "kapatıldı")}.");
        }
    }

    public static async Task<bool> RestoreAsync(Action<string> log)
    {
        if (!HasSavedOriginal) { log("Kayıtlı özgün ayar yok; geri yüklenecek bir şey bulunamadı."); return false; }
        var s = JsonSerializer.Deserialize<Saved>(File.ReadAllText(BackupPath))!;
        if (!string.IsNullOrEmpty(s.ActiveScheme))
        {
            int rc = await ProcessRunner.RunAsync(PowerCfg, new[] { "/setactive", s.ActiveScheme }, log, CancellationToken.None);
            log(rc == 0 ? $"Güç planı geri yüklendi: {s.ActiveScheme}" : $"Güç planı geri yüklenemedi (kod {rc}).");
        }
        using (var k = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\GameBar", true))
        {
            if (s.GameMode is int g) k.SetValue("AutoGameModeEnabled", g, RegistryValueKind.DWord);
            else k.DeleteValue("AutoGameModeEnabled", false);
        }
        log("Oyun Modu özgün değerine döndürüldü.");
        File.Delete(BackupPath);
        return true;
    }
}
