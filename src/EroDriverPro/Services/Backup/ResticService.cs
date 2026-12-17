using System.Text;
using System.Text.Json;
using EroDriverPro.Core;

namespace EroDriverPro.Services;

public sealed record SnapshotInfo(string Id, string ShortId, DateTime Time, string Host, string Paths, string Tags);
public sealed record BackupSummary(string? SnapshotId, long FilesNew, long FilesChanged, long FilesTotal, long BytesAdded, long BytesTotal);
public sealed record RepoStats(long RestoreBytes, long FileCount, long RepoBytes);
public sealed record LsEntry(string Name, string Type, string Path, long Size, string Mtime);
public sealed record FindHit(string Snapshot, string Path, long Size, string Mtime);

/// <summary>
/// restic (BSD-2-Clause) sarmalayıcısı. Depo parolası komut satırına DEĞİL, ortam değişkenine verilir ve hiçbir günlüğe yazılmaz.
/// restic şifreli, artımlı (yalnızca değişenleri saklar) ve sürümlü (snapshot) yedek sağlar.
/// </summary>
public sealed class ResticService
{
    public static string ExePath => Environment.GetEnvironmentVariable("ERO_RESTIC") is { Length: > 0 } e ? e : Path.Combine(AppContext.BaseDirectory, "tools", "restic", "restic.exe");
    public static bool Available => File.Exists(ExePath);

    private static Dictionary<string, string> Env(string repo, string pw) => new() { ["RESTIC_REPOSITORY"] = repo, ["RESTIC_PASSWORD"] = pw };

    public Task<int> RunAsync(string repo, string pw, IEnumerable<string> args, Action<string>? onLine, CancellationToken ct)
        => ProcessRunner.RunAsync(ExePath, args, onLine, ct, Env(repo, pw), Encoding.UTF8);

    private async Task<(int Code, List<string> Lines)> Capture(string repo, string pw, IEnumerable<string> args, CancellationToken ct)
    {
        var lines = new List<string>();
        int rc = await RunAsync(repo, pw, args, l => { lock (lines) lines.Add(l); }, ct);
        return (rc, lines);
    }

    public async Task<bool> RepoExistsAsync(string repo, string pw, CancellationToken ct)
        => (await Capture(repo, pw, new[] { "cat", "config" }, ct)).Code == 0;

    public async Task InitAsync(string repo, string pw, Action<string> log, CancellationToken ct)
    {
        int rc = await RunAsync(repo, pw, new[] { "init" }, log, ct);
        if (rc != 0) throw new InvalidOperationException($"Depo oluşturulamadı (restic çıkış kodu {rc}).");
    }

    /// <summary>Çıkış kodu 3: anlık görüntü oluştu ancak bazı dosyalar okunamadı (kısmi başarı).</summary>
    public async Task<(int Code, BackupSummary? Summary)> BackupAsync(string repo, string pw, IEnumerable<string> paths, Action<double> progress, Action<string> log, CancellationToken ct)
    {
        BackupSummary? sum = null;
        var args = new List<string> { "backup", "--json", "--tag", "ero-driver-pro", "--exclude-caches" };
        args.AddRange(paths);
        int rc = await RunAsync(repo, pw, args, line =>
        {
            try
            {
                using var d = JsonDocument.Parse(line);
                var r = d.RootElement;
                if (r.ValueKind != JsonValueKind.Object || !r.TryGetProperty("message_type", out var mt)) { log(line); return; }
                switch (mt.GetString())
                {
                    case "status": if (r.TryGetProperty("percent_done", out var pd)) progress(pd.GetDouble()); break;
                    case "summary":
                        sum = new BackupSummary(Str(r, "snapshot_id"), Num(r, "files_new"), Num(r, "files_changed"), Num(r, "total_files_processed"), Num(r, "data_added"), Num(r, "total_bytes_processed"));
                        break;
                    case "error": log("Hata: " + (r.TryGetProperty("error", out var er) && er.TryGetProperty("message", out var m) ? m.GetString() : line)); break;
                }
            }
            catch (JsonException) { log(line); }
        }, ct);
        return (rc, sum);
    }

    public async Task<List<SnapshotInfo>> SnapshotsAsync(string repo, string pw, CancellationToken ct)
    {
        var (rc, lines) = await Capture(repo, pw, new[] { "snapshots", "--json" }, ct);
        if (rc != 0) throw new InvalidOperationException($"Anlık görüntüler okunamadı (kod {rc}): " + string.Join(" ", lines.Take(3)));
        return ParseSnapshots(string.Join("", lines));
    }

    public static List<SnapshotInfo> ParseSnapshots(string json)
    {
        var list = new List<SnapshotInfo>();
        var start = json.IndexOf('[');
        if (start < 0) return list;
        using var d = JsonDocument.Parse(json[start..]);
        foreach (var s in d.RootElement.EnumerateArray())
        {
            var paths = s.TryGetProperty("paths", out var p) ? string.Join("; ", p.EnumerateArray().Select(x => x.GetString())) : "";
            var tags = s.TryGetProperty("tags", out var t) ? string.Join(",", t.EnumerateArray().Select(x => x.GetString())) : "";
            DateTime.TryParse(Str(s, "time"), out var time);
            list.Add(new SnapshotInfo(Str(s, "id") ?? "", Str(s, "short_id") ?? "", time.ToLocalTime(), Str(s, "hostname") ?? "", paths, tags));
        }
        return list.OrderByDescending(x => x.Time).ToList();
    }

    public async Task<RepoStats> StatsAsync(string repo, string pw, CancellationToken ct)
    {
        long restore = 0, files = 0, raw = 0;
        var (rc1, l1) = await Capture(repo, pw, new[] { "stats", "--json" }, ct);
        if (rc1 == 0 && TryObj(l1, out var a)) { restore = Num(a, "total_size"); files = Num(a, "total_file_count"); }
        var (rc2, l2) = await Capture(repo, pw, new[] { "stats", "--json", "--mode", "raw-data" }, ct);
        if (rc2 == 0 && TryObj(l2, out var b)) raw = Num(b, "total_size");
        return new RepoStats(restore, files, raw);
    }

    public async Task<int> CheckAsync(string repo, string pw, bool readSubset, Action<string> log, CancellationToken ct)
    {
        var args = new List<string> { "check" };
        if (readSubset) args.Add("--read-data-subset=5%");
        return await RunAsync(repo, pw, args, log, ct);
    }

    public async Task<List<LsEntry>> LsAsync(string repo, string pw, string snapshot, string? path, bool recursive, int cap, CancellationToken ct)
    {
        var args = new List<string> { "ls", "--json", snapshot };
        if (recursive) args.Add("--recursive");
        if (!string.IsNullOrEmpty(path)) args.Add(path);
        var list = new List<LsEntry>();
        int rc = await RunAsync(repo, pw, args, l =>
        {
            if (list.Count >= cap) return;
            try
            {
                using var d = JsonDocument.Parse(l);
                var r = d.RootElement;
                if (r.ValueKind == JsonValueKind.Object && r.TryGetProperty("path", out _) && r.TryGetProperty("type", out _))
                    lock (list) list.Add(new LsEntry(Str(r, "name") ?? "", Str(r, "type") ?? "", Str(r, "path") ?? "", Num(r, "size"), Str(r, "mtime") ?? ""));
            }
            catch (JsonException) { }
        }, ct);
        if (rc != 0 && list.Count == 0) throw new InvalidOperationException($"Dosya listesi okunamadı (kod {rc}).");
        return list;
    }

    public async Task<List<FindHit>> FindAsync(string repo, string pw, string pattern, CancellationToken ct)
    {
        var (rc, lines) = await Capture(repo, pw, new[] { "find", "--json", pattern }, ct);
        var hits = new List<FindHit>();
        if (rc != 0) throw new InvalidOperationException($"Arama başarısız (kod {rc}).");
        var json = string.Join("", lines); var st = json.IndexOf('[');
        if (st < 0) return hits;
        using var d = JsonDocument.Parse(json[st..]);
        foreach (var g in d.RootElement.EnumerateArray())
        {
            var snap = (Str(g, "snapshot") ?? "")[..Math.Min(8, (Str(g, "snapshot") ?? "").Length)];
            if (g.TryGetProperty("matches", out var m)) foreach (var x in m.EnumerateArray()) hits.Add(new FindHit(snap, Str(x, "path") ?? "", Num(x, "size"), Str(x, "mtime") ?? ""));
        }
        return hits;
    }

    /// <param name="overwrite">never | if-changed | if-newer | always</param>
    public async Task<int> RestoreAsync(string repo, string pw, string snapshot, string target, string? include, string overwrite, Action<double> progress, Action<string> log, CancellationToken ct)
    {
        var args = new List<string> { "restore", snapshot, "--target", target, "--overwrite", overwrite, "--json" };
        if (!string.IsNullOrEmpty(include)) { args.Add("--include"); args.Add(include); }
        return await RunAsync(repo, pw, args, l =>
        {
            try
            {
                using var d = JsonDocument.Parse(l);
                if (d.RootElement.TryGetProperty("percent_done", out var pd)) progress(pd.GetDouble());
                else if (d.RootElement.TryGetProperty("message_type", out var mt) && mt.GetString() == "summary") log("Geri yükleme tamamlandı.");
            }
            catch (JsonException) { log(l); }
        }, ct);
    }

    public Task<int> ForgetAsync(string repo, string pw, int keepLast, Action<string> log, CancellationToken ct)
        => RunAsync(repo, pw, new[] { "forget", "--keep-last", keepLast.ToString(), "--prune" }, log, ct);

    private static string? Str(JsonElement e, string n) => e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
    private static long Num(JsonElement e, string n) => e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var l) ? l : 0;
    private static bool TryObj(List<string> lines, out JsonElement el)
    {
        el = default;
        foreach (var l in lines) { try { var d = JsonDocument.Parse(l); if (d.RootElement.ValueKind == JsonValueKind.Object) { el = d.RootElement.Clone(); return true; } } catch { } }
        return false;
    }
}
