using System.Collections.ObjectModel;
using System.Windows.Input;
using EroDriverPro.Core;
using EroDriverPro.Models;
using EroDriverPro.Services;

namespace EroDriverPro.ViewModels;

public sealed class ScanViewModel : ObservableObject
{
    private readonly ScanService _service;
    private readonly AppState _state;
    private CancellationTokenSource? _cts;

    private string _title = "Sistem Taraması Hazır";
    private string _subtitle = "Taramayı başlatmak için SİSTEMİ TARA düğmesine basın.";
    private double _progress; private bool _running;
    private string _itemsText = "0", _remainingText = "~ --:--:--", _rateText = "0 öğe/sn";
    private string _driverTotal = "—", _driverFailed = "—", _driverMissing = "—", _driverOk = "—";
    private string _userTemp = "—", _winTemp = "—", _wuCache = "—", _cleanTotal = "—", _cleanBadge = "Tarama: —";

    public ScanViewModel(ScanService service, AppState state, Action<string> navigate)
    {
        _service = service; _state = state;
        OpenDriversCommand = new RelayCommand(_ => navigate("drivers"));
        string[] icons = { "🖥", "🧩", "</>", "🧹", "🎮", "🛡" };
        for (int i = 0; i < ScanService.StageNames.Length; i++) Stages.Add(new StageItem(ScanService.StageNames[i], icons[i]));
        ToggleScanCommand = new RelayCommand(_ => { if (_running) _cts?.Cancel(); else _ = StartAsync(); });
    }

    public ObservableCollection<StageItem> Stages { get; } = new();
    public ICommand ToggleScanCommand { get; }
    public ICommand OpenDriversCommand { get; }

    public string Title { get => _title; private set => Set(ref _title, value); }
    public string Subtitle { get => _subtitle; private set => Set(ref _subtitle, value); }
    public double Progress { get => _progress; private set { if (Set(ref _progress, value)) { Raise(nameof(PercentText)); Raise(nameof(ProgressPercent)); } } }
    public double ProgressPercent => _progress * 100;
    public string PercentText => $"%{Math.Round(_progress * 100)}";
    public bool IsRunning { get => _running; private set { if (Set(ref _running, value)) Raise(nameof(ScanButtonText)); } }
    public string ScanButtonText => _running ? "TARAMAYI DURDUR" : "SİSTEMİ TARA";
    public string ItemsText { get => _itemsText; private set => Set(ref _itemsText, value); }
    public string RemainingText { get => _remainingText; private set => Set(ref _remainingText, value); }
    public string RateText { get => _rateText; private set => Set(ref _rateText, value); }
    public string DriverTotal { get => _driverTotal; private set => Set(ref _driverTotal, value); }
    public string DriverFailed { get => _driverFailed; private set => Set(ref _driverFailed, value); }
    public string DriverMissing { get => _driverMissing; private set => Set(ref _driverMissing, value); }
    public string DriverOk { get => _driverOk; private set => Set(ref _driverOk, value); }
    public string UserTemp { get => _userTemp; private set => Set(ref _userTemp, value); }
    public string WinTemp { get => _winTemp; private set => Set(ref _winTemp, value); }
    public string WuCache { get => _wuCache; private set => Set(ref _wuCache, value); }
    public string CleanTotal { get => _cleanTotal; private set => Set(ref _cleanTotal, value); }
    public string CleanBadge { get => _cleanBadge; private set => Set(ref _cleanBadge, value); }

    public async Task StartAsync()
    {
        if (_running) return;
        _cts = new CancellationTokenSource();
        IsRunning = true; Progress = 0;
        Title = "Sistem Taraması Devam Ediyor...";
        Subtitle = "Bilgisayarınız taranıyor. Sürücüler ve gereksiz dosyalar analiz ediliyor. Lütfen bekleyin...";
        foreach (var s in Stages) { s.State = ItemState.Pending; s.StatusText = "Bekleniyor..."; }

        var progress = new Progress<ScanProgress>(OnProgress);
        try
        {
            var result = await _service.RunAsync(progress, _cts.Token);
            _state.LastScan = result;
            _state.Drivers = result.Drivers;
            Title = "Sistem Taraması Tamamlandı";
            Subtitle = $"{result.TotalDevices} aygıt ve {result.ItemsScanned:N0} öğe {result.Duration.TotalSeconds:0.0} saniyede tarandı.";
            Progress = 1;
            Fill(result);
        }
        catch (OperationCanceledException)
        {
            Title = "Tarama Durduruldu";
            Subtitle = "Tarama kullanıcı tarafından iptal edildi. Hiçbir değişiklik yapılmadı.";
            foreach (var s in Stages.Where(s => s.State is ItemState.Running or ItemState.Pending)) { s.State = ItemState.Pending; s.StatusText = "İptal edildi"; }
        }
        catch (Exception ex)
        {
            Log.Error("Tarama hatası", ex);
            Title = "Tarama Başarısız";
            Subtitle = "Tarama sırasında hata oluştu. Ayrıntılar günlüğe yazıldı.";
        }
        finally { IsRunning = false; _cts.Dispose(); _cts = null; }
    }

    private void OnProgress(ScanProgress p)
    {
        var stage = Stages[p.Stage];
        stage.State = p.State;
        stage.StatusText = p.State switch
        {
            ItemState.Running => "Taranıyor...",
            ItemState.Done => "Tamamlandı",
            ItemState.Unavailable => "Yakında",
            _ => "Bekleniyor..."
        };
        Progress = p.Overall;
        ItemsText = p.Items.ToString("N0");
        RateText = $"{p.ItemsPerSecond:N0} öğe/sn";
        RemainingText = Fmt.Remaining(p.Remaining);
    }

    private void Fill(ScanResult r)
    {
        DriverTotal = $"Toplam: {r.TotalDevices}";
        DriverFailed = r.Failed.ToString();
        DriverMissing = r.Missing.ToString();
        DriverOk = r.Healthy.ToString();
        UserTemp = Fmt.Bytes(r.UserTempBytes);
        WinTemp = Fmt.Bytes(r.WindowsTempBytes);
        WuCache = Fmt.Bytes(r.UpdateCacheBytes);
        CleanTotal = $"Temizlenebilecek Toplam: {Fmt.Bytes(r.CleanableBytes)}";
        CleanBadge = "Tarama: %100";
    }
}
