using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using EroDriverPro.Core;
using EroDriverPro.Models;

namespace EroDriverPro.Services;

/// <summary>Dependencies (lucasg, MIT) motorunu çalıştırır ve çıktıyı gerçek bulgulara çevirir. Hiçbir bulgu uydurulmaz.</summary>
public sealed class DllScanner
{
    public static string EnginePath => Path.Combine(AppContext.BaseDirectory, "tools", "Dependencies", "Dependencies.exe");
    public static bool EngineAvailable => File.Exists(EnginePath);

    private static readonly Regex RuntimeName = new(
        @"^(vcruntime|msvcp|msvcr|vcomp|concrt|mfc\d|vccorlib|ucrtbase|api-ms-win-crt|d3dx(9|10|11)_|d3dcompiler_|xinput1_[1-3]|xaudio2_[0-8]|x3daudio|xapofx)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    static DllScanner() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    public static List<string> EnumerateTargets(string folder, int cap, out bool capped)
    {
        capped = false;
        var result = new List<string>();
        var opt = new System.IO.EnumerationOptions { IgnoreInaccessible = true, RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint };
        foreach (var f in Directory.EnumerateFiles(folder, "*", opt))
        {
            var ext = Path.GetExtension(f);
            if (!ext.Equals(".exe", StringComparison.OrdinalIgnoreCase) && !ext.Equals(".dll", StringComparison.OrdinalIgnoreCase)) continue;
            if (result.Count >= cap) { capped = true; break; }
            result.Add(f);
        }
        return result;
    }

    public async Task<DllScanSummary> ScanAsync(IReadOnlyList<string> files, IProgress<DllProgress>? progress, CancellationToken ct, bool capped = false)
    {
        if (!EngineAvailable) throw new FileNotFoundException("DLL analiz motoru (Dependencies) bulunamadı: " + EnginePath);
        var sw = Stopwatch.StartNew();
        var findings = new ConcurrentBag<DllFinding>();
        var errors = new ConcurrentBag<string>();
        int done = 0;
        using var gate = new SemaphoreSlim(3);

        var tasks = files.Select(async f =>
        {
            await gate.WaitAsync(ct);
            try
            {
                ct.ThrowIfCancellationRequested();
                await AnalyzeOneAsync(f, findings, errors, ct);
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) { errors.Add($"{f}: {ex.Message}"); Log.Warn("DLL analizi hatası: " + f, ex); }
            finally
            {
                var d = Interlocked.Increment(ref done);
                progress?.Report(new DllProgress(d, files.Count, f));
                gate.Release();
            }
        }).ToList();
        await Task.WhenAll(tasks);

        var all = findings.OrderBy(x => x.Category == DllCategory.Healthy).ThenByDescending(x => x.Severity).ThenBy(x => x.AffectedApp).ToList();
        int problems = all.Count(x => x.Category != DllCategory.Healthy);
        int healthy = all.Count(x => x.Category == DllCategory.Healthy);
        Log.Info($"DLL taraması: {files.Count} dosya, {problems} sorun, {healthy} sorunsuz, {sw.Elapsed.TotalSeconds:0.0} sn");
        return new DllScanSummary(files.Count, problems, healthy, sw.Elapsed, all, errors.ToList(), capped);
    }

    private async Task AnalyzeOneAsync(string file, ConcurrentBag<DllFinding> bag, ConcurrentBag<string> errors, CancellationToken ct)
    {
        if (!PeReader.TryRead(file, out var rootInfo)) { errors.Add($"{file}: geçerli bir EXE/DLL (PE) dosyası değil."); return; }
        var lines = await RunEngineAsync(file, ct);
        var mods = DependenciesParser.Parse(lines);
        if (mods.Count == 0)
        {
            errors.Add($"{file}: motor çıktısı ayrıştırılamadı. {string.Join(" ", lines.Where(l => !string.IsNullOrWhiteSpace(l)).Take(2))}");
            return;
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var local = new List<DllFinding>();
        var app = Path.GetFileName(file);

        foreach (var m in mods.Skip(1))   // ilk satır dosyanın kendisidir
        {
            DllFinding? f = Classify(file, app, rootInfo, m);
            if (f is not null && seen.Add(f.Category + "|" + m.Name)) local.Add(f);
        }

        if (local.Count == 0)
            bag.Add(new DllFinding(app, file, DllCategory.Healthy, Severity.Info,
                $"{mods.Count - 1} bağımlılık çözüldü, sorun bulunmadı.", "İşlem gerekmiyor.", app));
        else
            foreach (var f in local) bag.Add(f);
    }

    private static DllFinding? Classify(string root, string app, PeInfo rootInfo, DepModule m)
    {
        if (m.Strategy.Equals("NOT_FOUND", StringComparison.OrdinalIgnoreCase) || string.IsNullOrEmpty(m.Path))
        {
            if (RuntimeName.IsMatch(m.Name))
                return new DllFinding(m.Name, "(bulunamadı)", DllCategory.RuntimeMissing, Severity.High,
                    $"{app} için gereken çalışma zamanı bileşeni bulunamadı: {m.Name}",
                    "EKSİK RUNTIME BUL ile Microsoft'un resmî paketini kurun. DLL'i tek başına indirmeyin.", root);
            if (m.Name.StartsWith("api-ms-win-", StringComparison.OrdinalIgnoreCase) || m.Name.StartsWith("ext-ms-win-", StringComparison.OrdinalIgnoreCase))
                return new DllFinding(m.Name, "(bulunamadı)", DllCategory.MissingDll, Severity.High,
                    $"Windows API kümesi bu sistemde çözülemedi: {m.Name}",
                    "Windows güncellemelerini kurun; sorun sürerse WINDOWS SİSTEM ONARIMI çalıştırın.", root);
            return new DllFinding(m.Name, "(bulunamadı)", DllCategory.MissingDll, Severity.High,
                $"{app} şu DLL'i yükleyemez: {m.Name}",
                "DLL'i internetten tek başına indirmeyin. Uygulamayı yeniden kurun/onarın veya DLL'in ait olduğu resmî bileşeni kurun.", root);
        }

        if (!File.Exists(m.Path)) return null;
        bool underWindows = m.Path.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.Windows), StringComparison.OrdinalIgnoreCase);

        if (!PeReader.TryRead(m.Path, out var depInfo))
        {
            return underWindows
                ? new DllFinding(m.Name, m.Path, DllCategory.SystemFileError, Severity.High, "Windows sistem dosyası geçerli bir PE dosyası değil (bozuk olabilir).",
                    "WINDOWS SİSTEM ONARIMI (DISM + SFC) çalıştırın. Dosyayı elle değiştirmeyin.", root)
                : new DllFinding(m.Name, m.Path, DllCategory.BrokenDependency, Severity.High, "Dosya bozuk görünüyor: geçerli bir PE başlığı yok.",
                    "Bu dosyayı içeren uygulamayı yeniden kurun veya onarın.", root);
        }

        if (rootInfo.Machine != PeMachine.Unknown && depInfo.Machine != PeMachine.Unknown && rootInfo.Machine != depInfo.Machine
            && rootInfo.Machine != PeMachine.Other && depInfo.Machine != PeMachine.Other)
        {
            return new DllFinding(m.Name, m.Path, DllCategory.ArchMismatch, Severity.High,
                $"{app} {rootInfo.MachineText}, ancak bulunan DLL {depInfo.MachineText}.",
                "Uygulamanın ve DLL'in aynı mimaride (x86/x64) olması gerekir. Uygulamanın doğru sürümünü kurun.", root);
        }
        return null;
    }

    private static async Task<List<string>> RunEngineAsync(string file, CancellationToken ct)
    {
        Encoding enc;
        try { enc = Encoding.GetEncoding(CultureInfo.CurrentCulture.TextInfo.OEMCodePage); } catch { enc = Encoding.UTF8; }
        var psi = new ProcessStartInfo(EnginePath)
        {
            ArgumentList = { "-chain", file },
            RedirectStandardOutput = true, RedirectStandardError = true,
            UseShellExecute = false, CreateNoWindow = true,
            StandardOutputEncoding = enc, StandardErrorEncoding = enc,
            WorkingDirectory = Path.GetDirectoryName(EnginePath)!
        };
        using var p = Process.Start(psi) ?? throw new InvalidOperationException("Dependencies başlatılamadı.");
        var outTask = p.StandardOutput.ReadToEndAsync();
        _ = p.StandardError.ReadToEndAsync();
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
        linked.CancelAfter(TimeSpan.FromSeconds(120));
        try { await p.WaitForExitAsync(linked.Token); }
        catch (OperationCanceledException)
        {
            try { p.Kill(true); } catch { }
            if (ct.IsCancellationRequested) throw;
            throw new TimeoutException("Analiz 120 saniyede bitmedi.");
        }
        var text = await outTask;
        return text.Split('\n').Select(l => l.TrimEnd('\r')).ToList();
    }
}
