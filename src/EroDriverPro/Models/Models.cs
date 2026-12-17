namespace EroDriverPro.Models;

public enum ItemState { Unknown, Pending, Running, Done, Warn, Unavailable }
public enum ProblemKind { Missing, Failed }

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
    long UserTempBytes, long WindowsTempBytes, long UpdateCacheBytes)
{
    public int Missing => Problems.Count(p => p.Kind == ProblemKind.Missing);
    public int Failed => Problems.Count(p => p.Kind == ProblemKind.Failed);
    public int Healthy => TotalDevices - Problems.Count;
    public double HealthPercent => TotalDevices == 0 ? 0 : 100.0 * Healthy / TotalDevices;
    public long CleanableBytes => UserTempBytes + WindowsTempBytes + UpdateCacheBytes;
}

public sealed record ScanProgress(int Stage, ItemState State, double Overall, long Items, double ItemsPerSecond, TimeSpan? Remaining);
