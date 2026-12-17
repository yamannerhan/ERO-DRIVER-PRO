using System.Collections.ObjectModel;
using System.Windows.Input;
using EroDriverPro.Core;
using EroDriverPro.Models;
using EroDriverPro.Services;

namespace EroDriverPro.ViewModels;

public sealed class DashboardViewModel : ObservableObject
{
    private readonly AppState _state;
    private string _healthText = "—", _healthLabel = "Tarama bekleniyor", _ringTitle = "Sistem Taraması", _ringSub = "Hazır";
    private string _driverLine1 = "Toplam: —", _driverLine2 = "", _driverBadge = "Taranmadı";
    private string _cleanLine1 = "Gereksiz Dosya: —", _cleanLine2 = "";

    public DashboardViewModel(AppState state, Action scan, Action<string> navigate)
    {
        _state = state;
        ScanCommand = new RelayCommand(_ => scan());
        NavigateCommand = new RelayCommand(k => navigate((string)k!));
        Hardware = new[] { Cpu, Gpu, Ram, Disk };
        _state.Changed += () => System.Windows.Application.Current.Dispatcher.Invoke(Refresh);
        Refresh();
    }

    public ICommand ScanCommand { get; }
    public ICommand NavigateCommand { get; }
    public ObservableCollection<CheckItem> Checks { get; } = new()
    {
        new("Sürücüler sorunsuz", ItemState.Unknown), new("Gereksiz dosya düzeyi", ItemState.Unknown),
        new("DLL analizi (Aşama 3)", ItemState.Unavailable), new("Donanım okundu", ItemState.Unknown)
    };

    public HwRow Cpu { get; } = new("İşlemci", "🧠");
    public HwRow Gpu { get; } = new("Ekran Kartı", "🖥");
    public HwRow Ram { get; } = new("RAM", "▤");
    public HwRow Disk { get; } = new("Depolama", "💾");
    public IReadOnlyList<HwRow> Hardware { get; }

    public string HealthText { get => _healthText; private set => Set(ref _healthText, value); }
    public string HealthLabel { get => _healthLabel; private set => Set(ref _healthLabel, value); }
    public string RingTitle { get => _ringTitle; private set => Set(ref _ringTitle, value); }
    public string RingSub { get => _ringSub; private set => Set(ref _ringSub, value); }
    public string DriverLine1 { get => _driverLine1; private set => Set(ref _driverLine1, value); }
    public string DriverLine2 { get => _driverLine2; private set => Set(ref _driverLine2, value); }
    public string DriverBadge { get => _driverBadge; private set => Set(ref _driverBadge, value); }
    public string CleanLine1 { get => _cleanLine1; private set => Set(ref _cleanLine1, value); }
    public string CleanLine2 { get => _cleanLine2; private set => Set(ref _cleanLine2, value); }

    private void Refresh()
    {
        var hw = _state.Hardware; var live = _state.Live; var scan = _state.LastScan;
        Checks[3].State = hw is null ? ItemState.Unknown : ItemState.Done;

        if (hw is not null)
        {
            Cpu.Detail = hw.CpuName; Cpu.Detail2 = $"{hw.Cores} Çekirdek / {hw.Threads} İzlek";
            Gpu.Detail = hw.GpuName; Gpu.Detail2 = "";
            Ram.Detail = $"{hw.RamBytes / 1024d / 1024 / 1024:0.#} GB {hw.RamType} {(hw.RamSpeedMhz > 0 ? $"({hw.RamSpeedMhz} MHz)" : "")}".Trim();
            Disk.Detail = string.IsNullOrEmpty(hw.DiskModel) ? hw.SystemDrive : hw.DiskModel;
            Disk.Detail2 = $"{Fmt.Bytes(hw.DiskFree)} boş / {Fmt.Bytes(hw.DiskTotal)}";
        }
        if (live is not null)
        {
            Cpu.Percent = live.CpuPercent; Cpu.PercentText = $"%{live.CpuPercent:0}";
            Ram.Percent = live.RamPercent; Ram.PercentText = $"%{live.RamPercent:0}";
            Disk.Percent = live.DiskPercent; Disk.PercentText = $"%{live.DiskPercent:0}";
            // GPU kullanımı için PDH "GPU Engine" sayaçları Aşama 2'de eklenecek; uydurma değer gösterilmez.
        }

        if (scan is null) return;
        HealthText = $"%{Math.Round(scan.HealthPercent)}";
        HealthLabel = scan.HealthPercent >= 98 ? "Mükemmel" : scan.HealthPercent >= 90 ? "İyi" : scan.HealthPercent >= 75 ? "Dikkat" : "Kritik";
        RingTitle = "Son Tarama"; RingSub = scan.Timestamp.ToString("dd.MM.yyyy HH:mm");
        Checks[0].State = scan.Problems.Count == 0 ? ItemState.Done : ItemState.Warn;
        Checks[0].Text = scan.Problems.Count == 0 ? "Sürücüler sorunsuz" : $"{scan.Problems.Count} aygıtta sürücü sorunu";
        Checks[1].State = scan.CleanableBytes < 1L << 30 ? ItemState.Done : ItemState.Warn;
        Checks[1].Text = $"Temizlenebilir dosya: {Fmt.Bytes(scan.CleanableBytes)}";
        DriverBadge = scan.Problems.Count == 0 ? "Sorunsuz" : "Sorunlar var";
        DriverLine1 = $"Toplam: {scan.TotalDevices}  |  Sorunsuz: {scan.Healthy}";
        DriverLine2 = $"Eksik: {scan.Missing}  |  Hatalı: {scan.Failed}";
        CleanLine1 = $"Gereksiz Dosya: {Fmt.Bytes(scan.CleanableBytes)}";
        CleanLine2 = "Silme için önizleme (Aşama 4)";
    }
}
