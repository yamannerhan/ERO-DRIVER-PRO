using System.Collections.Concurrent;
using System.ComponentModel;
using System.Security.Cryptography;

namespace EroDriverPro.Services;

public sealed record FolderRow([property: DisplayName("Klasör / dosya")] string Name, [property: DisplayName("Boyut")] string Size,
    [property: DisplayName("Oran")] string Percent, [property: DisplayName("Dosya")] int Files, [property: Browsable(false)] string Path = "", [property: Browsable(false)] long Bytes = 0);
public sealed record BigFileRow([property: DisplayName("Dosya")] string Name, [property: DisplayName("Boyut")] string Size,
    [property: DisplayName("Değiştirilme")] string Modified, [property: DisplayName("Yol")] string FullPath, [property: Browsable(false)] string Path = "");
public sealed record TypeRow([property: DisplayName("Tür")] string Ext, [property: DisplayName("Dosya sayısı")] int Count,
    [property: DisplayName("Toplam boyut")] string Size, [property: Browsable(false)] long Bytes = 0);
public sealed record DupRow([property: DisplayName("Grup")] int Group, [property: DisplayName("Boyut")] string Size,
    [property: DisplayName("Dosya")] string Name, [property: DisplayName("Yol")] string FullPath, [property: Browsable(false)] string Path = "");

public sealed class AnalysisResult
{
    public string Root = "";
    public long TotalBytes; public int TotalFiles;
    public List<FolderRow> Folders = new();
    public List<BigFileRow> Largest = new();
    public List<TypeRow> Types = new();
    public List<(string Path, long Size)> Candidates = new();
}

/// <summary>Disk alanı çözümleyici (WinDirStat benzeri davranış; kod alınmamıştır). Yeniden ayrışma noktalarını takip etmez.</summary>
public static class AnalyzerService
{
    private static readonly System.IO.EnumerationOptions Walk = new() { IgnoreInaccessible = true, RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint };

    public static AnalysisResult Analyze(string root, Action<string> status, CancellationToken ct)
    {
        var res = new AnalysisResult { Root = root };
        var top = new Dictionary<string, (long Bytes, int Files)>(StringComparer.OrdinalIgnoreCase);
        var ext = new Dictionary<string, (long Bytes, int Count)>(StringComparer.OrdinalIgnoreCase);
        var heap = new PriorityQueue<FileInfo, long>();
        var rootFull = Path.GetFullPath(root).TrimEnd('\\') + "\\";
        foreach (var fi in new DirectoryInfo(root).EnumerateFiles("*", Walk))
        {
            ct.ThrowIfCancellationRequested();
            long len;
            try { len = fi.Length; } catch { continue; }
            res.TotalBytes += len; res.TotalFiles++;
            var rel = fi.FullName.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase) ? fi.FullName[rootFull.Length..] : fi.Name;
            int sep = rel.IndexOf('\\');
            var key = sep < 0 ? "(kökteki dosyalar)" : rel[..sep];
            top[key] = top.TryGetValue(key, out var t) ? (t.Bytes + len, t.Files + 1) : (len, 1);
            var e = string.IsNullOrEmpty(fi.Extension) ? "(uzantısız)" : fi.Extension.ToLowerInvariant();
            ext[e] = ext.TryGetValue(e, out var x) ? (x.Bytes + len, x.Count + 1) : (len, 1);
            heap.Enqueue(fi, len); if (heap.Count > 50) heap.Dequeue();
            if (len >= 1 << 20 && res.Candidates.Count < 150000) res.Candidates.Add((fi.FullName, len));
            if (res.TotalFiles % 3000 == 0) status($"{res.TotalFiles:N0} dosya, {Fmt(res.TotalBytes)}");
        }
        double tot = Math.Max(1, res.TotalBytes);
        res.Folders = top.OrderByDescending(k => k.Value.Bytes).Take(300)
            .Select(k => new FolderRow(k.Key, Fmt(k.Value.Bytes), $"%{100.0 * k.Value.Bytes / tot:0.0}", k.Value.Files, Path.Combine(root, k.Key), k.Value.Bytes)).ToList();
        var big = new List<FileInfo>(); while (heap.Count > 0) big.Add(heap.Dequeue()); big.Reverse();
        res.Largest = big.Select(f => new BigFileRow(f.Name, Fmt(f.Length), f.LastWriteTime.ToString("dd.MM.yyyy"), f.FullName, f.FullName)).ToList();
        res.Types = ext.OrderByDescending(k => k.Value.Bytes).Take(100).Select(k => new TypeRow(k.Key, k.Value.Count, Fmt(k.Value.Bytes), k.Value.Bytes)).ToList();
        return res;
    }

    public static List<DupRow> FindDuplicates(IEnumerable<(string Path, long Size)> candidates, Action<string> status, CancellationToken ct)
    {
        var groups = candidates.GroupBy(c => c.Size).Where(g => g.Count() > 1).OrderByDescending(g => g.Key).ToList();
        var result = new List<DupRow>();
        int gid = 0; long hashed = 0; const long cap = 20L << 30;
        foreach (var g in groups)
        {
            ct.ThrowIfCancellationRequested();
            if (hashed > cap) { status("Karma sınırına (20 GB) ulaşıldı; kalan gruplar atlandı."); break; }
            var byHash = new ConcurrentDictionary<string, ConcurrentBag<string>>();
            Parallel.ForEach(g, new ParallelOptions { MaxDegreeOfParallelism = 3, CancellationToken = ct }, c =>
            {
                try
                {
                    using var fs = new FileStream(c.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                    var h = Convert.ToHexString(SHA256.HashData(fs));
                    byHash.GetOrAdd(h, _ => new ConcurrentBag<string>()).Add(c.Path);
                }
                catch { }
            });
            hashed += g.Key * g.Count();
            foreach (var kv in byHash.Where(k => k.Value.Count > 1))
            {
                gid++;
                foreach (var p in kv.Value.OrderBy(x => x)) result.Add(new DupRow(gid, Fmt(g.Key), System.IO.Path.GetFileName(p), p, p));
            }
            status($"{gid} yinelenen grup bulundu...");
        }
        return result;
    }

    public static string Fmt(long b) => EroDriverPro.Core.Fmt.Bytes(b);
}
