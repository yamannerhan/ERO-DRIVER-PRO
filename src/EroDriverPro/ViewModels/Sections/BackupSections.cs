using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Management;
using System.Text.RegularExpressions;
using System.Windows;
using EroDriverPro.Core;
using EroDriverPro.Models;
using EroDriverPro.Services;

namespace EroDriverPro.ViewModels;

public sealed class BackupContext
{
    public static BackupContext Instance { get; } = new();
    public BackupConfig Config { get; set; } = BackupConfig.Load();
    public ResticService Restic { get; } = new();
    public void Save() => Config.Save();
    public bool TryGet(out string repo, out string pw, out string error)
    {
        repo = Config.Destination; pw = Config.Password ?? ""; error = "";
        if (!ResticService.Available) error = "restic motoru bulunamadı.";
        else if (string.IsNullOrWhiteSpace(repo)) error = "Yedek hedefi ayarlanmadı (DOSYA YEDEĞİ bölümü).";
        else if (string.IsNullOrEmpty(pw)) error = "Yedek parolası kayıtlı değil (DOSYA YEDEĞİ bölümü).";
        return error == "";
    }
    public static string SnapshotPathToWindows(string p)
    {
        var m = Regex.Match(p, "^/([A-Za-z])(/.*)?$");
        return m.Success ? $"{m.Groups[1].Value}:{(m.Groups[2].Success ? m.Groups[2].Value.Replace('/', '\\') : "\\")}" : p.Replace('/', '\\');
    }
}

public sealed record SnapshotRow([property: DisplayName("Kimlik")] string Id, [property: DisplayName("Tarih")] string Time,
    [property: DisplayName("Bilgisayar")] string Host, [property: DisplayName("Klasörler")] string Paths, [property: Browsable(false)] string FullId);
public sealed record FileRow([property: DisplayName("Ad")] string Name, [property: DisplayName("Tür")] string Type, [property: DisplayName("Boyut")] string Size,
    [property: DisplayName("Değiştirilme")] string Modified, [property: DisplayName("Yedekteki yol")] string Path, [property: Browsable(false)] bool IsDir);
public sealed record HitRow([property: DisplayName("Anlık görüntü")] string Snapshot, [property: DisplayName("Yol")] string Path, [property: DisplayName("Boyut")] string Size, [property: DisplayName("Değiştirilme")] string Modified);
public sealed record RestorePointRow([property: DisplayName("Sıra")] int No, [property: DisplayName("Tarih")] string Date, [property: DisplayName("Açıklama")] string Description, [property: DisplayName("Tür")] string Type);

// 1) YEDEKLEME MERKEZİ --------------------------------------------------------
public sealed class BackupDashboardSection : SectionViewModel
{
    private readonly BackupContext _c = BackupContext.Instance;
    public BackupDashboardSection() : base("YEDEKLEME MERKEZİ", "Son yedek, hedef, boyut, doğrulama ve başarısız yedek bildirimleri. Değerler gerçek yedek deposundan ve işlem geçmişinden okunur.")
    {
        Actions.Add(Act("YENİLE", RefreshAsync, true));
        Actions.Add(Act("YEDEKLEMEYİ ŞİMDİ BAŞLAT", BackupNowAsync));
    }
    public override Task OnShownAsync() => RefreshAsync();

    private async Task BackupNowAsync()
    {
        _c.Config = BackupConfig.Load();
        await RunBusy("Dosya yedeği alınıyor", async ct =>
        {
            var o = await BackupRunner.RunAsync(_c.Config, SetProgress, Append, ct);
            Message = o.Message; Append(o.Message);
            if (!o.Success) throw new InvalidOperationException(o.Message);
        });
        await RefreshAsync();
    }

    private async Task RefreshAsync()
    {
        _c.Config = BackupConfig.Load();
        var cfg = _c.Config;
        var hist = OpHistory.ReadAll(BackupRunner.Area);
        var last = hist.FirstOrDefault(h => h.Action == "Dosya yedeği" && h.Result is "Başarılı" or "Kısmen başarılı");
        var lastVerify = hist.FirstOrDefault(h => h.Action.StartsWith("Doğrulama"));
        var fails = hist.Where(h => h.Result == "Başarısız" && h.Time > DateTime.Now.AddDays(-7)).ToList();
        var items = new List<CheckItem>
        {
            new(last is null ? "Son başarılı yedek: henüz yok" : $"Son başarılı yedek: {last.Time:dd.MM.yyyy HH:mm} — {last.Result}", last is null ? ItemState.Warn : ItemState.Done),
            new($"Hedef: {(string.IsNullOrEmpty(cfg.Destination) ? "ayarlanmadı" : cfg.Destination)}", string.IsNullOrEmpty(cfg.Destination) ? ItemState.Warn : ItemState.Done),
            new(lastVerify is null ? "Doğrulama: henüz yapılmadı" : $"Doğrulama: {lastVerify.Time:dd.MM.yyyy HH:mm} — {lastVerify.Result}", lastVerify is null ? ItemState.Pending : lastVerify.Result == "Başarılı" ? ItemState.Done : ItemState.Warn),
            new(fails.Count == 0 ? "Başarısız yedek bildirimi: yok (son 7 gün)" : $"Başarısız yedek: {fails.Count} (son: {fails[0].Time:dd.MM HH:mm} — {fails[0].Detail})", fails.Count == 0 ? ItemState.Done : ItemState.Warn),
        };
        if (!string.IsNullOrEmpty(cfg.Destination))
        {
            var chk = DestinationCheck.Check(cfg.Destination, 0);
            items.Add(new CheckItem(chk.Message, chk.Ok ? ItemState.Done : ItemState.Warn));
        }
        items.Add(new CheckItem(await ScheduleSection.NextRunTextAsync(), ItemState.Pending));
        if (_c.TryGet(out var repo, out var pw, out _) && DestinationCheck.Check(repo, 0).Ok)
        {
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
                if (await _c.Restic.RepoExistsAsync(repo, pw, cts.Token))
                {
                    var st = await _c.Restic.StatsAsync(repo, pw, cts.Token);
                    var snaps = await _c.Restic.SnapshotsAsync(repo, pw, cts.Token);
                    items.Add(new CheckItem($"Depo: {snaps.Count} anlık görüntü, son sürümde {st.FileCount:N0} dosya ({Fmt.Bytes(st.RestoreBytes)}), depoda {Fmt.Bytes(st.RepoBytes)} yer kaplıyor", ItemState.Done));
                }
                else items.Add(new CheckItem("Depo henüz oluşturulmadı (ilk yedekte oluşturulur).", ItemState.Pending));
            }
            catch (Exception ex) { items.Add(new CheckItem("Depo bilgisi okunamadı: " + ex.Message, ItemState.Warn)); }
        }
        UI(() => { Status.Clear(); foreach (var i in items) Status.Add(i); });
        Message = "Durum güncellendi.";
    }
}

// 2) DOSYA YEDEĞİ --------------------------------------------------------------
public sealed class FileBackupSection : SectionViewModel
{
    private readonly BackupContext _c = BackupContext.Instance;
    private readonly InputItem _dest, _pw, _pw2, _extra, _keep;
    public FileBackupSection() : base("DOSYA YEDEĞİ", "restic ile şifreli, artımlı ve sürümlü yedek. UYARI: Parolayı kaybederseniz yedekleriniz KURTARILAMAZ; parolayı güvenli bir yerde saklayın.")
    {
        var cfg = _c.Config;
        _dest = new InputItem("Yedek hedefi (klasör / USB / ağ yolu)", cfg.Destination, false, "Örn. E:\\Yedek veya \\\\sunucu\\paylasim\\yedek");
        _pw = new InputItem("Yedek parolası", "", true, cfg.PasswordProtected is null ? "İlk kullanımda belirleyin" : "Kayıtlı (DPAPI ile korunuyor). Değiştirmek için yeni parola yazın.");
        _pw2 = new InputItem("Parolayı tekrarla", "", true);
        _extra = new InputItem("Ek klasörler (; ile ayırın)", string.Join(";", cfg.Folders.Where(f => !Known().Any(k => string.Equals(k.Path, f, StringComparison.OrdinalIgnoreCase)))));
        _keep = new InputItem("Saklanacak son sürüm sayısı", "", false, "Eski sürümleri temizlemek için gerekli (boşsa hiçbir sürüm silinmez)");
        foreach (var i in new[] { _dest, _pw, _pw2, _extra, _keep }) Inputs.Add(i);
        ChoicesTitle = "Yedeklenecek klasörler";
        foreach (var (name, path) in Known())
            Choices.Add(new ChoiceItem($"{name}  ({path})", "", cfg.Folders.Any(f => string.Equals(f, path, StringComparison.OrdinalIgnoreCase)) || (cfg.Folders.Count == 0 && name is "Belgeler" or "Masaüstü"), path));
        Actions.Add(Act("AYARLARI KAYDET", () => { SaveSettings(); return Task.CompletedTask; }));
        Actions.Add(Act("YEDEKLEMEYİ BAŞLAT", BackupAsync, true));
        Actions.Add(Act("ANLIK GÖRÜNTÜLERİ LİSTELE", SnapshotsAsync));
        Actions.Add(Act("DEPOYU DOĞRULA", VerifyAsync));
        Actions.Add(Act("ÖRNEK GERİ YÜKLEME TESTİ", SampleRestoreAsync));
        Actions.Add(Act("ESKİ SÜRÜMLERİ TEMİZLE", ForgetAsync));
    }

    private static List<(string Name, string Path)> Known() => new()
    {
        ("Masaüstü", Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)), ("Belgeler", Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)),
        ("Resimler", Environment.GetFolderPath(Environment.SpecialFolder.MyPictures)), ("Videolar", Environment.GetFolderPath(Environment.SpecialFolder.MyVideos)),
        ("Müzik", Environment.GetFolderPath(Environment.SpecialFolder.MyMusic))
    };

    private bool SaveSettings()
    {
        var folders = Choices.Where(c => c.IsChecked).Select(c => (string)c.Tag!).ToList();
        folders.AddRange(_extra.Text.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        if (string.IsNullOrWhiteSpace(_dest.Text)) { Message = "Yedek hedefi boş olamaz."; return false; }
        if (folders.Count == 0) { Message = "En az bir klasör seçin."; return false; }
        var cfg = _c.Config;
        if (!string.IsNullOrEmpty(_pw.Text))
        {
            if (_pw.Text != _pw2.Text) { Message = "Parolalar eşleşmiyor."; return false; }
            if (_pw.Text.Length < 8) { Message = "Parola en az 8 karakter olmalı."; return false; }
            bool first = cfg.PasswordProtected is null;
            cfg.SetPassword(_pw.Text);
            if (first) Info("Parola kaydedildi.\n\nÖNEMLİ: Bu parolayı kaybederseniz yedekleriniz KURTARILAMAZ. Parolayı güvenli bir yere yazın.", "Parola uyarısı");
        }
        else if (cfg.PasswordProtected is null) { Message = "Önce bir yedek parolası belirleyin."; return false; }
        cfg.Destination = _dest.Text.Trim(); cfg.Folders = folders;
        _c.Save();
        Message = "Ayarlar kaydedildi."; Append(Message);
        return true;
    }

    private async Task BackupAsync()
    {
        if (!SaveSettings()) return;
        await RunBusy("Dosya yedeği alınıyor", async ct =>
        {
            var o = await BackupRunner.RunAsync(_c.Config, SetProgress, Append, ct);
            Message = o.Message; Append(o.Message);
            if (!o.Success) throw new InvalidOperationException(o.Message);
        });
    }

    private async Task SnapshotsAsync()
    {
        if (!_c.TryGet(out var repo, out var pw, out var err)) { Message = err; return; }
        await RunBusy("Anlık görüntüler okunuyor", async ct =>
        {
            var s = await _c.Restic.SnapshotsAsync(repo, pw, ct);
            Rows = s.Select(x => new SnapshotRow(x.ShortId, x.Time.ToString("dd.MM.yyyy HH:mm"), x.Host, x.Paths, x.Id)).ToList();
            Message = $"{s.Count} anlık görüntü (sürüm) bulundu.";
        });
    }

    private async Task VerifyAsync()
    {
        if (!_c.TryGet(out var repo, out var pw, out var err)) { Message = err; return; }
        await RunBusy("Depo bütünlüğü doğrulanıyor", async ct =>
        {
            int rc = await _c.Restic.CheckAsync(repo, pw, true, Append, ct);
            Message = rc == 0 ? "Doğrulama başarılı: depo yapısı sağlam ve veri alt kümesi okunabildi." : $"Doğrulama BAŞARISIZ (restic kodu {rc}). Günlüğü inceleyin.";
            OpHistory.Add(BackupRunner.Area, "Doğrulama (restic check)", rc == 0 ? "Başarılı" : "Başarısız", Message);
            if (rc != 0) throw new InvalidOperationException(Message);
        });
    }

    private async Task SampleRestoreAsync()
    {
        if (!_c.TryGet(out var repo, out var pw, out var err)) { Message = err; return; }
        await RunBusy("Örnek geri yükleme testi", async ct =>
        {
            var entries = await _c.Restic.LsAsync(repo, pw, "latest", null, true, 20000, ct);
            var pick = entries.FirstOrDefault(e => e.Type == "file" && e.Size is > 0 and < 5 << 20);
            if (pick is null) throw new InvalidOperationException("Test için uygun küçük bir dosya bulunamadı.");
            var tmp = Path.Combine(Path.GetTempPath(), "ero-restore-test-" + Guid.NewGuid().ToString("N"));
            try
            {
                int rc = await _c.Restic.RestoreAsync(repo, pw, "latest", tmp, pick.Path, "always", _ => { }, Append, ct);
                var staged = Path.Combine(tmp, pick.Path.TrimStart('/').Replace('/', '\\'));
                if (rc != 0 || !File.Exists(staged)) throw new InvalidOperationException("Örnek dosya geri yüklenemedi.");
                var orig = BackupContext.SnapshotPathToWindows(pick.Path);
                bool sameSize = new FileInfo(staged).Length == pick.Size;
                string cmp = File.Exists(orig) ? (RegistryBackupService.Sha(staged) == RegistryBackupService.Sha(orig) ? "özgün dosyayla BİREBİR aynı" : "özgün dosya sonradan değişmiş") : "özgün dosya artık yok";
                Message = $"Test başarılı: {Path.GetFileName(orig)} geri yüklendi (boyut {(sameSize ? "doğru" : "FARKLI")}, {cmp}).";
                Append(Message);
                OpHistory.Add(BackupRunner.Area, "Doğrulama (örnek geri yükleme)", sameSize ? "Başarılı" : "Başarısız", Message);
            }
            finally { try { Directory.Delete(tmp, true); } catch { } }
        });
    }

    private async Task ForgetAsync()
    {
        if (!_c.TryGet(out var repo, out var pw, out var err)) { Message = err; return; }
        if (!int.TryParse(_keep.Text.Trim(), out var keep) || keep < 1) { Message = "Silme yapılmadı: 'Saklanacak son sürüm sayısı' alanına 1 veya daha büyük bir sayı yazın."; return; }
        if (!Confirm($"Son {keep} anlık görüntü dışındaki TÜM eski sürümler kalıcı olarak silinecek ve depo budanacak.\nBu işlem geri alınamaz. Devam edilsin mi?", "Eski sürümleri sil")) return;
        await RunBusy("Eski sürümler temizleniyor", async ct =>
        {
            int rc = await _c.Restic.ForgetAsync(repo, pw, keep, Append, ct);
            Message = rc == 0 ? $"Eski sürümler temizlendi; son {keep} sürüm korundu." : $"Temizlik başarısız (kod {rc}).";
            if (rc != 0) throw new InvalidOperationException(Message);
        }, BackupRunner.Area);
    }
}

// 3) SÜRÜCÜ YEDEĞİ -------------------------------------------------------------
public sealed class DriverBackupSection : SectionViewModel
{
    private readonly InputItem _dir;
    public DriverBackupSection() : base("SÜRÜCÜ YEDEĞİ", "Üçüncü taraf sürücüleri pnputil/DISM ile dışa aktarır; geri yükleme uyumsuz sürücüyü zorla kurmaz (/force kullanılmaz).")
    {
        _dir = new InputItem("Yedek klasörü", Path.Combine(DriverBackupService.DefaultDir, DateTime.Now.ToString("yyyyMMdd-HHmm")));
        Inputs.Add(_dir);
        ChoicesTitle = "Üçüncü taraf sürücüler";
        Actions.Add(Act("SÜRÜCÜLERİ LİSTELE", ListAsync, true));
        Actions.Add(Act("SEÇİLENLERİ DIŞA AKTAR", ExportSelectedAsync));
        Actions.Add(Act("TÜMÜNÜ DIŞA AKTAR (DISM)", ExportAllAsync));
        Actions.Add(Act("YEDEĞİ DOĞRULA", VerifyAsync));
        Actions.Add(Act("YEDEKTEN GERİ YÜKLE", RestoreAsync));
    }
    public override Task OnShownAsync() => Choices.Count == 0 ? ListAsync() : Task.CompletedTask;

    private async Task ListAsync()
    {
        await RunBusy("Sürücüler listeleniyor", async ct =>
        {
            var list = await Task.Run(DriverBackupService.ListThirdParty, ct);
            UI(() => { Choices.Clear(); foreach (var d in list) Choices.Add(new ChoiceItem($"{d.DeviceName} — {d.Provider} {d.Version} ({d.InfName})", "Donanım kimliği: " + d.HardwareId, false, d)); });
            Message = $"{list.Count} üçüncü taraf sürücü bulundu. Dışa aktarmak istediklerinizi işaretleyin.";
        });
    }
    private async Task ExportSelectedAsync()
    {
        var sel = Choices.Where(c => c.IsChecked).Select(c => (Oem3rdPartyDriver)c.Tag!).GroupBy(d => d.InfName).Select(g => g.First()).ToList();
        if (sel.Count == 0) { Message = "Önce sürücü işaretleyin."; return; }
        await RunBusy("Sürücüler dışa aktarılıyor", async ct =>
        {
            int ok = 0, i = 0;
            foreach (var d in sel)
            {
                ct.ThrowIfCancellationRequested();
                var sub = Path.Combine(_dir.Text, $"{new string((d.Provider + "_" + d.InfName).Select(c => char.IsLetterOrDigit(c) || c == '.' ? c : '_').ToArray())}");
                int rc = await DriverBackupService.ExportInfAsync(d.InfName, sub, Append, ct);
                if (rc == 0) ok++; else Append($"Dışa aktarılamadı: {d.InfName} (kod {rc}; yönetici yetkisi gerekebilir)");
                SetProgress((double)++i / sel.Count);
            }
            var v = DriverBackupService.Verify(_dir.Text);
            Message = $"{ok}/{sel.Count} sürücü dışa aktarıldı. Doğrulama: {v.Infs} INF, {v.Problems} sorun.";
            Append(Message);
            if (ok != sel.Count) throw new InvalidOperationException(Message);
        }, "Sürücü Yedeği");
    }
    private async Task ExportAllAsync()
    {
        if (!SystemRepairService.IsElevated()) { Message = "DISM sürücü dışa aktarma yönetici yetkisi gerektirir."; return; }
        await RunBusy("DISM ile tüm sürücüler dışa aktarılıyor", async ct =>
        {
            int rc = await DriverBackupService.ExportAllAsync(_dir.Text, Append, ct);
            var v = DriverBackupService.Verify(_dir.Text);
            Message = rc == 0 ? $"Tüm üçüncü taraf sürücüler dışa aktarıldı. Doğrulama: {v.Infs} INF, {v.Problems} sorun." : $"DISM hata koduyla bitti: {rc}";
            if (rc != 0) throw new InvalidOperationException(Message);
        }, "Sürücü Yedeği");
    }
    private Task VerifyAsync()
    {
        var v = DriverBackupService.Verify(_dir.Text);
        foreach (var n in v.Notes) Append(n);
        Message = v.Infs == 0 ? "Klasörde INF bulunamadı." : $"Doğrulama: {v.Infs} sürücü paketi, {v.Problems} sorun.";
        OpHistory.Add("Sürücü Yedeği", "Doğrulama", v.Problems == 0 && v.Infs > 0 ? "Başarılı" : "Başarısız", Message);
        return Task.CompletedTask;
    }
    private async Task RestoreAsync()
    {
        if (!SystemRepairService.IsElevated()) { Message = "Sürücü geri yükleme yönetici yetkisi gerektirir."; return; }
        var v = DriverBackupService.Verify(_dir.Text);
        if (v.Infs == 0) { Message = "Klasörde sürücü paketi yok."; return; }
        if (!Confirm($"{v.Infs} sürücü paketi Windows'un sürücü deposuna eklenecek ve uyumlu aygıtlara kurulacak.\n\n• Uyumsuz sürücü zorla kurulmaz.\n• Aygıtta daha yeni/uygun bir sürücü varsa Windows onu korur.\n\nDevam edilsin mi?", "Sürücüleri geri yükle")) return;
        await RunBusy("Sürücüler geri yükleniyor", async ct =>
        {
            int rc = await DriverBackupService.RestoreAsync(_dir.Text, Append, ct);
            Message = rc == 0 || rc == 3010 ? "Geri yükleme tamamlandı" + (rc == 3010 ? " (yeniden başlatma gerekiyor)." : ".") : $"pnputil çıkış kodu {rc}. Günlüğü inceleyin.";
            if (rc != 0 && rc != 3010) throw new InvalidOperationException(Message);
        }, "Sürücü Yedeği");
    }
}

// 4) KAYIT DEFTERİ YEDEĞİ -------------------------------------------------------
public sealed class RegistryBackupSection : SectionViewModel
{
    private readonly InputItem _custom, _dir;
    public RegistryBackupSection() : base("KAYIT DEFTERİ YEDEĞİ", "Yalnızca seçili dallar reg.exe ile dışa aktarılır; tüm kayıt defteri körlemesine aktarılmaz. Her dosya doğrulanır ve özgün yol, tarih, Windows sürümü kaydedilir.")
    {
        _dir = new InputItem("Yedek klasörü", RegistryBackupService.DefaultDir);
        _custom = new InputItem("Özel dal", "", false, "Örn. HKCU\\Software\\UygulamaAdi veya HKLM\\SOFTWARE\\Firma\\Urun");
        Inputs.Add(_dir); Inputs.Add(_custom);
        ChoicesTitle = "Hazır dallar";
        foreach (var (t, k) in new[] { ("Ortam değişkenleri (kullanıcı)", @"HKEY_CURRENT_USER\Environment"), ("Masaüstü ayarları", @"HKEY_CURRENT_USER\Control Panel\Desktop"),
            ("Başlangıç (Run) girdileri", @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Run"), ("Gezgin ayarları", @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer") })
            Choices.Add(new ChoiceItem($"{t}  [{k}]", "", false, k));
        Actions.Add(Act("SEÇİLİLERİ DIŞA AKTAR", ExportAsync, true));
        Actions.Add(Act("YEDEKLERİ LİSTELE / DOĞRULA", ListAsync));
        Actions.Add(Act("SEÇİLİ YEDEĞİ GERİ YÜKLE", RestoreAsync));
    }
    public override Task OnShownAsync() => ListAsync();

    private Task ListAsync()
    {
        var rows = RegistryBackupService.List(_dir.Text);
        Rows = rows; Message = $"{rows.Count} kayıt defteri yedeği.";
        return Task.CompletedTask;
    }

    private async Task ExportAsync()
    {
        var keys = Choices.Where(c => c.IsChecked).Select(c => (string)c.Tag!).ToList();
        if (!string.IsNullOrWhiteSpace(_custom.Text)) keys.Add(_custom.Text);
        if (keys.Count == 0) { Message = "Dışa aktarılacak dal seçin."; return; }
        var checkedKeys = new List<string>();
        foreach (var k in keys)
        {
            var v = RegistryBackupService.Validate(k);
            if (!v.Ok) { Message = $"{k}: {v.Message}"; return; }
            if (v.Wide && !Confirm($"\"{v.Key}\" çok geniş bir daldır; dışa aktarma uzun sürebilir ve büyük bir dosya oluşturabilir. Devam edilsin mi?")) return;
            checkedKeys.Add(v.Key);
        }
        await RunBusy("Kayıt defteri dalları dışa aktarılıyor", async ct =>
        {
            int i = 0;
            foreach (var k in checkedKeys)
            {
                var meta = await RegistryBackupService.ExportAsync(k, _dir.Text, Append, ct);
                Append($"Dışa aktarıldı ve doğrulandı: {k} ({Fmt.Bytes(meta.SizeBytes)})");
                SetProgress((double)++i / checkedKeys.Count);
            }
            Message = $"{checkedKeys.Count} dal dışa aktarıldı ve doğrulandı.";
            await ListAsync();
        }, "Kayıt Defteri Yedeği");
    }

    private async Task RestoreAsync()
    {
        if (SelectedRow is not RegBackupRow row) { Message = "Tablodan bir yedek seçin."; return; }
        var (ok, why) = RegistryBackupService.ValidateFile(row.Meta.File);
        if (!ok || RegistryBackupService.Sha(row.Meta.File) != row.Meta.Sha256) { Message = "Yedek dosyası doğrulanamadı (bozuk veya değiştirilmiş); geri yükleme yapılmadı. " + why; return; }
        var warn = new List<string>();
        if (row.Meta.Architecture != (Environment.Is64BitOperatingSystem ? "x64" : "x86")) warn.Add("Mimari farklı: yedek " + row.Meta.Architecture + ".");
        if (row.Meta.Key.StartsWith("HKEY_LOCAL_MACHINE", StringComparison.OrdinalIgnoreCase) && !SystemRepairService.IsElevated()) { Message = "HKLM dalını geri yüklemek yönetici yetkisi gerektirir."; return; }
        if (row.Meta.MachineName != Environment.MachineName) warn.Add($"Yedek başka bir bilgisayardan ({row.Meta.MachineName}).");
        if (!Confirm($"\"{row.Meta.Key}\" dalı geri yüklenecek ve mevcut değerlerin üzerine yazılacaktır.\n\nYedek tarihi: {row.Date}\nYedekteki Windows: {row.Meta.WindowsVersion}\n{string.Join("\n", warn)}\n\nÖnce bir sistem geri yükleme noktası oluşturulmaya çalışılacak. Devam edilsin mi?", "Kayıt defteri geri yükleme")) return;
        await RunBusy("Kayıt defteri geri yükleniyor", async ct =>
        {
            if (SystemRepairService.IsElevated())
            {
                var (rpOk, rpMsg) = await Task.Run(() => MaintenanceService.CreateRestorePoint("ERO DRIVER PRO kayıt defteri geri yükleme öncesi"), ct);
                Append(rpMsg);
                if (!rpOk && !Confirm("Geri yükleme noktası oluşturulamadı. Yine de devam edilsin mi?")) throw new OperationCanceledException();
            }
            int rc = await RegistryBackupService.ImportAsync(row.Meta.File, Append, ct);
            if (rc != 0) throw new InvalidOperationException($"reg import başarısız (kod {rc}).");
            Message = $"Geri yüklendi: {row.Meta.Key}";
        }, "Kayıt Defteri Yedeği");
    }
}

// 5) SİSTEM GERİ YÜKLEME ---------------------------------------------------------
public sealed class SystemRestoreSection : SectionViewModel
{
    public SystemRestoreSection() : base("SİSTEM GERİ YÜKLEME", "Geri yükleme noktası, sistem dosyaları ve ayarlar içindir; tam bir sistem görüntüsü (imajı) DEĞİLDİR. Kişisel dosyalarınızı korumaz.")
    {
        Actions.Add(Act("NOKTALARI LİSTELE", ListAsync, true));
        Actions.Add(Act("GERİ YÜKLEME NOKTASI OLUŞTUR", CreateAsync));
        Actions.Add(Act("WINDOWS GERİ YÜKLEME ARACINI AÇ", () => { OpenTool(); return Task.CompletedTask; }));
        Status.Add(new CheckItem("Gerçek geri yükleme için Windows'un kendi arayüzü açılır; bu uygulama sistemi kendisi geri yüklemez.", ItemState.Pending));
        Status.Add(new CheckItem("Sistem Koruması kapalıysa veya son 24 saatte nokta oluşturulduysa Windows yeni nokta oluşturmayı reddedebilir.", ItemState.Pending));
    }
    public override Task OnShownAsync() => ListAsync();

    private async Task ListAsync()
    {
        await RunBusy("Geri yükleme noktaları okunuyor", async ct =>
        {
            var rows = await Task.Run(() =>
            {
                var l = new List<RestorePointRow>();
                try
                {
                    using var s = new ManagementObjectSearcher(@"root\default", "SELECT * FROM SystemRestore");
                    foreach (ManagementBaseObject o in s.Get())
                    {
                        DateTime dt = DateTime.MinValue;
                        try { dt = ManagementDateTimeConverter.ToDateTime(o["CreationTime"]?.ToString()); } catch { }
                        int type = Convert.ToInt32(o["RestorePointType"] ?? 0);
                        l.Add(new RestorePointRow(Convert.ToInt32(o["SequenceNumber"] ?? 0), dt.ToString("dd.MM.yyyy HH:mm"), o["Description"]?.ToString() ?? "", type == 12 ? "Ayar değişikliği" : type == 0 ? "Uygulama kurulumu" : "Diğer"));
                    }
                }
                catch (Exception ex) { Append("Okunamadı: " + ex.Message + " (yönetici yetkisi veya Sistem Koruması gerekebilir)"); }
                return l.OrderByDescending(r => r.No).ToList();
            }, ct);
            Rows = rows;
            bool policyOff = false;
            try { using var k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Policies\Microsoft\Windows NT\SystemRestore"); policyOff = k?.GetValue("DisableSR") is 1; } catch { }
            Message = $"{rows.Count} geri yükleme noktası bulundu." + (policyOff ? " Sistem Koruması bir ilke ile KAPATILMIŞ." : "");
        });
    }
    private async Task CreateAsync()
    {
        if (!SystemRepairService.IsElevated()) { Message = "Geri yükleme noktası oluşturmak yönetici yetkisi gerektirir."; return; }
        if (!Confirm("Bir geri yükleme noktası oluşturulsun mu?")) return;
        await RunBusy("Geri yükleme noktası oluşturuluyor", async ct =>
        {
            var (ok, msg) = await Task.Run(() => MaintenanceService.CreateRestorePoint("ERO DRIVER PRO " + DateTime.Now.ToString("dd.MM.yyyy HH:mm")), ct);
            Message = msg; Append(msg); if (!ok) throw new InvalidOperationException(msg);
        }, "Geri Yükleme (sistem)");
        await ListAsync();
    }
    private void OpenTool() { try { Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "rstrui.exe")) { UseShellExecute = true }); } catch (Exception ex) { Message = "Açılamadı: " + ex.Message; } }
}

// 6) ZAMANLANMIŞ YEDEKLER --------------------------------------------------------
public sealed class ScheduleSection : SectionViewModel
{
    private const string TaskName = "ERO DRIVER PRO Yedek";
    private readonly BackupContext _c = BackupContext.Instance;
    private readonly InputItem _time, _freq;
    public ScheduleSection() : base("ZAMANLANMIŞ YEDEKLER", "Windows Görev Zamanlayıcı ile otomatik yedek. Görev yalnızca bu kullanıcı oturum açıkken çalışır; sonuç YEDEK GEÇMİŞİ'ne yazılır.")
    {
        _time = new InputItem("Saat (SS:dd)", _c.Config.ScheduleTime);
        _freq = new InputItem("Sıklık (GÜNLÜK veya HAFTALIK)", _c.Config.ScheduleFrequency);
        Inputs.Add(_time); Inputs.Add(_freq);
        Actions.Add(Act("ZAMANLA", CreateAsync, true));
        Actions.Add(Act("ZAMANLAMAYI KALDIR", DeleteAsync));
        Actions.Add(Act("DURUMU GÖSTER", StatusAsync));
    }
    public override Task OnShownAsync() => StatusAsync();

    public static async Task<string> NextRunTextAsync()
    {
        string? text = null;
        try
        {
            await ProcessRunner.RunAsync(Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"),
                new[] { "-NoProfile", "-Command", $"try {{ (Get-ScheduledTaskInfo -TaskName '{TaskName}' -ErrorAction Stop).NextRunTime.ToString('dd.MM.yyyy HH:mm') }} catch {{ 'YOK' }}" },
                l => text ??= l.Trim(), CancellationToken.None, null, System.Text.Encoding.UTF8);
        }
        catch { }
        return text is null or "YOK" or "" ? "Sonraki zamanlanmış yedek: zamanlama yok" : "Sonraki zamanlanmış yedek: " + text;
    }

    private async Task StatusAsync() { Message = await NextRunTextAsync(); Append(Message); }

    private async Task CreateAsync()
    {
        if (!TimeSpan.TryParseExact(_time.Text.Trim(), "hh\\:mm", null, out _)) { Message = "Saat biçimi SS:dd olmalı (örn. 21:00)."; return; }
        var freq = _freq.Text.Trim().ToUpperInvariant();
        if (freq is not ("GÜNLÜK" or "HAFTALIK")) { Message = "Sıklık GÜNLÜK veya HAFTALIK olmalı."; return; }
        if (!_c.TryGet(out _, out _, out var err)) { Message = "Önce DOSYA YEDEĞİ ayarlarını kaydedin: " + err; return; }
        var exe = Environment.ProcessPath!;
        var args = new List<string> { "/Create", "/TN", TaskName, "/TR", $"\"{exe}\" --backup-now", "/SC", freq == "GÜNLÜK" ? "DAILY" : "WEEKLY", "/ST", _time.Text.Trim(), "/F" };
        if (freq == "HAFTALIK") { args.Add("/D"); args.Add("MON"); }
        await RunBusy("Zamanlama oluşturuluyor", async ct =>
        {
            int rc = await ProcessRunner.RunAsync(Path.Combine(Environment.SystemDirectory, "schtasks.exe"), args, Append, ct);
            if (rc != 0) throw new InvalidOperationException($"schtasks kodu {rc}.");
            _c.Config.ScheduleEnabled = true; _c.Config.ScheduleTime = _time.Text.Trim(); _c.Config.ScheduleFrequency = freq; _c.Save();
            Message = $"Zamanlandı: {freq}, {_time.Text.Trim()}" + (freq == "HAFTALIK" ? " (Pazartesi)" : "") + ". " + await NextRunTextAsync();
        }, "Zamanlanmış Yedek");
    }

    private async Task DeleteAsync()
    {
        if (!Confirm("Zamanlanmış yedek görevi kaldırılsın mı? (Mevcut yedekler silinmez.)")) return;
        await RunBusy("Zamanlama kaldırılıyor", async ct =>
        {
            int rc = await ProcessRunner.RunAsync(Path.Combine(Environment.SystemDirectory, "schtasks.exe"), new[] { "/Delete", "/TN", TaskName, "/F" }, Append, ct);
            _c.Config.ScheduleEnabled = false; _c.Save();
            Message = rc == 0 ? "Zamanlama kaldırıldı." : "Kaldırılacak zamanlama bulunamadı.";
        }, "Zamanlanmış Yedek");
    }
}

// 7) GERİ YÜKLEME MERKEZİ ---------------------------------------------------------
public sealed class RestoreCenterSection : SectionViewModel
{
    private readonly BackupContext _c = BackupContext.Instance;
    private readonly InputItem _search, _target;
    private readonly ChoiceItem _original, _overwrite;
    private string _snap = "latest", _dir = "";
    public RestoreCenterSection() : base("GERİ YÜKLEME MERKEZİ", "Anlık görüntüleri gezin, dosya arayın, önizleyin, mevcut sürümle karşılaştırın ve geri yükleyin. Var olan dosyaların üzerine sessizce yazılmaz.")
    {
        _search = new InputItem("Dosya ara (örn. *.docx)", "");
        _target = new InputItem("Geri yükleme hedefi (boşsa yeni klasör)", "", false, "Boş bırakırsanız Belgeler\\ERO-Geri-Yukleme-<tarih> klasörüne yüklenir.");
        Inputs.Add(_search); Inputs.Add(_target);
        ChoicesTitle = "Geri yükleme seçenekleri";
        _original = new ChoiceItem("Özgün konuma geri yükle", "Dosya, yedeklendiği yere kopyalanır; var olan dosyalar varsayılan olarak ATLANIR.");
        _overwrite = new ChoiceItem("Çakışmada mevcut dosyanın üzerine yaz (özgün konumda)", "Mevcut dosya önce '.ero-geri-yukleme-oncesi' adıyla yedeklenir.");
        Choices.Add(_original); Choices.Add(_overwrite);
        Actions.Add(Act("ANLIK GÖRÜNTÜLER", SnapshotsAsync, true));
        Actions.Add(Act("DOSYALARI GÖSTER / KLASÖRE GİR", BrowseAsync));
        Actions.Add(Act("ÜST KLASÖR", UpAsync));
        Actions.Add(Act("ARA", SearchAsync));
        Actions.Add(Act("ÖNİZLE", PreviewAsync));
        Actions.Add(Act("KARŞILAŞTIR (GÜNCEL ↔ YEDEK)", CompareAsync));
        Actions.Add(Act("SEÇİLİYİ GERİ YÜKLE", RestoreAsync));
        Actions.Add(Act("BÜTÜNLÜĞÜ DOĞRULA", VerifyAsync));
    }
    public override Task OnShownAsync() => Rows is null ? SnapshotsAsync() : Task.CompletedTask;

    private bool Ready(out string repo, out string pw) { var ok = _c.TryGet(out repo, out pw, out var err); if (!ok) Message = err; return ok; }
    private static string Sz(long b) => b <= 0 ? "" : Fmt.Bytes(b);

    private async Task SnapshotsAsync()
    {
        if (!Ready(out var repo, out var pw)) return;
        await RunBusy("Anlık görüntüler okunuyor", async ct =>
        {
            var s = await _c.Restic.SnapshotsAsync(repo, pw, ct);
            Rows = s.Select(x => new SnapshotRow(x.ShortId, x.Time.ToString("dd.MM.yyyy HH:mm"), x.Host, x.Paths, x.Id)).ToList();
            _snap = "latest"; _dir = "";
            Message = $"{s.Count} anlık görüntü. Birini seçip DOSYALARI GÖSTER'e basın.";
        });
    }

    private async Task ShowFiles(string snapshot, string dir)
    {
        if (!Ready(out var repo, out var pw)) return;
        await RunBusy("Dosyalar okunuyor", async ct =>
        {
            var l = await _c.Restic.LsAsync(repo, pw, snapshot, string.IsNullOrEmpty(dir) ? null : dir, false, 5000, ct);
            _snap = snapshot; _dir = dir;
            Rows = l.Where(e => e.Path != dir).Select(e => new FileRow(e.Name, e.Type == "dir" ? "Klasör" : "Dosya", Sz(e.Size), e.Mtime.Length >= 10 ? e.Mtime[..10] : e.Mtime, e.Path, e.Type == "dir")).ToList();
            Message = $"Anlık görüntü {snapshot[..Math.Min(8, snapshot.Length)]}  —  {(string.IsNullOrEmpty(dir) ? "/" : dir)}  ({l.Count} öğe)";
        });
    }

    private async Task BrowseAsync()
    {
        switch (SelectedRow)
        {
            case SnapshotRow s: await ShowFiles(s.FullId, ""); break;
            case FileRow f when f.IsDir: await ShowFiles(_snap, f.Path); break;
            case null: await ShowFiles(_snap, _dir); break;
            default: Message = "Klasör veya anlık görüntü seçin."; break;
        }
    }

    private async Task UpAsync()
    {
        if (string.IsNullOrEmpty(_dir)) { Message = "Zaten en üst seviyedesiniz."; return; }
        var i = _dir.TrimEnd('/').LastIndexOf('/');
        await ShowFiles(_snap, i <= 0 ? "" : _dir[..i]);
    }

    private async Task SearchAsync()
    {
        if (!Ready(out var repo, out var pw)) return;
        if (string.IsNullOrWhiteSpace(_search.Text)) { Message = "Aranacak ifadeyi yazın."; return; }
        await RunBusy("Yedeklerde aranıyor", async ct =>
        {
            var hits = await _c.Restic.FindAsync(repo, pw, _search.Text.Trim(), ct);
            Rows = hits.Take(3000).Select(h => new HitRow(h.Snapshot, h.Path, Sz(h.Size), h.Mtime.Length >= 10 ? h.Mtime[..10] : h.Mtime)).ToList();
            Message = $"{hits.Count} eşleşme bulundu.";
        });
    }

    private (string Snap, string Path)? Selected()
    {
        return SelectedRow switch
        {
            FileRow f => (_snap, f.Path),
            HitRow h => (h.Snapshot, h.Path),
            SnapshotRow s => (s.FullId, ""),
            _ => null
        };
    }

    private async Task<string?> RestoreToStaging(string snap, string path, CancellationToken ct)
    {
        Ready(out var repo, out var pw);
        var tmp = Path.Combine(Path.GetTempPath(), "ero-restore-" + Guid.NewGuid().ToString("N"));
        int rc = await _c.Restic.RestoreAsync(repo, pw, snap, tmp, path, "always", SetProgress, Append, ct);
        return rc == 0 ? tmp : null;
    }

    private static string StagedPath(string tmp, string snapPath) => Path.Combine(tmp, snapPath.TrimStart('/').Replace('/', '\\'));

    private async Task PreviewAsync()
    {
        if (Selected() is not { } sel || sel.Path == "") { Message = "Önizlenecek dosyayı seçin."; return; }
        await RunBusy("Önizleme hazırlanıyor", async ct =>
        {
            var tmp = await RestoreToStaging(sel.Snap, sel.Path, ct) ?? throw new InvalidOperationException("Dosya geri yüklenemedi.");
            try
            {
                var f = StagedPath(tmp, sel.Path);
                if (!File.Exists(f)) throw new InvalidOperationException("Önizlenecek bir dosya değil.");
                var bytes = new byte[Math.Min(4000, new FileInfo(f).Length)];
                using (var fs = File.OpenRead(f)) fs.ReadExactly(bytes, 0, bytes.Length);
                bool text = !bytes.Contains((byte)0);
                Append(text ? "--- Önizleme (ilk 4 KB) ---\n" + System.Text.Encoding.UTF8.GetString(bytes) : "İkili dosya: metin önizlemesi yok (" + Fmt.Bytes(new FileInfo(f).Length) + ").");
                Message = "Önizleme günlüğe yazıldı.";
            }
            finally { try { Directory.Delete(tmp, true); } catch { } }
        });
    }

    private async Task CompareAsync()
    {
        if (Selected() is not { } sel || sel.Path == "") { Message = "Karşılaştırılacak dosyayı seçin."; return; }
        var current = BackupContext.SnapshotPathToWindows(sel.Path);
        if (!File.Exists(current)) { Message = "Güncel dosya bulunamadı: " + current; return; }
        await RunBusy("Karşılaştırılıyor", async ct =>
        {
            var tmp = await RestoreToStaging(sel.Snap, sel.Path, ct) ?? throw new InvalidOperationException("Yedek dosya geri yüklenemedi.");
            try
            {
                var staged = StagedPath(tmp, sel.Path);
                var a = new FileInfo(staged); var b = new FileInfo(current);
                bool same = a.Length == b.Length && RegistryBackupService.Sha(staged) == RegistryBackupService.Sha(current);
                Message = same ? "Güncel dosya yedekle BİREBİR aynı." : $"FARKLI: yedek {Fmt.Bytes(a.Length)} / güncel {Fmt.Bytes(b.Length)}; güncel dosya {b.LastWriteTime:dd.MM.yyyy HH:mm} tarihinde değişmiş.";
                Append(Message);
            }
            finally { try { Directory.Delete(tmp, true); } catch { } }
        });
    }

    private async Task RestoreAsync()
    {
        if (Selected() is not { } sel) { Message = "Geri yüklenecek öğeyi seçin."; return; }
        if (!Ready(out var repo, out var pw)) return;
        bool original = _original.IsChecked;
        string target = string.IsNullOrWhiteSpace(_target.Text)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "ERO-Geri-Yukleme-" + DateTime.Now.ToString("yyyyMMdd-HHmmss")) : _target.Text.Trim();
        var what = sel.Path == "" ? $"anlık görüntü {sel.Snap[..Math.Min(8, sel.Snap.Length)]} içeriğinin TAMAMI" : sel.Path;
        if (!Confirm(original
            ? $"\"{what}\" özgün konuma geri yüklenecek.\nVar olan dosyalar {(_overwrite.IsChecked ? "önce '.ero-geri-yukleme-oncesi' olarak yedeklenip değiştirilecek" : "ATLANACAK (üzerine yazılmaz)")}.\n\nDevam edilsin mi?"
            : $"\"{what}\" şu klasöre geri yüklenecek:\n{target}\n\nVar olan dosyaların üzerine yazılmaz. Devam edilsin mi?", "Geri yükleme")) return;

        await RunBusy("Geri yükleniyor", async ct =>
        {
            var stage = original ? Path.Combine(Path.GetTempPath(), "ero-restore-" + Guid.NewGuid().ToString("N")) : target;
            Directory.CreateDirectory(stage);
            int rc = await _c.Restic.RestoreAsync(repo, pw, sel.Snap, stage, string.IsNullOrEmpty(sel.Path) ? null : sel.Path, "never", SetProgress, Append, ct);
            if (rc != 0) throw new InvalidOperationException($"restic geri yükleme kodu {rc}.");
            if (!original) { Message = "Geri yüklendi: " + target; Append(Message); return; }

            int copied = 0, skipped = 0, replaced = 0;
            foreach (var f in Directory.EnumerateFiles(stage, "*", SearchOption.AllDirectories))
            {
                ct.ThrowIfCancellationRequested();
                var rel = Path.GetRelativePath(stage, f).Replace('\\', '/');
                var dest = BackupContext.SnapshotPathToWindows("/" + rel);
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                if (File.Exists(dest))
                {
                    if (!_overwrite.IsChecked) { skipped++; Append("Atlandı (mevcut): " + dest); continue; }
                    if (RegistryBackupService.Sha(dest) == RegistryBackupService.Sha(f)) { skipped++; continue; }
                    File.Move(dest, dest + ".ero-geri-yukleme-oncesi", true); replaced++;
                }
                File.Copy(f, dest); copied++;
            }
            try { Directory.Delete(stage, true); } catch { }
            Message = $"Özgün konuma geri yüklendi: {copied} dosya kopyalandı ({replaced} dosya değiştirilip eskisi saklandı), {skipped} dosya atlandı.";
            Append(Message);
        }, "Geri Yükleme");
    }

    private async Task VerifyAsync()
    {
        if (!Ready(out var repo, out var pw)) return;
        await RunBusy("Depo bütünlüğü doğrulanıyor", async ct =>
        {
            int rc = await _c.Restic.CheckAsync(repo, pw, true, Append, ct);
            Message = rc == 0 ? "Doğrulama başarılı." : $"Doğrulama BAŞARISIZ (kod {rc}).";
            OpHistory.Add(BackupRunner.Area, "Doğrulama (restic check)", rc == 0 ? "Başarılı" : "Başarısız", Message);
            if (rc != 0) throw new InvalidOperationException(Message);
        });
    }
}
