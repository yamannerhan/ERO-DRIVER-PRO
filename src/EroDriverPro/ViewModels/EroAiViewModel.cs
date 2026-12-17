using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Windows;
using EroDriverPro.Core;
using EroDriverPro.Models;
using EroDriverPro.Services;
using Microsoft.Win32;

namespace EroDriverPro.ViewModels;

public sealed record InfoRow(string Label, string Value);
public sealed record ActionItem(string Text, RelayCommand Command, bool Primary = false);

/// <summary>EROAI APK ve EROAI PC Asistanı sayfalarının ortak modeli. Dosyalar kurulum paketinin içindedir (eroai klasörü).</summary>
public sealed class EroAiViewModel : ObservableObject
{
    private readonly bool _isApk;
    private EroAiAsset? _asset;
    private string _log = "", _warning = "";
    private bool _busy;

    public EroAiViewModel(bool isApk)
    {
        _isApk = isApk;
        Title = isApk ? "EROAI APK" : "EROAI PC Asistanı";
        Icon = isApk ? "🤖" : "🖥";
        Subtitle = isApk ? "Mobil sanal asistan — Android uygulaması" : "Masaüstü yapay zekâ asistanı — Windows sürümü";
        Reload();
    }

    public string Title { get; }
    public string Icon { get; }
    public string Subtitle { get; }
    public ObservableCollection<InfoRow> Info { get; } = new();
    public ObservableCollection<ActionItem> Actions { get; } = new();
    public ObservableCollection<string> Permissions { get; } = new();
    public bool HasPermissions => Permissions.Count > 0;
    public string Warning { get => _warning; private set { Set(ref _warning, value); Raise(nameof(HasWarning)); } }
    public bool HasWarning => !string.IsNullOrEmpty(_warning);
    public CheckItem Verify { get; } = new("Doğrulanıyor...", ItemState.Running);
    public string Log { get => _log; private set => Set(ref _log, value); }

    private void Append(string s) => Log = (_log.Length > 20000 ? _log[^10000..] : _log) + $"[{DateTime.Now:HH:mm:ss}] {s}{Environment.NewLine}";

    private void Reload()
    {
        Info.Clear(); Actions.Clear(); Permissions.Clear();
        var (apk, pc) = EroAiService.LoadManifest();
        _asset = _isApk ? apk : pc;
        if (_asset is null)
        {
            Verify.State = ItemState.Warn; Verify.Text = "Paket dosyası bulunamadı (eroai klasörü eksik).";
            Warning = "Bu kurulum paketinde EROAI dosyası yok. ERO DRIVER PRO'yu yeniden kurun.";
            return;
        }
        var sizeMb = $"{_asset.Size / 1024d / 1024:0.0} MB";
        if (_isApk)
        {
            Info.Add(new("Uygulama", _asset.AppName ?? "EROAİ"));
            Info.Add(new("Sürüm", $"{_asset.VersionName} (kod {_asset.VersionCode})"));
            Info.Add(new("Paket adı", _asset.Package ?? ""));
            Info.Add(new("Gereken Android", $"Android 8.0 (API {_asset.MinSdk}) ve üstü"));
            Info.Add(new("Boyut", sizeMb));
            Info.Add(new("APK imzası", _asset.Signed ? "İmzalı (v1/v2/v3)" : "İmzasız"));
            foreach (var p in _asset.Permissions) Permissions.Add(p);
            Raise(nameof(HasPermissions));
            Actions.Add(new("BİLGİSAYARA KAYDET", new RelayCommand(_ => _ = SaveApkAsync(), _ => !_busy), true));
            Actions.Add(new("TELEFONA YÜKLE (ADB)", new RelayCommand(_ => _ = AdbInstallAsync(), _ => !_busy)));
            Actions.Add(new("KLASÖRDE GÖSTER", new RelayCommand(_ => ShowInFolder())));
            Warning = "Bu uygulama telefonunuzda hassas izinler ister (aşağıdaki listeye bakın). Kurmadan önce gözden geçirin. Telefona kurmak için APK'yı kaydedip aktarın veya USB hata ayıklama açıkken ADB ile yükleyin.";
        }
        else
        {
            Info.Add(new("Uygulama", "EROAİ PC Sanal Asistan"));
            Info.Add(new("Mimari", "Windows x64"));
            Info.Add(new("Boyut", sizeMb));
            Info.Add(new("Dijital imza", _asset.Signed ? "İmzalı" : "İmzasız"));
            RefreshInstalled();
            Actions.Add(new("KUR", new RelayCommand(_ => InstallPc(), _ => !_busy), true));
            Actions.Add(new("BAŞLAT", new RelayCommand(_ => LaunchPc(), _ => FindInstalledExe() is not null)));
            Actions.Add(new("DURUMU YENİLE", new RelayCommand(_ => { Info.RemoveAt(Info.Count - 1); RefreshInstalled(); })));
            Actions.Add(new("KLASÖRDE GÖSTER", new RelayCommand(_ => ShowInFolder())));
            if (!_asset.Signed)
                Warning = "Bu kurulum dosyası dijital olarak imzalı değil; Windows SmartScreen uyarı verebilir. Dosyanın paketlendiğinden beri değişmediği SHA-256 ile doğrulanır.";
        }
        _ = VerifyAsync();
    }

    private async Task VerifyAsync()
    {
        try
        {
            Verify.State = ItemState.Running; Verify.Text = "SHA-256 doğrulanıyor...";
            bool ok = await Task.Run(() => EroAiService.VerifyAsync(_asset!));
            Verify.State = ok ? ItemState.Done : ItemState.Warn;
            Verify.Text = ok ? $"SHA-256 doğrulandı ({_asset!.Sha256[..12]}…)" : "SHA-256 eşleşmiyor: dosya değişmiş veya bozuk. Kullanmayın.";
            Append(Verify.Text);
        }
        catch (Exception ex) { Verify.State = ItemState.Warn; Verify.Text = "Doğrulama yapılamadı: " + ex.Message; Log2(ex); }
    }

    private static void Log2(Exception ex) => Core.Log.Warn("EROAI doğrulama hatası", ex);

    private async Task<bool> EnsureVerifiedAsync()
    {
        if (_asset is null) return false;
        if (await EroAiService.VerifyAsync(_asset)) return true;
        Append("SHA-256 eşleşmedi; işlem durduruldu.");
        MessageBox.Show("Dosyanın SHA-256 değeri paketle eşleşmiyor. Güvenliğiniz için işlem durduruldu.", "Doğrulama başarısız", MessageBoxButton.OK, MessageBoxImage.Warning);
        return false;
    }

    private async Task SaveApkAsync()
    {
        if (!await EnsureVerifiedAsync()) return;
        var dlg = new SaveFileDialog { Filter = "Android paketi (*.apk)|*.apk", FileName = "EROAI.apk" };
        if (dlg.ShowDialog() != true) return;
        try { File.Copy(_asset!.FullPath, dlg.FileName, true); Append("Kaydedildi: " + dlg.FileName); }
        catch (Exception ex) { Append("Kaydedilemedi: " + ex.Message); }
    }

    private async Task AdbInstallAsync()
    {
        if (!await EnsureVerifiedAsync()) return;
        var adb = EroAiService.FindAdb();
        if (adb is null)
        {
            Append("ADB bulunamadı. Android SDK Platform-Tools kurulu değil. APK'yı kaydedip telefona aktararak kurabilirsiniz.");
            MessageBox.Show("ADB (Android Platform-Tools) bulunamadı.\n\nAPK'yı BİLGİSAYARA KAYDET ile kaydedip telefona aktarın ve telefonda açın.", "ADB yok", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        _busy = true;
        try
        {
            var (_, devs) = await EroAiService.RunAsync(adb, "devices", CancellationToken.None);
            var ready = devs.Split('\n').Skip(1).Select(l => l.Trim().Split('\t')).Where(p => p.Length == 2 && p[1] == "device").Select(p => p[0]).ToList();
            if (devs.Contains("unauthorized")) Append("Telefonda USB hata ayıklama izni bekleniyor. Telefon ekranında onaylayın.");
            if (ready.Count != 1) { Append(ready.Count == 0 ? "Bağlı ve yetkili Android cihaz yok." : "Birden fazla cihaz bağlı; yalnızca bir telefon bağlayın."); return; }
            var ask = MessageBox.Show($"EROAİ {_asset!.VersionName} cihaza ({ready[0]}) yüklensin mi?\nUygulama hassas izinler ister.", "Telefona yükle", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (ask != MessageBoxResult.Yes) return;
            Append("adb install çalışıyor...");
            var (code, outp) = await EroAiService.RunAsync(adb, $"-s {ready[0]} install -r \"{_asset.FullPath}\"", CancellationToken.None);
            Append(outp);
            Append(code == 0 && outp.Contains("Success") ? "Yükleme başarılı." : $"Yükleme başarısız (kod {code}).");
        }
        catch (Exception ex) { Append("ADB hatası: " + ex.Message); }
        finally { _busy = false; }
    }

    private string? FindInstalledExe() => EroAiService.FindInstalledPc()?.ExePath;

    private void RefreshInstalled()
    {
        var inst = EroAiService.FindInstalledPc();
        Info.Add(new("Kurulum durumu", inst is null ? "Kurulu olarak algılanmadı" : $"Kurulu: {inst.Name} {inst.Version}".Trim()));
    }

    private void InstallPc()
    {
        _ = Task.Run(async () =>
        {
            if (!await EnsureVerifiedAsync()) return;
            Application.Current.Dispatcher.Invoke(() =>
            {
                var ask = MessageBox.Show("EROAİ PC Asistanı kurulum programı başlatılacak." + (_asset!.Signed ? "" : "\n\nDosya dijital olarak imzalı değildir; Windows uyarı gösterebilir.") + "\n\nDevam edilsin mi?",
                    "EROAİ PC Asistanı", MessageBoxButton.YesNo, MessageBoxImage.Question);
                if (ask != MessageBoxResult.Yes) return;
                try
                {
                    Process.Start(new ProcessStartInfo("explorer.exe", $"\"{_asset.FullPath}\"") { UseShellExecute = true });
                    Append("Kurulum programı başlatıldı. Bittikten sonra DURUMU YENİLE'ye basın.");
                }
                catch (Exception ex) { Append("Başlatılamadı: " + ex.Message); }
            });
        });
    }

    private void LaunchPc()
    {
        var exe = FindInstalledExe();
        if (exe is null) { Append("Kurulu uygulama bulunamadı."); return; }
        try { Process.Start(new ProcessStartInfo("explorer.exe", $"\"{exe}\"") { UseShellExecute = true }); Append("Başlatıldı: " + exe); }
        catch (Exception ex) { Append("Başlatılamadı: " + ex.Message); }
    }

    private void ShowInFolder()
    {
        if (_asset is null) return;
        try { Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{_asset.FullPath}\"") { UseShellExecute = true }); } catch { }
    }
}
