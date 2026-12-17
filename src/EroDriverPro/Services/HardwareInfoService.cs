using System.Diagnostics;
using System.Management;
using System.Runtime.InteropServices;
using EroDriverPro.Core;
using EroDriverPro.Models;
using Microsoft.Win32;

namespace EroDriverPro.Services;

/// <summary>Gerçek donanım bilgisini WMI / Windows API üzerinden okur. Hiçbir değer uydurulmaz.</summary>
public sealed class HardwareInfoService
{
    private PerformanceCounter? _cpu;

    [StructLayout(LayoutKind.Sequential)]
    private struct MEMORYSTATUSEX
    {
        public uint dwLength, dwMemoryLoad;
        public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile, ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX s);

    public HardwareSummary Read()
    {
        string os = "Windows", ver = "", cpu = "Bilinmiyor", gpu = "Bilinmiyor", ramType = "", diskModel = "";
        int cores = 0, threads = 0, ramSpeed = 0;
        long ram = 0;

        try
        {
            using var s = new ManagementObjectSearcher("SELECT Caption FROM Win32_OperatingSystem");
            foreach (ManagementObject o in s.Get()) { os = (o["Caption"]?.ToString() ?? "Windows").Replace("Microsoft ", "").Trim(); break; }
        }
        catch (Exception ex) { Log.Warn("İşletim sistemi okunamadı", ex); }

        try
        {
            using var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
            ver = k?.GetValue("DisplayVersion")?.ToString() ?? k?.GetValue("ReleaseId")?.ToString() ?? "";
        }
        catch (Exception ex) { Log.Warn("Windows sürümü okunamadı", ex); }

        try
        {
            using var s = new ManagementObjectSearcher("SELECT Name,NumberOfCores,NumberOfLogicalProcessors FROM Win32_Processor");
            bool first = true;
            foreach (ManagementObject o in s.Get())
            {
                if (first) { cpu = o["Name"]?.ToString()?.Trim() ?? cpu; first = false; }
                cores += Convert.ToInt32(o["NumberOfCores"] ?? 0);
                threads += Convert.ToInt32(o["NumberOfLogicalProcessors"] ?? 0);
            }
        }
        catch (Exception ex) { Log.Warn("İşlemci okunamadı", ex); }

        try
        {
            var gpus = new List<string>();
            using var s = new ManagementObjectSearcher("SELECT Name FROM Win32_VideoController");
            foreach (ManagementObject o in s.Get())
            {
                var n = o["Name"]?.ToString()?.Trim();
                if (!string.IsNullOrEmpty(n) && !n.Contains("Basic", StringComparison.OrdinalIgnoreCase) && !n.Contains("Remote", StringComparison.OrdinalIgnoreCase))
                    gpus.Add(n);
            }
            gpu = gpus.FirstOrDefault(g => g.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase) || g.Contains("Radeon RX", StringComparison.OrdinalIgnoreCase) || g.Contains("Arc", StringComparison.OrdinalIgnoreCase))
                  ?? gpus.FirstOrDefault() ?? gpu;
        }
        catch (Exception ex) { Log.Warn("Ekran kartı okunamadı", ex); }

        try
        {
            using var s = new ManagementObjectSearcher("SELECT Capacity,Speed,SMBIOSMemoryType FROM Win32_PhysicalMemory");
            foreach (ManagementObject o in s.Get())
            {
                ram += Convert.ToInt64(o["Capacity"] ?? 0);
                ramSpeed = Math.Max(ramSpeed, Convert.ToInt32(o["Speed"] ?? 0));
                ramType = Convert.ToInt32(o["SMBIOSMemoryType"] ?? 0) switch { 24 => "DDR3", 26 => "DDR4", 34 => "DDR5", _ => ramType };
            }
        }
        catch (Exception ex) { Log.Warn("RAM okunamadı", ex); }

        try
        {
            using var s = new ManagementObjectSearcher("SELECT Model FROM Win32_DiskDrive");
            foreach (ManagementObject o in s.Get()) { diskModel = o["Model"]?.ToString()?.Trim() ?? ""; break; }
        }
        catch (Exception ex) { Log.Warn("Disk okunamadı", ex); }

        var root = Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\";
        long total = 0, free = 0;
        try { var d = new DriveInfo(root); total = d.TotalSize; free = d.AvailableFreeSpace; }
        catch (Exception ex) { Log.Warn("Sürücü bilgisi okunamadı", ex); }

        return new HardwareSummary(os, ver, Environment.Is64BitOperatingSystem ? "64-bit" : "32-bit",
            cpu, cores, threads, gpu, ram, ramType, ramSpeed, diskModel, root.TrimEnd('\\'), total, free);
    }

    public LiveMetrics ReadLive()
    {
        double cpu = 0;
        try { _cpu ??= new PerformanceCounter("Processor", "% Processor Time", "_Total"); cpu = _cpu.NextValue(); }
        catch { /* sayaç yoksa 0 gösterilir */ }

        double ramPct = 0; long ramUsed = 0;
        var m = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        if (GlobalMemoryStatusEx(ref m)) { ramPct = m.dwMemoryLoad; ramUsed = (long)(m.ullTotalPhys - m.ullAvailPhys); }

        double diskPct = 0; long diskUsed = 0;
        try
        {
            var d = new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\");
            diskUsed = d.TotalSize - d.AvailableFreeSpace;
            diskPct = 100.0 * diskUsed / d.TotalSize;
        }
        catch { }
        return new LiveMetrics(Math.Round(cpu), ramPct, ramUsed, Math.Round(diskPct), diskUsed);
    }
}
