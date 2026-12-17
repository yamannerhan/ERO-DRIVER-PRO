using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Win32;

namespace EroDriverPro.Services;

public sealed record EroAiAsset(string File, string Sha256, long Size, bool Signed, string? Package, string? AppName,
    string? VersionName, int VersionCode, int MinSdk, int TargetSdk, IReadOnlyList<string> Permissions)
{
    public string FullPath => Path.Combine(EroAiService.Dir, File);
}

public sealed record PcInstall(string Name, string Version, string? ExePath);

public static class EroAiService
{
    public static string Dir => Path.Combine(AppContext.BaseDirectory, "eroai");

    public static (EroAiAsset? Apk, EroAiAsset? Pc) LoadManifest(string? dir = null)
    {
        var path = Path.Combine(dir ?? Dir, "manifest.json");
        if (!System.IO.File.Exists(path)) return (null, null);
        using var doc = JsonDocument.Parse(System.IO.File.ReadAllText(path));
        return (Read(doc.RootElement, "apk"), Read(doc.RootElement, "pc"));
    }

    private static EroAiAsset? Read(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var e)) return null;
        string S(string k) => e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
        int I(string k) => e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt32() : 0;
        var perms = new List<string>();
        if (e.TryGetProperty("permissions", out var p) && p.ValueKind == JsonValueKind.Array) foreach (var x in p.EnumerateArray()) perms.Add(x.GetString() ?? "");
        return new EroAiAsset(S("file"), S("sha256"), e.TryGetProperty("size", out var sz) ? sz.GetInt64() : 0,
            e.TryGetProperty("signed", out var sg) && sg.ValueKind == JsonValueKind.True,
            S("package"), S("appName"), S("versionName"), I("versionCode"), I("minSdk"), I("targetSdk"), perms);
    }

    public static async Task<string> Sha256Async(string path, CancellationToken ct = default)
    {
        await using var fs = System.IO.File.OpenRead(path);
        return Convert.ToHexString(await SHA256.HashDataAsync(fs, ct));
    }

    /// <summary>Dosyanın SHA-256 değerini manifest ile karşılaştırır (paketlendiğinden beri değişmemiş mi).</summary>
    public static async Task<bool> VerifyAsync(EroAiAsset a)
        => System.IO.File.Exists(a.FullPath) && string.Equals(await Sha256Async(a.FullPath), a.Sha256, StringComparison.OrdinalIgnoreCase);

    public static string? FindAdb()
    {
        var dirs = new List<string>();
        dirs.AddRange((Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries));
        foreach (var env in new[] { "ANDROID_HOME", "ANDROID_SDK_ROOT" })
        {
            var v = Environment.GetEnvironmentVariable(env);
            if (!string.IsNullOrEmpty(v)) dirs.Add(Path.Combine(v, "platform-tools"));
        }
        dirs.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Android", "Sdk", "platform-tools"));
        foreach (var d in dirs)
        {
            try { var p = Path.Combine(d.Trim('"'), "adb.exe"); if (System.IO.File.Exists(p)) return p; } catch { }
        }
        return null;
    }

    public static async Task<(int Code, string Output)> RunAsync(string exe, string args, CancellationToken ct)
    {
        var psi = new ProcessStartInfo(exe, args) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
        using var p = Process.Start(psi) ?? throw new InvalidOperationException("Başlatılamadı: " + exe);
        var o = p.StandardOutput.ReadToEndAsync(); var e = p.StandardError.ReadToEndAsync();
        await p.WaitForExitAsync(ct);
        return (p.ExitCode, (await o + await e).Trim());
    }

    /// <summary>Kayıt defterindeki kaldırma girdilerinden EROAI PC Asistanı'nı arar.</summary>
    public static PcInstall? FindInstalledPc()
    {
        foreach (var (hive, view) in new[] { (RegistryHive.LocalMachine, RegistryView.Registry64), (RegistryHive.LocalMachine, RegistryView.Registry32), (RegistryHive.CurrentUser, RegistryView.Default) })
        {
            try
            {
                using var root = RegistryKey.OpenBaseKey(hive, view);
                using var key = root.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall");
                if (key is null) continue;
                foreach (var sub in key.GetSubKeyNames())
                {
                    using var k = key.OpenSubKey(sub);
                    var name = k?.GetValue("DisplayName") as string;
                    if (name is null || !name.Contains("EROA", StringComparison.OrdinalIgnoreCase)) continue;
                    var icon = (k!.GetValue("DisplayIcon") as string)?.Split(',')[0].Trim('"');
                    var loc = k.GetValue("InstallLocation") as string;
                    string? exe = !string.IsNullOrEmpty(icon) && System.IO.File.Exists(icon) && icon.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? icon : null;
                    if (exe is null && !string.IsNullOrEmpty(loc) && Directory.Exists(loc))
                        exe = Directory.EnumerateFiles(loc, "*.exe").FirstOrDefault(f => !Path.GetFileName(f).Contains("unins", StringComparison.OrdinalIgnoreCase));
                    return new PcInstall(name, k.GetValue("DisplayVersion") as string ?? "", exe);
                }
            }
            catch { }
        }
        return null;
    }
}
