using EroDriverPro.Core;

namespace EroDriverPro.Services;

public sealed record BackupOutcome(bool Success, bool Partial, string Message, BackupSummary? Summary);

/// <summary>Arayüzden ve zamanlanmış görevden (--backup-now) ortak kullanılan yedekleme akışı. Her sonuç geçmişe yazılır.</summary>
public static class BackupRunner
{
    public const string Area = "Yedekleme";

    public static async Task<BackupOutcome> RunAsync(BackupConfig cfg, Action<double> progress, Action<string> log, CancellationToken ct)
    {
        var rs = new ResticService();
        try
        {
            if (!ResticService.Available) return Fail("restic motoru bulunamadı: " + ResticService.ExePath);
            var pw = cfg.Password;
            if (string.IsNullOrEmpty(pw)) return Fail("Yedek parolası kayıtlı değil. DOSYA YEDEĞİ bölümünde parola belirleyin.");
            var folders = cfg.Folders.Where(f => !string.IsNullOrWhiteSpace(f)).ToList();
            var missing = folders.Where(f => !Directory.Exists(f) && !File.Exists(f)).ToList();
            foreach (var m in missing) log("Uyarı: klasör bulunamadı, atlanacak: " + m);
            folders = folders.Except(missing).ToList();
            if (folders.Count == 0) return Fail("Yedeklenecek mevcut klasör yok.");

            long need = DestinationCheck.EstimateBytes(folders, 15, out var complete);
            var chk = DestinationCheck.Check(cfg.Destination, need);
            log(chk.Message + (complete ? "" : " (boyut tahmini sınırlı sürede yapıldı)"));
            if (!chk.Ok) return Fail(chk.Message);

            Directory.CreateDirectory(cfg.Destination);
            if (!await rs.RepoExistsAsync(cfg.Destination, pw, ct))
            {
                log("Depo bulunamadı; yeni şifreli depo oluşturuluyor...");
                await rs.InitAsync(cfg.Destination, pw, log, ct);
            }
            var (rc, sum) = await rs.BackupAsync(cfg.Destination, pw, folders, progress, log, ct);
            if (rc == 0 || (rc == 3 && sum is not null))
            {
                var msg = sum is null ? "Yedek tamamlandı." : $"Anlık görüntü {sum.SnapshotId?[..Math.Min(8, sum.SnapshotId.Length)]}: {sum.FilesTotal:N0} dosya işlendi, {sum.FilesNew:N0} yeni, {Fmt.Bytes(sum.BytesAdded)} eklendi.";
                bool partial = rc == 3;
                if (partial) msg += " UYARI: bazı dosyalar okunamadı (kullanımda/izin yok).";
                OpHistory.Add(Area, "Dosya yedeği", partial ? "Kısmen başarılı" : "Başarılı", msg);
                return new BackupOutcome(true, partial, msg, sum);
            }
            return Fail($"restic çıkış kodu {rc}; yedek tamamlanamadı.");
        }
        catch (OperationCanceledException) { OpHistory.Add(Area, "Dosya yedeği", "İptal"); throw; }
        catch (Exception ex) { Log.Error("Yedekleme hatası", ex); return Fail(ex.Message); }

        BackupOutcome Fail(string m) { OpHistory.Add(Area, "Dosya yedeği", "Başarısız", m); return new BackupOutcome(false, false, m, null); }
    }
}
