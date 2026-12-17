namespace EroDriverPro.Models;

public enum ItemState { Unknown, Pending, Running, Done, Warn, Unavailable }
public enum ProblemKind { Missing, Failed }
public enum DriverStatus { Ok, Disabled, Missing, Failed }

public sealed record DriverInfo(
    string DeviceName, string DeviceClass, string Manufacturer, string Provider,
    string Version, DateTime? Date, bool IsSigned, string Signer, string InfName,
    string DeviceId, DriverStatus Status, int ErrorCode)
{
    public bool IsMicrosoft =>
        Manufacturer.Contains("Microsoft", StringComparison.OrdinalIgnoreCase) ||
        Provider.Contains("Microsoft", StringComparison.OrdinalIgnoreCase);

    public string StatusText => Status switch
    {
        DriverStatus.Ok => "Sorunsuz",
        DriverStatus.Disabled => "Devre dışı",
        DriverStatus.Missing => "Sürücü yok",
        _ => $"Hatalı (kod {ErrorCode})"
    };

    public string SignedText => string.IsNullOrEmpty(Version) ? "—" : IsSigned ? "İmzalı" : "İmzasız";
    public string DateText => Date is null ? "—" : Date.Value.ToString("dd.MM.yyyy");
    public string MakerText => string.IsNullOrWhiteSpace(Provider) ? Manufacturer : Provider;
}

public sealed record DriverScanData(IReadOnlyList<DriverInfo> Drivers, IReadOnlyList<DeviceProblem> Problems, int TotalDevices);

public sealed record HardwareSummary(
    string OsName, string OsVersion, string Architecture,
    string CpuName, int Cores, int Threads,
    string GpuName,
    long RamBytes, string RamType, int RamSpeedMhz,
    string DiskModel, string SystemDrive, long DiskTotal, long DiskFree);

public sealed record LiveMetrics(double CpuPercent, double RamPercent, long RamUsedBytes, double DiskPercent, long DiskUsedBytes);

public sealed record DeviceProblem(string Name, int ErrorCode, ProblemKind Kind);

public sealed record ScanResult(
    DateTime Timestamp, TimeSpan Duration, long ItemsScanned,
    int TotalDevices, IReadOnlyList<DeviceProblem> Problems,
    long UserTempBytes, long WindowsTempBytes, long UpdateCacheBytes,
    IReadOnlyList<DriverInfo>? Drivers = null)
{
    public int Missing => Problems.Count(p => p.Kind == ProblemKind.Missing);
    public int Failed => Problems.Count(p => p.Kind == ProblemKind.Failed);
    public int Healthy => TotalDevices - Problems.Count;
    public double HealthPercent => TotalDevices == 0 ? 0 : 100.0 * Healthy / TotalDevices;
    public long CleanableBytes => UserTempBytes + WindowsTempBytes + UpdateCacheBytes;
}

public sealed record ScanProgress(int Stage, ItemState State, double Overall, long Items, double ItemsPerSecond, TimeSpan? Remaining);

// ---------------- DLL Merkezi ----------------
public enum DllCategory { MissingDll, BrokenDependency, ArchMismatch, RuntimeMissing, SystemFileError, Healthy }
public enum Severity { Info, Low, Medium, High }

public sealed record DllFinding(string FileName, string FullPath, DllCategory Category, Severity Severity,
    string Detail, string Recommendation, string AffectedApp)
{
    public string CategoryText => Category switch
    {
        DllCategory.MissingDll => "Eksik DLL",
        DllCategory.BrokenDependency => "Bozuk bağımlılık",
        DllCategory.ArchMismatch => "Mimari uyumsuzluğu",
        DllCategory.RuntimeMissing => "Runtime eksikliği",
        DllCategory.SystemFileError => "Windows sistem dosyası hatası",
        _ => "Sorunsuz"
    };
    public string SeverityText => Severity switch
    {
        Severity.High => "Yüksek", Severity.Medium => "Orta", Severity.Low => "Düşük", _ => "Bilgi"
    };
}

public sealed record DllProgress(int Done, int Total, string Current);
public sealed record DepModule(string Name, string Strategy, string Path);
public sealed record DllScanSummary(int FilesScanned, int Problems, int Healthy, TimeSpan Duration,
    IReadOnlyList<DllFinding> Findings, IReadOnlyList<string> Errors, bool Capped);

public enum PeMachine { Unknown, X86, X64, Arm64, Other }
public sealed record PeInfo(PeMachine Machine, bool IsDll)
{
    public string MachineText => Machine switch { PeMachine.X86 => "x86 (32-bit)", PeMachine.X64 => "x64 (64-bit)", PeMachine.Arm64 => "ARM64", _ => "bilinmiyor" };
}

public sealed record RuntimeFamily(string Name, string Arch, bool Recommended, bool Installed, string Version, string? DownloadUrl);
