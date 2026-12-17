using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace EroDriverPro.Core;

/// <summary>Harici araçları çalıştırır; çıktıyı satır satır (\r ve \n ayırıcı) iletir. Parolalar ortam değişkeniyle verilir, günlüğe yazılmaz.</summary>
public static class ProcessRunner
{
    public static Encoding Oem()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        try { return Encoding.GetEncoding(CultureInfo.CurrentCulture.TextInfo.OEMCodePage); } catch { return Encoding.UTF8; }
    }

    public static async Task<int> RunAsync(string exe, IEnumerable<string> args, Action<string>? onLine, CancellationToken ct,
        IDictionary<string, string>? env = null, Encoding? encoding = null, string? workDir = null)
    {
        var enc = encoding ?? Oem();
        var psi = new ProcessStartInfo(exe)
        {
            RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true,
            StandardOutputEncoding = enc, StandardErrorEncoding = enc
        };
        if (workDir is not null) psi.WorkingDirectory = workDir;
        foreach (var a in args) psi.ArgumentList.Add(a);
        if (env is not null) foreach (var kv in env) psi.Environment[kv.Key] = kv.Value;

        using var p = Process.Start(psi) ?? throw new InvalidOperationException("Başlatılamadı: " + exe);
        using var reg = ct.Register(() => { try { p.Kill(true); } catch { } });
        await Task.WhenAll(Pump(p.StandardOutput, onLine), Pump(p.StandardError, onLine));
        await p.WaitForExitAsync(CancellationToken.None);
        ct.ThrowIfCancellationRequested();
        return p.ExitCode;
    }

    private static async Task Pump(StreamReader r, Action<string>? cb)
    {
        var sb = new StringBuilder();
        var buf = new char[1024];
        void Flush()
        {
            if (sb.Length == 0) return;
            var line = sb.ToString(); sb.Clear();
            if (line.Trim().Length > 0) cb?.Invoke(line.TrimEnd());
        }
        int n;
        while ((n = await r.ReadAsync(buf.AsMemory(), CancellationToken.None)) > 0)
            for (int i = 0; i < n; i++) { if (buf[i] is '\r' or '\n') Flush(); else sb.Append(buf[i]); }
        Flush();
    }
}
