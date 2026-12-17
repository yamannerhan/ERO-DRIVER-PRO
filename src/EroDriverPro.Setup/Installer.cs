using System.Diagnostics;
using System.IO.Compression;
using System.Reflection;
using Microsoft.Win32;

namespace EroDriverPro.Setup;

public sealed record InstallOptions(string Dir, bool DesktopShortcut, bool StartMenuShortcut);

/// <summary>Gerçek kurulum mantığı. İlerleme, diske yazılan bayt oranından hesaplanır.</summary>
public static class Installer
{
    public const string AppName = "ERO DRIVER PRO";
    public const string ExeName = "EroDriverPro.exe";
    public const string UninstallerName = "EroDriverPro-Kaldir.exe";
    private const string UninstKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\ERO DRIVER PRO";

    public static string Version => Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "2.0.0";
    public static string DefaultDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), AppName);

    private static string StartMenuDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), AppName);
    private static string DesktopLink => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory), AppName + ".lnk");

    public static string? FindExisting()
    {
        try
        {
            using var k = Registry.LocalMachine.OpenSubKey(UninstKey);
            var dir = k?.GetValue("InstallLocation") as string;
            return !string.IsNullOrWhiteSpace(dir) && File.Exists(Path.Combine(dir, ExeName)) ? dir : null;
        }
        catch { return null; }
    }

    public static Task InstallAsync(InstallOptions o, IProgress<(double Fraction, string Text)> progress, CancellationToken ct)
        => Task.Run(() => Install(o, progress, ct), ct);

    public static Task UninstallAsync(IProgress<(double Fraction, string Text)> progress)
        => Task.Run(() => Uninstall(progress));

    private static void Install(InstallOptions o, IProgress<(double, string)> progress, CancellationToken ct)
    {
        var dir = Path.GetFullPath(o.Dir);
        if (Path.GetPathRoot(dir)?.TrimEnd('\\').Equals(dir.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase) == true)
            throw new InvalidOperationException("Kurulum klasörü bir sürücü kökü olamaz.");

        StopRunning(dir);
        progress.Report((0, "Hazırlanıyor..."));

        using var res = Assembly.GetExecutingAssembly().GetManifestResourceStream("payload.zip")
                        ?? throw new InvalidOperationException("Kurulum paketi bulunamadı. Setup dosyası bozuk olabilir.");
        using var zip = new ZipArchive(res, ZipArchiveMode.Read);
        long total = Math.Max(1, zip.Entries.Sum(e => e.Length));
        Directory.CreateDirectory(dir);
        var root = dir.TrimEnd('\\') + "\\";

        long done = 0, lastTick = 0;
        var buf = new byte[81920];
        foreach (var e in zip.Entries)
        {
            ct.ThrowIfCancellationRequested();
            var name = e.FullName.Replace('\\', '/');
            var target = Path.GetFullPath(Path.Combine(dir, name));
            if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Paket geçersiz bir dosya yolu içeriyor.");
            if (name.EndsWith('/') || e.Name.Length == 0) { Directory.CreateDirectory(target); continue; }

            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            using var src = e.Open();
            using var dst = File.Create(target);
            int n;
            while ((n = src.Read(buf, 0, buf.Length)) > 0)
            {
                dst.Write(buf, 0, n);
                done += n;
                if (Environment.TickCount64 - lastTick > 40)
                {
                    lastTick = Environment.TickCount64;
                    progress.Report((Math.Min(0.95, 0.95 * done / total), e.Name));
                }
            }
        }

        progress.Report((0.96, "Kaldırıcı ekleniyor..."));
        var self = Environment.ProcessPath!;
        File.Copy(self, Path.Combine(dir, UninstallerName), overwrite: true);

        progress.Report((0.98, "Kısayollar oluşturuluyor..."));
        var exe = Path.Combine(dir, ExeName);
        if (o.StartMenuShortcut) CreateShortcut(Path.Combine(StartMenuDir, AppName + ".lnk"), exe, dir);
        if (o.DesktopShortcut) CreateShortcut(DesktopLink, exe, dir);

        progress.Report((0.99, "Windows'a kaydediliyor..."));
        using (var k = Registry.LocalMachine.CreateSubKey(UninstKey))
        {
            k.SetValue("DisplayName", AppName);
            k.SetValue("DisplayVersion", Version);
            k.SetValue("Publisher", "ERO");
            k.SetValue("InstallLocation", dir);
            k.SetValue("DisplayIcon", exe);
            k.SetValue("UninstallString", $"\"{Path.Combine(dir, UninstallerName)}\" /uninstall");
            k.SetValue("EstimatedSize", (int)(total / 1024), RegistryValueKind.DWord);
            k.SetValue("NoModify", 1, RegistryValueKind.DWord);
            k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
        }
        progress.Report((1, "Tamamlandı"));
    }

    private static void Uninstall(IProgress<(double, string)> progress)
    {
        var dir = FindExisting() ?? AppContext.BaseDirectory.TrimEnd('\\');
        // Yanlış klasörü silmemek için: içinde uygulamanın ana dosyası olmalı ve kök dizin olmamalı.
        if (!File.Exists(Path.Combine(dir, ExeName)) || Path.GetPathRoot(dir)?.TrimEnd('\\').Equals(dir.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase) == true)
            throw new InvalidOperationException("ERO DRIVER PRO kurulum klasörü doğrulanamadı; hiçbir şey silinmedi.");

        StopRunning(dir);
        progress.Report((0.05, "Kısayollar kaldırılıyor..."));
        TryDelete(DesktopLink);
        try { if (Directory.Exists(StartMenuDir)) Directory.Delete(StartMenuDir, true); } catch { }

        var self = Environment.ProcessPath ?? "";
        var files = Directory.GetFiles(dir, "*", SearchOption.AllDirectories)
            .Where(f => !f.Equals(self, StringComparison.OrdinalIgnoreCase)).ToArray();
        for (int i = 0; i < files.Length; i++)
        {
            TryDelete(files[i]);
            if (i % 20 == 0) progress.Report((0.05 + 0.9 * i / Math.Max(1, files.Length), Path.GetFileName(files[i])));
        }

        progress.Report((0.97, "Kayıt defteri temizleniyor..."));
        try { Registry.LocalMachine.DeleteSubKeyTree(UninstKey, false); } catch { }

        // Çalışan kaldırıcı kendini silemez; kapandıktan sonra klasör silinir. Kullanıcı verileri (%LOCALAPPDATA%\EroDriverPro) korunur.
        Process.Start(new ProcessStartInfo("cmd.exe", $"/c ping 127.0.0.1 -n 3 >nul & rmdir /s /q \"{dir}\"")
        { CreateNoWindow = true, UseShellExecute = false });
        progress.Report((1, "Tamamlandı"));
    }

    private static void StopRunning(string dir)
    {
        foreach (var p in Process.GetProcessesByName("EroDriverPro"))
        {
            try
            {
                var path = p.MainModule?.FileName ?? "";
                if (!path.StartsWith(dir, StringComparison.OrdinalIgnoreCase)) continue;
                p.CloseMainWindow();
                if (!p.WaitForExit(6000))
                    throw new IOException("ERO DRIVER PRO çalışıyor. Lütfen uygulamayı kapatıp tekrar deneyin.");
            }
            catch (IOException) { throw; }
            catch { /* süreç bilgisi okunamadı: yoksay */ }
        }
    }

    private static void TryDelete(string path) { try { File.Delete(path); } catch { } }

    private static void CreateShortcut(string lnk, string target, string workDir)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(lnk)!);
        var t = Type.GetTypeFromProgID("WScript.Shell") ?? throw new InvalidOperationException("Kısayol oluşturulamadı.");
        dynamic sh = Activator.CreateInstance(t)!;
        dynamic s = sh.CreateShortcut(lnk);
        s.TargetPath = target;
        s.WorkingDirectory = workDir;
        s.IconLocation = target + ",0";
        s.Description = AppName;
        s.Save();
    }
}
