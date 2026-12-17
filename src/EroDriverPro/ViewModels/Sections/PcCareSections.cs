using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Input;
using EroDriverPro.Core;
using EroDriverPro.Models;
using EroDriverPro.Services;
using Microsoft.Win32;

namespace EroDriverPro.ViewModels;

// 1) PC SAĞLIĞI ------------------------------------------------------------
public sealed class HealthSection : SectionViewModel
{
    private readonly HardwareInfoService _hw = new();
    public HealthSection() : base("PC SAĞLIĞI", "Gerçek zamanlı sistem bilgileri. Okunamayan değerler uydurulmaz; \"okunamadı\" olarak gösterilir.")
    {
        Actions.Add(Act("YENİLE", RefreshAsync, true));
    }
    public override Task OnShownAsync() => Status.Count == 0 ? RefreshAsync() : Task.CompletedTask;
    private async Task RefreshAsync()
    {
        await RunBusy("Sağlık bilgileri okunuyor", async ct =>
        {
            var items = await Task.Run(() => HealthService.Read(_hw), ct);
            UI(() => { Status.Clear(); foreach (var i in items) Status.Add(i); });
            int warn = items.Count(i => i.State == ItemState.Warn);
            Message = warn == 0 ? "Dikkat gerektiren bir durum bulunmadı." : $"{warn} öğe dikkat gerektiriyor.";
        });
    }
}

// 2) DİSK TEMİZLEYİCİ ------------------------------------------------------
public sealed record CleanRow([property: System.ComponentModel.DisplayName("Kategori")] string Category,
    [property: System.ComponentModel.DisplayName("Dosya")] string Name, [property: System.ComponentModel.DisplayName("Boyut")] string Size,
    [property: System.ComponentModel.DisplayName("Yol")] string Path);

public sealed class CleanerSection : SectionViewModel
{
    private List<CleanCategory> _cats = new();
    public CleanerSection() : base("DİSK TEMİZLEYİCİ", "Önce tarar, silmeden önce önizleme gösterir ve onay ister. Kişisel klasörlere (Belgeler, Masaüstü, İndirilenler, Resimler) dokunmaz.")
    {
        ChoicesTitle = "Temizlenecek kategoriler";
        Actions.Add(Act("TARA", ScanAsync, true));
        Actions.Add(Act("ÖNİZLE (SİLMEDEN)", PreviewAsync));
        Actions.Add(Act("SEÇİLENLERİ TEMİZLE", CleanAsync));
    }
    private IEnumerable<CleanCategory> Chosen() => Choices.Where(c => c.IsChecked).Select(c => (CleanCategory)c.Tag!);

    private async Task ScanAsync()
    {
        await RunBusy("Disk taranıyor", async ct =>
        {
            var cats = await Task.Run(() =>
            {
                var d = CleanerService.Define(); int i = 0;
                foreach (var c in d) { CleanerService.Scan(c, ct); SetProgress((double)++i / d.Count); }
                return d;
            }, ct);
            _cats = cats;
            UI(() =>
            {
                Choices.Clear();
                foreach (var c in cats)
                    Choices.Add(new ChoiceItem($"{c.Title} — {Fmt.Bytes(c.Bytes)} ({(c.IsRecycleBin ? "kutu" : c.Files.Count + " dosya")})", c.Description, c.DefaultSelected && c.Bytes > 0, c));
            });
            Message = $"Tarama bitti: toplam {Fmt.Bytes(cats.Sum(c => c.Bytes))} temizlenebilir. Kategorileri seçip önizleyin.";
            Append(Message);
        }, "Disk Temizleyici");
    }

    private Task PreviewAsync()
    {
        var sel = Chosen().ToList();
        if (sel.Count == 0) { Message = "Önce TARA'ya basın ve en az bir kategori seçin."; return Task.CompletedTask; }
        var rows = sel.SelectMany(c => c.Files.Select(f => new CleanRow(c.Title, Path.GetFileName(f.Path), Fmt.Bytes(f.Size), f.Path))).Take(2000).ToList();
        Rows = rows;
        Message = $"Önizleme (silinmedi): {sel.Count} kategori, {Fmt.Bytes(sel.Sum(c => c.Bytes))}. Tabloda ilk {rows.Count} dosya gösteriliyor.";
        Append(Message);
        return Task.CompletedTask;
    }

    private async Task CleanAsync()
    {
        var sel = Chosen().ToList();
        if (sel.Count == 0) { Message = "Seçili kategori yok."; return; }
        long total = sel.Sum(c => c.Bytes);
        if (!Confirm($"Şu kategoriler kalıcı olarak temizlenecek:\n\n• {string.Join("\n• ", sel.Select(c => c.Title))}\n\nToplam yaklaşık {Fmt.Bytes(total)}.\nBu işlem geri alınamaz. Devam edilsin mi?", "Temizliği onayla")) return;
        await RunBusy("Temizlik yapılıyor", async ct =>
        {
            var r = await Task.Run(() => CleanerService.Clean(sel, Append, SetProgress, ct), ct);
            Message = $"Temizlik bitti: {r.Deleted} dosya silindi, {r.Skipped} dosya atlandı (kullanımda/korumalı), {Fmt.Bytes(r.FreedBytes)} boşaldı.";
            Append(Message);
        }, "Disk Temizleyici");
    }
}

// 3) DİSK ANALİZÖRÜ --------------------------------------------------------
public sealed class AnalyzerSection : SectionViewModel
{
    private AnalysisResult? _res;
    private readonly InputItem _path;
    public AnalyzerSection() : base("DİSK ANALİZÖRÜ", "Klasör boyutları, en büyük dosyalar, dosya türleri ve karma (SHA-256) ile yinelenen dosya tespiti. Yeniden ayrışma noktaları takip edilmez.")
    {
        _path = new InputItem("Çözümlenecek sürücü/klasör", Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\");
        Inputs.Add(_path);
        Actions.Add(Act("ANALİZ ET", AnalyzeAsync, true));
        Actions.Add(Act("KLASÖRLER", () => Show(r => r.Folders)));
        Actions.Add(Act("EN BÜYÜK DOSYALAR", () => Show(r => r.Largest)));
        Actions.Add(Act("DOSYA TÜRLERİ", () => Show(r => r.Types)));
        Actions.Add(Act("YİNELENENLERİ BUL", DuplicatesAsync));
        Actions.Add(Act("SEÇİLİYİ KLASÖRDE GÖSTER", OpenSelected));
    }
    public override Task OnShownAsync()
    {
        if (Status.Count == 0)
            foreach (var d in DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady))
                Status.Add(new CheckItem($"{d.Name.TrimEnd('\\')}  {Fmt.Bytes(d.TotalSize - d.AvailableFreeSpace)} kullanılan / {Fmt.Bytes(d.TotalSize)}  (%{100.0 * (d.TotalSize - d.AvailableFreeSpace) / d.TotalSize:0})", 100.0 * (d.TotalSize - d.AvailableFreeSpace) / d.TotalSize > 90 ? ItemState.Warn : ItemState.Done));
        return Task.CompletedTask;
    }
    private async Task AnalyzeAsync()
    {
        var root = _path.Text.Trim();
        if (!Directory.Exists(root)) { Message = "Klasör bulunamadı: " + root; return; }
        await RunBusy("Disk çözümleniyor", async ct =>
        {
            _res = await Task.Run(() => AnalyzerService.Analyze(root, s => { SetMessage(s); }, ct), ct);
            Rows = _res.Folders;
            Message = $"{_res.TotalFiles:N0} dosya, {Fmt.Bytes(_res.TotalBytes)} çözümlendi. Tabloda klasör dağılımı var.";
            Append(Message);
        });
    }
    private Task Show<T>(Func<AnalysisResult, List<T>> pick)
    {
        if (_res is null) { Message = "Önce ANALİZ ET'e basın."; return Task.CompletedTask; }
        Rows = pick(_res); return Task.CompletedTask;
    }
    private async Task DuplicatesAsync()
    {
        if (_res is null) { Message = "Önce ANALİZ ET'e basın."; return; }
        await RunBusy("Yinelenen dosyalar aranıyor (karma)", async ct =>
        {
            var dups = await Task.Run(() => AnalyzerService.FindDuplicates(_res.Candidates, SetMessage, ct), ct);
            Rows = dups;
            Message = dups.Count == 0 ? "1 MB üzeri yinelenen dosya bulunmadı." : $"{dups.Select(d => d.Group).Distinct().Count()} yinelenen grup, {dups.Count} dosya. Hiçbir dosya silinmedi.";
            Append(Message);
        });
    }
    private Task OpenSelected()
    {
        var path = SelectedRow switch { BigFileRow b => b.Path, DupRow d => d.Path, FolderRow f => f.Path, _ => null };
        if (string.IsNullOrEmpty(path)) { Message = "Tablodan bir satır seçin."; return Task.CompletedTask; }
        try { Process.Start(new ProcessStartInfo("explorer.exe", File.Exists(path) ? $"/select,\"{path}\"" : $"\"{path}\"") { UseShellExecute = true }); }
        catch (Exception ex) { Message = "Açılamadı: " + ex.Message; }
        return Task.CompletedTask;
    }
}

// 4) BAŞLANGIÇ YÖNETİCİSİ ---------------------------------------------------
public sealed class StartupSection : SectionViewModel
{
    public StartupSection() : base("BAŞLANGIÇ YÖNETİCİSİ", "Windows açılışında başlayan uygulamalar. Devre dışı bırakma Windows'un kendi mekanizmasıyla yapılır; dosya ve kayıtlar silinmez.")
    {
        Actions.Add(Act("YENİLE", RefreshAsync, true));
        Actions.Add(Act("SEÇİLİYİ DEVRE DIŞI BIRAK", () => Toggle(false)));
        Actions.Add(Act("SEÇİLİYİ ETKİNLEŞTİR", () => Toggle(true)));
    }
    public override Task OnShownAsync() => Rows is null ? RefreshAsync() : Task.CompletedTask;
    private async Task RefreshAsync()
    {
        await RunBusy("Başlangıç öğeleri okunuyor", async ct =>
        {
            var rows = await Task.Run(() => StartupService.Enumerate().Select(StartupService.ToRow).OrderBy(r => r.Name).ToList(), ct);
            Rows = rows;
            Message = $"{rows.Count} başlangıç öğesi, {rows.Count(r => r.Entry.Enabled)} etkin.";
        });
    }
    private async Task Toggle(bool enable)
    {
        if (SelectedRow is not StartupRow row) { Message = "Tablodan bir öğe seçin."; return; }
        if (!Confirm($"\"{row.Name}\" başlangıçta {(enable ? "etkinleştirilsin" : "devre dışı bırakılsın")} mı?\n(Dosyası silinmez.)")) return;
        if (StartupService.SetEnabled(row.Entry, enable, out var err))
        {
            OpHistory.Add("Başlangıç", $"{row.Name} {(enable ? "etkinleştirildi" : "devre dışı bırakıldı")}", "Başarılı");
            Message = $"{row.Name}: {(enable ? "etkinleştirildi" : "devre dışı bırakıldı")}."; await RefreshAsync();
        }
        else { Message = "Değiştirilemedi: " + err; OpHistory.Add("Başlangıç", row.Name, "Başarısız", err); }
    }
}

// 5) SİSTEM ONARIMI ---------------------------------------------------------
public sealed class RepairSection : SectionViewModel
{
    public RepairSection() : base("SİSTEM ONARIMI", "Windows'un kendi araçları. Gerçek komut çıktısı ve çıkış kodları aşağıda gösterilir; ilerleme komutun bildirdiği yüzdeden gelir.")
    {
        Actions.Add(Act("DISM SAĞLIK DENETİMİ", () => Dism("/CheckHealth"), true));
        Actions.Add(Act("DISM TARAMA", () => Dism("/ScanHealth")));
        Actions.Add(Act("DISM ONARIM", () => Dism("/RestoreHealth")));
        Actions.Add(Act("SFC TARAMA", Sfc));
        Actions.Add(Act("BİLEŞEN DEPOSU TEMİZLİĞİ", () => Dism("/StartComponentCleanup")));
        Actions.Add(Act("DİSK HATA DENETİMİ (SALT OKUNUR)", Chkdsk));
        Actions.Add(Act("WINDOWS UPDATE DURUMU", UpdateStatus));
        Actions.Add(Act("AĞ TANILAMA", Network));
        Actions.Add(Act("GERİ YÜKLEME NOKTASI OLUŞTUR", RestorePoint));
        Actions.Add(Act("YENİDEN BAŞLATMA GEREKLİ Mİ?", PendingCheck));
    }
    private bool NeedAdmin() { if (SystemRepairService.IsElevated()) return false; Message = "Bu işlem için uygulamayı yönetici olarak çalıştırmanız gerekir (DLL Merkezi → Windows Sistem Onarımı yeniden başlatma isteği sunar)."; return true; }

    private async Task Dism(string verb)
    {
        if (NeedAdmin()) return;
        if (verb is "/RestoreHealth" or "/StartComponentCleanup" && !Confirm($"DISM {verb} çalıştırılacak. Birkaç dakika sürebilir. Devam edilsin mi?")) return;
        await RunBusy("DISM " + verb, async ct =>
        {
            int rc = await MaintenanceService.Dism(verb, Append, SetProgress, ct);
            Message = SystemRepairService.DescribeDism(rc); Append(Message);
        }, "Sistem Onarımı");
    }
    private async Task Sfc()
    {
        if (NeedAdmin()) return;
        await RunBusy("SFC /scannow", async ct => { int rc = await MaintenanceService.Sfc(Append, SetProgress, ct); Message = SystemRepairService.DescribeSfc(rc); Append(Message); }, "Sistem Onarımı");
    }
    private async Task Chkdsk()
    {
        var drive = Path.GetPathRoot(Environment.SystemDirectory)!.TrimEnd('\\');
        await RunBusy($"chkdsk {drive} (salt okunur)", async ct =>
        {
            int rc = await MaintenanceService.ChkdskReadOnly(drive, Append, SetProgress, ct);
            Message = rc == 0 ? "Disk denetimi hata bulmadı (çıkış kodu 0)." : $"Disk denetimi çıkış kodu {rc}. Çıktıyı inceleyin; onarım için komut satırından chkdsk /f gerekir.";
        }, "Sistem Onarımı");
    }
    private Task UpdateStatus() { var s = MaintenanceService.WindowsUpdateStatus(); Message = s; Append(s); return Task.CompletedTask; }
    private async Task Network()
    {
        await RunBusy("Ağ tanılama", async ct => { foreach (var l in await MaintenanceService.NetworkDiagnosticsAsync(ct)) Append(l); Message = "Ağ tanılama bitti; sonuçlar günlükte."; }, "Sistem Onarımı");
    }
    private async Task RestorePoint()
    {
        if (NeedAdmin()) return;
        if (!Confirm("Bir sistem geri yükleme noktası oluşturulsun mu?\n(Geri yükleme noktası tam sistem yedeği DEĞİLDİR; yalnızca sistem dosyaları ve ayarlar içindir.)")) return;
        await RunBusy("Geri yükleme noktası oluşturuluyor", async ct =>
        {
            var (ok, msg) = await Task.Run(() => MaintenanceService.CreateRestorePoint("ERO DRIVER PRO " + DateTime.Now.ToString("dd.MM.yyyy HH:mm")), ct);
            Message = msg; Append(msg); if (!ok) throw new InvalidOperationException(msg);
        }, "Sistem Onarımı");
    }
    private Task PendingCheck() { Message = HealthService.PendingRestart() ? "Windows yeniden başlatma bekliyor." : "Yeniden başlatma gerekmiyor."; Append(Message); return Task.CompletedTask; }
}

// 6) OPTİMİZASYON -----------------------------------------------------------
public sealed class OptimizationSection : SectionViewModel
{
    public OptimizationSection() : base("OPTİMİZASYON", "Yalnızca belgelenmiş iki ayar değişir: güç planı ve Windows Oyun Modu. Özgün değerler kaydedilir; Windows Defender, Güvenlik Duvarı ve Windows Update'e dokunulmaz.")
    {
        foreach (var p in OptimizationService.Profiles)
        {
            var prof = p;
            Actions.Add(Act(prof.Name.ToUpperInvariant() + " PROFİLİNİ UYGULA", () => Apply(prof), prof.Key == "normal"));
        }
        Actions.Add(Act("VARSAYILANLARA DÖN (ÖZGÜN AYARLAR)", Restore));
        foreach (var p in OptimizationService.Profiles) Status.Add(new CheckItem($"{p.Name}: {string.Join("; ", p.Documented)}", ItemState.Pending));
    }
    public override async Task OnShownAsync()
    {
        try { var g = await OptimizationService.ActiveSchemeAsync(); Message = $"Etkin güç planı: {g ?? "okunamadı"}. Özgün ayar kaydı: {(OptimizationService.HasSavedOriginal ? "var" : "yok (henüz profil uygulanmadı)")}."; } catch { }
    }
    private async Task Apply(OptProfile p)
    {
        if (!Confirm($"{p.Name} profili uygulanacak:\n\n• {string.Join("\n• ", p.Documented)}\n\nÖzgün ayarlar kaydedilir ve VARSAYILANLARA DÖN ile geri yüklenebilir. Devam edilsin mi?")) return;
        await RunBusy(p.Name + " profili uygulanıyor", async ct => { await OptimizationService.ApplyAsync(p, Append); Message = p.Name + " profili uygulandı."; }, "Optimizasyon");
    }
    private async Task Restore()
    {
        await RunBusy("Özgün ayarlar geri yükleniyor", async ct => { Message = await OptimizationService.RestoreAsync(Append) ? "Özgün ayarlar geri yüklendi." : "Geri yüklenecek kayıt yok."; }, "Optimizasyon");
    }
}

// 7) BAKIM GEÇMİŞİ -----------------------------------------------------------
public sealed class HistorySection : SectionViewModel
{
    private readonly string? _area;
    public HistorySection(string title, string? area = null) : base(title, "Yapılan işlemlerin kalıcı kaydı (%LOCALAPPDATA%\\EroDriverPro\\history.jsonl).")
    {
        _area = area;
        Actions.Add(Act("YENİLE", Refresh, true));
    }
    public override Task OnShownAsync() => Refresh();
    private Task Refresh()
    {
        var all = _area == "Yedekleme" ? OpHistory.ReadAll().Where(h => h.Area.StartsWith("Yedek") || h.Area.StartsWith("Geri") || h.Area.StartsWith("Kayıt") || h.Area.StartsWith("Sürücü Yedeği") || h.Area.StartsWith("Zamanlan")).ToList()
                                           : OpHistory.ReadAll().Where(h => !(h.Area.StartsWith("Yedek") || h.Area.StartsWith("Geri") || h.Area.StartsWith("Kayıt Defteri") || h.Area.StartsWith("Sürücü Yedeği") || h.Area.StartsWith("Zamanlan"))).ToList();
        Rows = all; Message = $"{all.Count} kayıt.";
        return Task.CompletedTask;
    }
}
