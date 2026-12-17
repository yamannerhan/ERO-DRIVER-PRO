using System.Collections.ObjectModel;
using System.Windows.Input;
using System.Windows.Threading;
using EroDriverPro.Core;
using EroDriverPro.Licensing;
using EroDriverPro.Models;
using EroDriverPro.Services;

namespace EroDriverPro.ViewModels;

public sealed class MainViewModel : ObservableObject
{
    private readonly AppState _state = new();
    private readonly HardwareInfoService _hardware = new();
    private readonly Dictionary<string, object> _pages = new();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(2) };
    private bool _ticking, _syncing;
    private object? _currentPage;
    private string _os = "Windows", _osSub = "", _cpu = "İşlemci", _cpuSub = "", _gpu = "Ekran Kartı", _gpuSub = "";
    private string _statusText = "Sistem Hazır", _cpuStatus = "CPU: —", _ramStatus = "RAM: —", _diskStatus = "Disk: —", _issueStatus = "Tarama yapılmadı";

    // Lisans altyapısı yüklenir ama arayüzde hiçbir yerde gösterilmez.
    public IEntitlementService Entitlements { get; } = new EntitlementService();

    public MainViewModel()
    {
        var driverService = new DriverService();
        var scanVm = new ScanViewModel(new ScanService(_hardware, driverService), _state, Navigate);
        DriverVm = new DriverCenterViewModel(_state, driverService);
        var dashboard = new DashboardViewModel(_state, StartScan, Navigate);
        _pages["dashboard"] = dashboard;
        _pages["scan"] = scanVm;
        _pages["drivers"] = DriverVm;
        _pages["dll"] = new DllCenterViewModel();
        _pages["eroai-apk"] = new EroAiViewModel(true);
        _pages["eroai-pc"] = new EroAiViewModel(false);
        _pages["cleanup"] = new TabbedPageViewModel("PC Bakımı — ERO PC CARE PRO", "🧹", "Sağlık, temizlik, disk analizi, başlangıç, onarım ve güvenli optimizasyon. Her yıkıcı işlem önizleme ve onay ister.",
            new HealthSection(), new CleanerSection(), new AnalyzerSection(), new StartupSection(), new RepairSection(), new OptimizationSection(), new HistorySection("BAKIM GEÇMİŞİ"));
        _pages["backup"] = new TabbedPageViewModel("Yedekleme — ERO BACKUP & RESTORE PRO", "💾", "restic ile şifreli, artımlı ve sürümlü dosya yedeği; sürücü, kayıt defteri ve sistem geri yükleme noktası. Başarı iletileri doğrulanmış işlemlere karşılık gelir.",
            new BackupDashboardSection(), new FileBackupSection(), new DriverBackupSection(), new RegistryBackupSection(), new SystemRestoreSection(), new ScheduleSection(), new HistorySection("YEDEK GEÇMİŞİ", "Yedekleme"), new RestoreCenterSection());
        ScanVm = scanVm;

        (string key, string title, string icon, string phase, string desc)[] defs =
        {
            ("drivers", "Sürücü Merkezi", "🧩", "Aşama 2", "Yüklü sürücü listesi çalışıyor; güncelleme/yedekleme/geri alma sonraki aşamada."),
            ("downloads", "İndirme Merkezi", "⬇", "Aşama 2", "Duraklat/devam et, yeniden dene, SHA-256 ve dijital imza doğrulamalı indirme yöneticisi."),
            ("dll", "DLL Merkezi", "</>", "Aşama 3", "Dependencies ile bağımlılık analizi; DISM/SFC ve resmî VC++ paketleriyle güvenli onarım."),
            ("cleanup", "PC Bakımı", "🧹", "Aşama 4", "Önizlemeli ve onaylı temizlik, başlangıç yönetimi, depolama analizi."),
            ("game", "Oyun Modu", "🎮", "Aşama 5", "Oyun başına geri alınabilir profiller; güç planı, Oyun Modu, süreç önceliği."),
            ("record", "Kayıt Merkezi", "🎥", "Aşama 6", "OBS Studio entegrasyonu; NVENC / AMF / Quick Sync algılama ve kayıt profilleri."),
            ("software", "Yazılım Merkezi", "📦", "Aşama 7", "winget tabanlı Türkçe yazılım kataloğu ve sıralı kurulum."),
            ("eroai-apk", "EROAI APK", "🤖", "Aşama 7", "Yapılandırılabilir resmî kaynaktan APK indirme ve doğrulama."),
            ("eroai-pc", "EROAI PC Asistanı", "🖥", "Aşama 7", "Resmî Windows sürümünü indirme, kurma ve başlatma."),
            ("backup", "Yedekleme", "💾", "Aşama 2", "Sürücü yedekleri ve geri yükleme noktaları."),
            ("settings", "Ayarlar", "⚙", "Aşama 8", "Uygulama tercihleri."),
        };
        NavItems.Add(new NavItem("dashboard", "Genel Bakış", "🏠"));
        foreach (var d in defs)
        {
            NavItems.Add(new NavItem(d.key, d.title, d.icon));
            if (d.key is not ("drivers" or "dll" or "eroai-apk" or "eroai-pc" or "cleanup" or "backup")) _pages[d.key] = new PlaceholderViewModel(d.title, d.icon, d.phase, d.desc);
        }
        foreach (var n in NavItems) n.OnSelected = Navigate;
        NavigateCommand = new RelayCommand(k => Navigate((string)k!));
        NavItems[0].IsSelected = true;

        _state.Changed += () => System.Windows.Application.Current.Dispatcher.Invoke(UpdateStatus);
        _timer.Tick += async (_, _) => await TickAsync();
    }

    public ScanViewModel ScanVm { get; }
    public DriverCenterViewModel DriverVm { get; }
    public ObservableCollection<NavItem> NavItems { get; } = new();
    public ICommand NavigateCommand { get; }

    public object? CurrentPage { get => _currentPage; private set => Set(ref _currentPage, value); }
    public string OsText { get => _os; private set => Set(ref _os, value); }
    public string OsSub { get => _osSub; private set => Set(ref _osSub, value); }
    public string CpuText { get => _cpu; private set => Set(ref _cpu, value); }
    public string CpuSub { get => _cpuSub; private set => Set(ref _cpuSub, value); }
    public string GpuText { get => _gpu; private set => Set(ref _gpu, value); }
    public string GpuSub { get => _gpuSub; private set => Set(ref _gpuSub, value); }
    public string StatusText { get => _statusText; private set => Set(ref _statusText, value); }
    public string CpuStatus { get => _cpuStatus; private set => Set(ref _cpuStatus, value); }
    public string RamStatus { get => _ramStatus; private set => Set(ref _ramStatus, value); }
    public string DiskStatus { get => _diskStatus; private set => Set(ref _diskStatus, value); }
    public string IssueStatus { get => _issueStatus; private set => Set(ref _issueStatus, value); }

    public async Task InitializeAsync()
    {
        var hw = await Task.Run(_hardware.Read);
        OsText = hw.OsName; OsSub = $"{hw.OsVersion} ({hw.Architecture})";
        CpuText = hw.CpuName; CpuSub = $"{hw.Cores} Çekirdek / {hw.Threads} İzlek";
        GpuText = hw.GpuName; GpuSub = "Grafik işlemci";
        _state.Hardware = hw;
        await TickAsync();
        _timer.Start();
        var open = Environment.GetCommandLineArgs().FirstOrDefault(a => a.StartsWith("--open=", StringComparison.OrdinalIgnoreCase))?[7..];
        if (open == "scan") StartScan(); else if (open is not null) Navigate(open);
    }

    private async Task TickAsync()
    {
        if (_ticking) return;
        _ticking = true;
        try { _state.Live = await Task.Run(_hardware.ReadLive); }
        finally { _ticking = false; }
    }

    private void UpdateStatus()
    {
        var l = _state.Live; var hw = _state.Hardware; var s = _state.LastScan;
        if (l is not null && hw is not null)
        {
            CpuStatus = $"CPU: %{l.CpuPercent:0}";
            RamStatus = $"RAM: {Fmt.Bytes(l.RamUsedBytes)} / {Fmt.Bytes(hw.RamBytes)} (%{l.RamPercent:0})";
            DiskStatus = $"Disk ({hw.SystemDrive}): {Fmt.Bytes(l.DiskUsedBytes)} / {Fmt.Bytes(hw.DiskTotal)} (%{l.DiskPercent:0})";
        }
        if (s is not null) IssueStatus = s.Problems.Count == 0 ? "Sorun tespit edilmedi" : $"Tespit Edilen: {s.Problems.Count} Sorun";
        StatusText = ScanVm.IsRunning ? "Tarama Devam Ediyor..." : "Sistem Hazır";
    }

    private void Navigate(string key)
    {
        if (_syncing || !_pages.TryGetValue(key, out var page)) return;
        _syncing = true;
        try
        {
            CurrentPage = page;
            if (key == "drivers") _ = DriverVm.EnsureLoadedAsync();
            var navKey = key == "scan" ? "dashboard" : key; // tarama ekranında Genel Bakış vurgulu kalır
            foreach (var n in NavItems) n.IsSelected = n.Key == navKey;
        }
        finally { _syncing = false; }
    }

    private void StartScan()
    {
        Navigate("scan");
        StatusText = "Tarama Devam Ediyor...";
        _ = RunScanAsync();
    }

    private async Task RunScanAsync()
    {
        await ScanVm.StartAsync();
        UpdateStatus();
    }
}
