using System.Diagnostics;
using System.Globalization;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;

namespace EroDriverPro.Services;

/// <summary>DISM ve SFC'yi çalıştırır; gerçek çıktıyı satır satır ve gerçek yüzdeyi iletir. Hiçbir ilerleme uydurulmaz.</summary>
public sealed class SystemRepairService
{
    private static readonly Regex Percent = new(@"%\s*(\d{1,3}(?:[.,]\d+)?)|(\d{1,3}(?:[.,]\d+)?)\s*%", RegexOptions.Compiled);

    public static bool IsElevated()
    {
        using var id = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
    }

    public static string DismPath => Path.Combine(Environment.SystemDirectory, "dism.exe");
    public static string SfcPath => Path.Combine(Environment.SystemDirectory, "sfc.exe");

    public async Task<int> RunAsync(string exe, string args, bool utf16, Action<string> onLine, Action<double> onPercent, CancellationToken ct)
    {
        Encoding enc;
        if (utf16) enc = Encoding.Unicode;
        else
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            try { enc = Encoding.GetEncoding(CultureInfo.CurrentCulture.TextInfo.OEMCodePage); } catch { enc = Encoding.UTF8; }
        }
        var psi = new ProcessStartInfo(exe, args)
        {
            RedirectStandardOutput = true, RedirectStandardError = true,
            UseShellExecute = false, CreateNoWindow = true, StandardOutputEncoding = enc
        };
        using var p = Process.Start(psi) ?? throw new InvalidOperationException("Komut başlatılamadı: " + exe);
        using var reg = ct.Register(() => { try { p.Kill(true); } catch { } });
        _ = p.StandardError.ReadToEndAsync();

        var sb = new StringBuilder();
        var buf = new char[512];
        void Flush()
        {
            if (sb.Length == 0) return;
            var line = sb.ToString().Trim(); sb.Clear();
            if (line.Length == 0) return;
            onLine(line);
            var m = Percent.Match(line);
            if (m.Success)
            {
                var s = (m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value).Replace(',', '.');
                if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && v is >= 0 and <= 100) onPercent(v / 100);
            }
        }
        int n;
        while ((n = await p.StandardOutput.ReadAsync(buf.AsMemory(), CancellationToken.None)) > 0)
            for (int i = 0; i < n; i++)
            {
                if (buf[i] is '\r' or '\n') Flush(); else sb.Append(buf[i]);
            }
        Flush();
        await p.WaitForExitAsync(CancellationToken.None);
        ct.ThrowIfCancellationRequested();
        return p.ExitCode;
    }

    public static string DescribeDism(int code) => code switch
    {
        0 => "DISM başarıyla tamamlandı.",
        3010 => "DISM tamamlandı; değişikliklerin geçerli olması için yeniden başlatma gerekiyor.",
        740 => "DISM yönetici yetkisi gerektirir.",
        _ => $"DISM hata koduyla bitti: {code} (0x{code:X}). Ayrıntı: %windir%\\Logs\\DISM\\dism.log"
    };

    public static string DescribeSfc(int code) => code switch
    {
        0 => "SFC tamamlandı. Sonucu yukarıdaki gerçek çıktıdan okuyun (bütünlük ihlali bulundu mu / onarıldı mı).",
        _ => $"SFC çıkış kodu: {code}. Ayrıntı: %windir%\\Logs\\CBS\\CBS.log"
    };
}
