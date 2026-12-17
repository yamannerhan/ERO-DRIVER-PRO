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
    public static string EnginePath => Environment.GetEnvironmentVariable("ERO_DEPENDENCIES") is { Length: > 0 } e ? e : Path.Combine(AppContext.BaseDirectory, "tools", "Dependencies", "Dependencies.exe");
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

    private Task<HashSet<string>?>? _apiTask;
    private readonly object _apiLock = new();

    private Task<HashSet<string>?> ApiSetsAsync()
    {
        lock (_apiLock) return _apiTask ??= LoadApiSetsAsync();
    }

    private static async Task<HashSet<string>?> LoadApiSetsAsync()
    {
        try
        {
            var lines = await RunEngineAsync(new[] { "-apisets" }, 40, CancellationToken.None);
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var l in lines) foreach (Match m in Regex.Matches(l, @"(?:api|ext)-ms-[\w\-.]+?(?=\.dll|\s|$|""|,)", RegexOptions.IgnoreCase)) set.Add(m.Value.ToLowerInvariant());
            return set.Count >= 100 ? set : null;   // okunamazsa API set denetimi yapılmaz (yanlış alarm üretmemek için)
        }
        catch { return null; }
    }

    private async Task AnalyzeOneAsync(string file, ConcurrentBag<DllFinding> bag, ConcurrentBag<string> errors, CancellationToken ct)
    {
        if (!PeReader.TryRead(file, out var rootInfo)) { errors.Add($"{file}: geçerli bir EXE/DLL (PE) dosyası değil."); return; }
        var apiSets = await ApiSetsAsync();
        var resolver = new DllResolver(apiSets);

        // 1) Dependencies motoru: kök dosyanın içe aktarılan modülleri (birincil kaynak)
        var rootImports = new List<PeImport>();
        try
        {
            var lines = await RunEngineAsync(new[] { "-imports", file }, 40, ct);
            foreach (var n in DependenciesParser.ParseImports(lines)) rootImports.Add(new PeImport(n, false));
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) { Log.Warn("Dependencies -imports başarısız: " + file, ex); }
        // 2) Yedek/tamamlayıcı: kendi PE okuyucum (gecikmeli yüklemeleri de ekler)
        var own = PeImports.Read(file);
        if (rootImports.Count == 0) rootImports = own;
        else foreach (var d in own.Where(o => o.Delay && !rootImports.Any(r => r.Name.Equals(o.Name, StringComparison.OrdinalIgnoreCase)))) rootImports.Add(d);

        var app = Path.GetFileName(file);
        var appDir = Path.GetDirectoryName(file)!;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var local = new List<DllFinding>();
        var queue = new Queue<(string Name, bool Delay, string From, int Depth)>();
        foreach (var i in rootImports) queue.Enqueue((i.Name, i.Delay, file, 1));
        int visited = 0;

        while (queue.Count > 0 && visited < 400)
        {
            ct.ThrowIfCancellationRequested();
            var (name, delay, from, depth) = queue.Dequeue();
            if (!seen.Add(name)) continue;
            visited++;
            var (strategy, path) = resolver.Resolve(name, appDir, rootInfo.Machine);
            var mod = new DepModule(name, strategy, path ?? "");
            var f = Classify(file, app, rootInfo, mod);
            if (f is not null)
            {
                if (delay) f = f with { Severity = Severity.Medium, Detail = f.Detail + " (gecikmeli yükleme: yalnızca ilgili özellik kullanıldığında gerekir)" };
                if (found.Add(f.Category + "|" + name)) local.Add(f);
                continue;
            }
            // Yalnızca uygulamaya ait (Windows dışı) modüllerin bağımlılıklarına inilir; Windows bileşenlerinin iç bağımlılıkları işletim sistemine aittir.
            if (!string.IsNullOrEmpty(path) && depth < 4 && strategy is "ApplicationDirectory" or "PATH")
                foreach (var child in PeImports.Read(path)) queue.Enqueue((child.Name, delay || child.Delay, path, depth + 1));
        }

        if (local.Count == 0)
            bag.Add(new DllFinding(app, file, DllCategory.Healthy, Severity.Info, $"{seen.Count} bağımlılık çözümlendi, sorun bulunmadı.", "İşlem gerekmiyor.", app));
        else
            foreach (var x in local) bag.Add(x);
    }

    private static DllFinding? Classify(string root, string app, PeInfo rootInfo, DepModule m)
    {
        if (m.Strategy.Equals("ApiSetSchema", StringComparison.OrdinalIgnoreCase)) return null;
        if (m.Strategy.Equals("NOT_FOUND", StringComparison.OrdinalIgnoreCase))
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

    private static async Task<List<string>> RunEngineAsync(string[] args, int timeoutSeconds, CancellationToken ct)
    {
        Encoding enc;
        try { enc = Encoding.GetEncoding(CultureInfo.CurrentCulture.TextInfo.OEMCodePage); } catch { enc = Encoding.UTF8; }
        var psi = new ProcessStartInfo(EnginePath)
        {
            RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true,
            UseShellExecute = false, CreateNoWindow = true,
            StandardOutputEncoding = enc, StandardErrorEncoding = enc,
            WorkingDirectory = Path.GetDirectoryName(EnginePath)!
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi) ?? throw new InvalidOperationException("Dependencies başlatılamadı.");
        try { p.StandardInput.Close(); } catch { }
        var outTask = p.StandardOutput.ReadToEndAsync();
        _ = p.StandardError.ReadToEndAsync();
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
        linked.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));
        try { await p.WaitForExitAsync(linked.Token); }
        catch (OperationCanceledException)
        {
            try { p.Kill(true); } catch { }
            if (ct.IsCancellationRequested) throw;
            throw new TimeoutException($"Dependencies {timeoutSeconds} saniyede bitmedi.");
        }
        var text = await outTask;
        return text.Split('\n').Select(l => l.TrimEnd('\r')).ToList();
    }
}
