using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using System.Windows;
using System.Windows.Data;
using EroDriverPro.Core;
using EroDriverPro.Models;
using EroDriverPro.Services;
using Microsoft.Win32;

namespace EroDriverPro.ViewModels;

public sealed class RuntimeItem : ObservableObject
{
    public RuntimeItem(RuntimeFamily f, RelayCommand install)
    {
        Family = f; InstallCommand = install;
        State = f.Installed ? ItemState.Done : f.Recommended ? ItemState.Warn : ItemState.Pending;
    }
    public RuntimeFamily Family { get; }
    public ItemState State { get; }
    public RelayCommand InstallCommand { get; }
    public string Title => $"{Family.Name} ({Family.Arch})";
    public string StatusText => Family.Installed ? $"Kurulu {Family.Version}" : Family.Recommended ? "Eksik (önerilir)" : "Kurulu değil";
    public bool CanInstall => !Family.Installed && Family.DownloadUrl is not null;
}

public sealed class DllCenterViewModel : ObservableObject
{
    private readonly DllScanner _scanner = new();
    private readonly SystemRepairService _repair = new();
    private CancellationTokenSource? _cts;
    private List<string> _targets = new();
    private string _targetText = "Hedef: çalışan uygulamalar";
    private DllScanSummary? _last;
    private ICollectionView? _view;
    private bool _busy;
    private double _progress;
    private string _progressText = "", _status = "Hazır", _summary = "Henüz tarama yapılmadı.", _log = "", _busyTitle = "";
    private int _filter;
    private string[] _chips = new string[7];

    public DllCenterViewModel()
    {
        StartScanCommand = new RelayCommand(_ => _ = StartDefaultScanAsync(), _ => !IsBusy);
        AnalyzeExeCommand = new RelayCommand(_ => _ = AnalyzeExeAsync(), _ => !IsBusy);
        ScanFolderCommand = new RelayCommand(_ => _ = ScanFolderAsync(), _ => !IsBusy);
        RepairCommand = new RelayCommand(_ => _ = RepairAsync(), _ => !IsBusy);
        RuntimeCommand = new RelayCommand(_ => _ = FindRuntimeAsync(), _ => !IsBusy);
        ReportCommand = new RelayCommand(_ => ShowReport());
        CancelCommand = new RelayCommand(_ => _cts?.Cancel(), _ => IsBusy);
        UpdateChips();
        EngineText = DllScanner.EngineAvailable ? "Motor: Dependencies (MIT) hazır" : "Motor bulunamadı: tools\\Dependencies";
    }

    public RelayCommand StartScanCommand { get; }
    public RelayCommand AnalyzeExeCommand { get; }
    public RelayCommand ScanFolderCommand { get; }
    public RelayCommand RepairCommand { get; }
    public RelayCommand RuntimeCommand { get; }
    public RelayCommand ReportCommand { get; }
    public RelayCommand CancelCommand { get; }

    public ObservableCollection<RuntimeItem> Runtimes { get; } = new();
    public string EngineText { get; }
    public ICollectionView? Findings { get => _view; private set => Set(ref _view, value); }
    public bool IsBusy { get => _busy; private set { if (Set(ref _busy, value)) { Raise(nameof(NotBusy)); CommandManager_Invalidate(); } } }
    public bool NotBusy => !_busy;
    public double Progress { get => _progress; private set => Set(ref _progress, value); }
    public string ProgressText { get => _progressText; private set => Set(ref _progressText, value); }
    public string BusyTitle { get => _busyTitle; private set => Set(ref _busyTitle, value); }
    public string Status { get => _status; private set => Set(ref _status, value); }
    public string Summary { get => _summary; private set => Set(ref _summary, value); }
    public string TargetText { get => _targetText; private set => Set(ref _targetText, value); }
    public string LogText { get => _log; private set => Set(ref _log, value); }
    public string Chip0 => _chips[0]; public string Chip1 => _chips[1]; public string Chip2 => _chips[2]; public string Chip3 => _chips[3];
    public string Chip4 => _chips[4]; public string Chip5 => _chips[5]; public string Chip6 => _chips[6];
    public int FilterIndex { get => _filter; set { if (Set(ref _filter, value)) _view?.Refresh(); } }

    private static void CommandManager_Invalidate() => System.Windows.Input.CommandManager.InvalidateRequerySuggested();

    private void Append(string line)
    {
        var s = _log.Length > 30000 ? _log[^20000..] : _log;
        LogText = s + line + Environment.NewLine;
    }
    private void Begin(string title) { _cts = new CancellationTokenSource(); BusyTitle = title; Progress = 0; ProgressText = ""; IsBusy = true; Status = title + "..."; }
    private void End() { IsBusy = false; _cts?.Dispose(); _cts = null; }

    // ---------------- DLL TARAMASI ----------------
    private async Task StartDefaultScanAsync()
    {
        if (_targets.Count == 0)
        {
            _targets = RunningApps();
            TargetText = $"Hedef: çalışan uygulamalar ({_targets.Count} dosya)";
        }
        await ScanAsync(_targets);
    }

    private static List<string> RunningApps()
    {
        var win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in Process.GetProcesses())
        {
            try
            {
                var path = p.MainModule?.FileName;
                if (!string.IsNullOrEmpty(path) && !path.StartsWith(win, StringComparison.OrdinalIgnoreCase)) set.Add(path);
            }
            catch { /* erişilemeyen süreçler atlanır */ }
            finally { p.Dispose(); }
            if (set.Count >= 100) break;
        }
        return set.ToList();
    }

    private async Task AnalyzeExeAsync()
    {
        var dlg = new OpenFileDialog { Title = "Analiz edilecek EXE veya DLL dosyalarını seçin", Filter = "Uygulama ve kitaplık (*.exe;*.dll)|*.exe;*.dll", Multiselect = true };
        if (dlg.ShowDialog() != true) return;
        _targets = dlg.FileNames.ToList();
        TargetText = $"Hedef: seçilen {_targets.Count} dosya";
        await ScanAsync(_targets);
    }

    private async Task ScanFolderAsync()
    {
        var dlg = new OpenFolderDialog { Title = "Taranacak klasörü veya oyun kurulum dizinini seçin" };
        if (dlg.ShowDialog() != true) return;
        const int cap = 400;
        var files = await Task.Run(() => DllScanner.EnumerateTargets(dlg.FolderName, cap, out _));
        bool capped = files.Count >= cap;
        _targets = files;
        TargetText = $"Hedef: {dlg.FolderName} ({files.Count} dosya{(capped ? $", ilk {cap} ile sınırlı" : "")})";
        await ScanAsync(files, capped);
    }

    private async Task ScanAsync(IReadOnlyList<string> files, bool capped = false)
    {
        if (files.Count == 0) { Status = "Taranacak EXE/DLL bulunamadı."; return; }
        if (!DllScanner.EngineAvailable) { Status = "DLL analiz motoru bulunamadı (tools\\Dependencies)."; Append("Motor yok: " + DllScanner.EnginePath); return; }
        Begin("DLL taraması");
        Append($"[{DateTime.Now:HH:mm:ss}] Tarama başladı: {files.Count} dosya");
        var prog = new Progress<DllProgress>(p =>
        {
            Progress = p.Total == 0 ? 0 : (double)p.Done / p.Total;
            ProgressText = $"{p.Done} / {p.Total} dosya  •  {Path.GetFileName(p.Current)}";
        });
        try
        {
            var res = await _scanner.ScanAsync(files, prog, _cts!.Token, capped);
            _last = res;
            SetResults(res);
            foreach (var e in res.Errors.Take(10)) Append("Uyarı: " + e);
            Status = res.Problems == 0 ? "Tarama tamamlandı: sorun bulunmadı." : $"Tarama tamamlandı: {res.Problems} sorun bulundu.";
            Append($"[{DateTime.Now:HH:mm:ss}] {Status} ({res.Duration.TotalSeconds:0.0} sn)");
        }
        catch (OperationCanceledException) { Status = "Tarama iptal edildi."; Append("Tarama kullanıcı tarafından iptal edildi."); }
        catch (Exception ex) { Log.Error("DLL taraması başarısız", ex); Status = "Tarama başarısız: " + ex.Message; Append("Hata: " + ex.Message); }
        finally { End(); }
    }

    private void SetResults(DllScanSummary r)
    {
        var view = CollectionViewSource.GetDefaultView(r.Findings.ToList());
        view.Filter = o => o is DllFinding f && (_filter == 0 || (int)f.Category + 1 == _filter);
        Findings = view;
        Summary = $"{r.FilesScanned} dosya tarandı  •  {r.Problems} sorun  •  {r.Healthy} sorunsuz dosya" + (r.Capped ? "  •  dosya sayısı sınırlandı" : "");
        UpdateChips(r);
    }

    private void UpdateChips(DllScanSummary? r = null)
    {
        int C(DllCategory c) => r?.Findings.Count(f => f.Category == c) ?? 0;
        _chips = new[]
        {
            "Tümü", $"Eksik DLL ({C(DllCategory.MissingDll)})", $"Bozuk bağımlılık ({C(DllCategory.BrokenDependency)})",
            $"Mimari uyumsuzluğu ({C(DllCategory.ArchMismatch)})", $"Runtime eksikliği ({C(DllCategory.RuntimeMissing)})",
            $"Windows sistem dosyası hatası ({C(DllCategory.SystemFileError)})", $"Sorunsuz dosyalar ({C(DllCategory.Healthy)})"
        };
        foreach (var n in new[] { nameof(Chip0), nameof(Chip1), nameof(Chip2), nameof(Chip3), nameof(Chip4), nameof(Chip5), nameof(Chip6) }) Raise(n);
    }

    // ---------------- WINDOWS SİSTEM ONARIMI ----------------
    private async Task RepairAsync()
    {
        if (!SystemRepairService.IsElevated())
        {
            var ask = MessageBox.Show("DISM ve SFC için yönetici yetkisi gerekir.\n\nUygulama yönetici olarak yeniden başlatılsın mı? (Windows onay penceresi çıkacak.)",
                "ERO DRIVER PRO", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (ask == MessageBoxResult.Yes)
            {
                try
                {
                    Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "--open=dll") { UseShellExecute = true, Verb = "runas" });
                    Application.Current.Shutdown();
                }
                catch (Exception ex) { Append("Yeniden başlatılamadı: " + ex.Message); }
            }
            return;
        }
        var ok = MessageBox.Show("Şu komutlar sırayla çalıştırılacak:\n\n1) DISM /Online /Cleanup-Image /RestoreHealth\n2) SFC /scannow\n\nBu işlem birkaç dakika sürebilir ve Windows bileşen deposunu onarır. Devam edilsin mi?",
            "Windows Sistem Onarımı", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (ok != MessageBoxResult.Yes) return;

        Begin("Windows sistem onarımı");
        try
        {
            var ct = _cts!.Token;
            Append($"[{DateTime.Now:HH:mm:ss}] DISM başlıyor...");
            ProgressText = "DISM /Online /Cleanup-Image /RestoreHealth";
            int c1 = await _repair.RunAsync(SystemRepairService.DismPath, "/Online /Cleanup-Image /RestoreHealth", false, Append, p => Progress = p * 0.5, ct);
            Append(SystemRepairService.DescribeDism(c1));
            Progress = 0.5;
            Append($"[{DateTime.Now:HH:mm:ss}] SFC başlıyor...");
            ProgressText = "SFC /scannow";
            int c2 = await _repair.RunAsync(SystemRepairService.SfcPath, "/scannow", true, Append, p => Progress = 0.5 + p * 0.5, ct);
            Append(SystemRepairService.DescribeSfc(c2));
            Progress = 1;
            Status = c1 == 0 && c2 == 0 ? "Sistem onarımı komutları tamamlandı. Çıktıyı inceleyin." : "Onarım komutları tamamlandı; hata kodlarını günlükte inceleyin.";
        }
        catch (OperationCanceledException) { Status = "Onarım iptal edildi."; Append("Onarım iptal edildi (kısmi değişiklikler Windows tarafından yönetilir)."); }
        catch (Exception ex) { Log.Error("Sistem onarımı başarısız", ex); Status = "Onarım başarısız: " + ex.Message; Append("Hata: " + ex.Message); }
        finally { End(); }
    }

    // ---------------- EKSİK RUNTIME BUL ----------------
    private async Task FindRuntimeAsync()
    {
        Begin("Runtime denetimi");
        try
        {
            var fams = await Task.Run(() => RuntimeService.Evaluate());
            Runtimes.Clear();
            foreach (var f in fams) Runtimes.Add(new RuntimeItem(f, new RelayCommand(_ => _ = InstallRuntimeAsync(f), _ => !IsBusy && f.DownloadUrl is not null && !f.Installed)));
            int missing = fams.Count(f => f.Recommended && !f.Installed);
            Status = missing == 0 ? "Önerilen çalışma zamanları kurulu." : $"{missing} önerilen çalışma zamanı eksik.";
            Append($"[{DateTime.Now:HH:mm:ss}] Runtime denetimi: {Status}");
        }
        catch (Exception ex) { Log.Error("Runtime denetimi başarısız", ex); Status = "Denetim başarısız: " + ex.Message; }
        finally { End(); }
    }

    private async Task InstallRuntimeAsync(RuntimeFamily f)
    {
        if (f.DownloadUrl is null) return;
        var ask = MessageBox.Show($"{f.Name} ({f.Arch}) paketi Microsoft'un resmî adresinden indirilecek:\n{f.DownloadUrl}\n\nİndirmeden sonra dijital imza doğrulanacak ve kurmadan önce tekrar sorulacak. Devam edilsin mi?",
            "Runtime indir", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (ask != MessageBoxResult.Yes) return;
        Begin("Runtime indiriliyor");
        try
        {
            var dest = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "EroDriverPro", "downloads",
                $"vc_redist_{f.Name.Replace(' ', '_').Replace("+", "p")}_{f.Arch}.exe");
            var prog = new Progress<double>(v => { Progress = v; ProgressText = $"%{Math.Round(v * 100)} indirildi"; });
            Append($"İndiriliyor: {f.DownloadUrl}");
            await RuntimeService.DownloadAsync(f.DownloadUrl, dest, prog, _cts!.Token);
            var r = AuthenticodeVerifier.Verify(dest);
            Append($"İmza denetimi: {r.Message} İmzalayan: {(string.IsNullOrEmpty(r.Signer) ? "—" : r.Signer)}");
            if (!r.Valid || !r.Signer.Contains(RuntimeService.OfficialSigner, StringComparison.OrdinalIgnoreCase))
            {
                Status = "İndirilen dosya doğrulanamadı; kurulum yapılmadı.";
                MessageBox.Show("İndirilen dosyanın Microsoft imzası doğrulanamadı. Güvenliğiniz için kurulum başlatılmadı.\n\n" + r.Message, "Doğrulama başarısız", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            var go = MessageBox.Show($"İmza doğrulandı ({r.Signer}).\n\nKurulum şimdi başlatılsın mı?", "Kurulumu başlat", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (go != MessageBoxResult.Yes) { Status = "İndirildi, kurulum başlatılmadı: " + dest; return; }
            Process.Start(new ProcessStartInfo(dest) { UseShellExecute = true });
            Status = "Kurulum penceresi açıldı. Bitince EKSİK RUNTIME BUL ile yeniden denetleyin.";
            Append("Kurulum başlatıldı: " + dest);
        }
        catch (OperationCanceledException) { Status = "İndirme iptal edildi."; }
        catch (Exception ex) { Log.Error("Runtime indirme hatası", ex); Status = "İndirme başarısız: " + ex.Message; Append("Hata: " + ex.Message); }
        finally { End(); }
    }

    // ---------------- RAPOR ----------------
    private void ShowReport()
    {
        if (_last is null) { Status = "Rapor için önce bir tarama yapın."; return; }
        try
        {
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "EroDriverPro", "reports");
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, $"dll-raporu-{DateTime.Now:yyyyMMdd-HHmmss}.txt");
            var sb = new StringBuilder();
            sb.AppendLine("ERO DRIVER PRO — DLL Raporu");
            sb.AppendLine($"Tarih: {DateTime.Now:dd.MM.yyyy HH:mm}  |  Süre: {_last.Duration.TotalSeconds:0.0} sn");
            sb.AppendLine($"{_last.FilesScanned} dosya tarandı, {_last.Problems} sorun, {_last.Healthy} sorunsuz.");
            sb.AppendLine(new string('-', 80));
            foreach (var f in _last.Findings.Where(f => f.Category != DllCategory.Healthy))
            {
                sb.AppendLine($"[{f.SeverityText}] {f.CategoryText}: {f.FileName}");
                sb.AppendLine($"  Yol: {f.FullPath}");
                sb.AppendLine($"  Etkilenen uygulama: {f.AffectedApp}");
                sb.AppendLine($"  Ayrıntı: {f.Detail}");
                sb.AppendLine($"  Önerilen onarım: {f.Recommendation}");
                sb.AppendLine();
            }
            if (_last.Errors.Count > 0) { sb.AppendLine("Uyarılar:"); foreach (var e in _last.Errors) sb.AppendLine("  " + e); }
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(true));
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true });
            Status = "Rapor açıldı: " + path;
        }
        catch (Exception ex) { Log.Error("Rapor yazılamadı", ex); Status = "Rapor oluşturulamadı: " + ex.Message; }
    }
}
