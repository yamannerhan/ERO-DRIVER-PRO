using EroDriverPro.Models;

namespace EroDriverPro.Services;

public sealed class AppState
{
    private HardwareSummary? _hardware;
    private LiveMetrics? _live;
    private ScanResult? _lastScan;
    private IReadOnlyList<DriverInfo>? _drivers;

    public event Action? Changed;

    public HardwareSummary? Hardware { get => _hardware; set { _hardware = value; Changed?.Invoke(); } }
    public LiveMetrics? Live { get => _live; set { _live = value; Changed?.Invoke(); } }
    public IReadOnlyList<DriverInfo>? Drivers { get => _drivers; set { _drivers = value; Changed?.Invoke(); } }
    public ScanResult? LastScan { get => _lastScan; set { _lastScan = value; Changed?.Invoke(); } }
}
