using System.Management;
using EroDriverPro.Core;
using EroDriverPro.Models;

namespace EroDriverPro.Services;

/// <summary>
/// Yüklü sürücüleri gerçek Windows verisinden okur: Win32_PnPEntity (aygıt + hata kodu) ve
/// Win32_PnPSignedDriver (sürüm, tarih, imza). Yalnızca OKUR; hiçbir sürücüyü değiştirmez.
/// </summary>
public sealed class DriverService
{
    private sealed record Dev(string Id, string Name, string Class, string Maker, int Code);

    public Task<DriverScanData> ReadAsync(Action<double>? progress, CancellationToken ct)
        => Task.Run(() => Read(progress, ct), ct);

    public DriverScanData Read(Action<double>? progress, CancellationToken ct)
    {
        var devices = new List<Dev>();
        using (var s = new ManagementObjectSearcher("SELECT Name,DeviceID,PNPClass,Manufacturer,ConfigManagerErrorCode FROM Win32_PnPEntity"))
        {
            foreach (ManagementBaseObject o in s.Get())
            {
                ct.ThrowIfCancellationRequested();
                devices.Add(new Dev(
                    o["DeviceID"]?.ToString() ?? "",
                    o["Name"]?.ToString() ?? "Bilinmeyen aygıt",
                    o["PNPClass"]?.ToString() ?? "",
                    o["Manufacturer"]?.ToString() ?? "",
                    Convert.ToInt32(o["ConfigManagerErrorCode"] ?? 0)));
            }
        }
        progress?.Invoke(0.1);

        var byId = new Dictionary<string, Dev>(StringComparer.OrdinalIgnoreCase);
        foreach (var d in devices) byId[d.Id] = d;

        var drivers = new List<DriverInfo>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int n = Math.Max(1, devices.Count), i = 0;

        using (var s = new ManagementObjectSearcher(
            "SELECT DeviceName,DeviceClass,Manufacturer,DriverProviderName,DriverVersion,DriverDate,IsSigned,Signer,InfName,DeviceID FROM Win32_PnPSignedDriver"))
        {
            foreach (ManagementBaseObject o in s.Get())
            {
                ct.ThrowIfCancellationRequested();
                i++;
                var name = o["DeviceName"]?.ToString();
                var id = o["DeviceID"]?.ToString() ?? "";
                if (!string.IsNullOrWhiteSpace(name))
                {
                    byId.TryGetValue(id, out var dev);
                    var code = dev?.Code ?? 0;
                    drivers.Add(new DriverInfo(
                        name.Trim(),
                        o["DeviceClass"]?.ToString() ?? dev?.Class ?? "",
                        o["Manufacturer"]?.ToString() ?? dev?.Maker ?? "",
                        o["DriverProviderName"]?.ToString() ?? "",
                        o["DriverVersion"]?.ToString() ?? "",
                        ParseDate(o["DriverDate"]),
                        o["IsSigned"] is bool b && b,
                        o["Signer"]?.ToString() ?? "",
                        o["InfName"]?.ToString() ?? "",
                        id, StatusOf(code), code));
                    seen.Add(id);
                }
                progress?.Invoke(0.1 + 0.9 * Math.Min(1.0, (double)i / n));
            }
        }

        // Sürücü kaydı olmayan ama hata kodu bulunan aygıtlar (örn. kod 28: sürücü yüklü değil)
        foreach (var d in devices.Where(d => d.Code != 0 && !seen.Contains(d.Id)))
            drivers.Add(new DriverInfo(d.Name, d.Class, d.Maker, "", "", null, false, "", "", d.Id, StatusOf(d.Code), d.Code));

        var problems = devices
            .Where(d => d.Code != 0 && d.Code != 22)
            .Select(d => new DeviceProblem(d.Name, d.Code, d.Code == 28 ? ProblemKind.Missing : ProblemKind.Failed))
            .ToList();

        progress?.Invoke(1.0);
        return new DriverScanData(drivers.OrderBy(d => d.DeviceClass).ThenBy(d => d.DeviceName).ToList(), problems, devices.Count);
    }

    private static DriverStatus StatusOf(int code) => code switch
    {
        0 => DriverStatus.Ok,
        22 => DriverStatus.Disabled,
        28 => DriverStatus.Missing,
        _ => DriverStatus.Failed
    };

    private static DateTime? ParseDate(object? v)
    {
        try { var s = v?.ToString(); return string.IsNullOrEmpty(s) ? null : ManagementDateTimeConverter.ToDateTime(s); }
        catch { return null; }
    }
}
