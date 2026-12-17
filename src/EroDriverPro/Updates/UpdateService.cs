using System.Net.Http;
using System.Net.Http;
using System.Text.Json;
using EroDriverPro.Core;

namespace EroDriverPro.Updates;

// ---------------------------------------------------------------------------
// GİZLİ GÜNCELLEME ALTYAPISI — Arayüzde güncelleme menüsü/denetimi YOKTUR ve hiçbir yerden çağrılmaz.
// Aşama 1: yalnızca sürüm denetimi. İndirme/doğrulama/kurulum/geri alma sonraki aşamadadır
// ve burada bilerek bulunmaz (yarım uygulanmış güvenlik işlevi bırakılmaz).
// ---------------------------------------------------------------------------

public sealed record ReleaseInfo(Version Version, string Tag, string Notes, string HtmlUrl, bool Prerelease,
    IReadOnlyList<(string Name, string Url)> Assets);

public interface IUpdateService
{
    Task<ReleaseInfo?> CheckLatestAsync(Version current, CancellationToken ct);
}

public sealed class GitHubUpdateService : IUpdateService
{
    private const string Api = "https://api.github.com/repos/yamannerhan/ERO-DRIVER-PRO/releases/latest";
    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        c.DefaultRequestHeaders.Add("User-Agent", "ERO-DRIVER-PRO");
        c.DefaultRequestHeaders.Add("Accept", "application/vnd.github+json");
        return c;
    }

    /// <summary>Daha yeni kararlı sürüm varsa döndürür; yoksa null. Zorla güncelleme yapmaz.</summary>
    public async Task<ReleaseInfo?> CheckLatestAsync(Version current, CancellationToken ct)
    {
        try
        {
            using var resp = await Http.GetAsync(Api, ct);
            if (!resp.IsSuccessStatusCode) return null;
            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
            var root = doc.RootElement;
            var tag = root.GetProperty("tag_name").GetString() ?? "";
            if (!Version.TryParse(tag.TrimStart('v', 'V'), out var v) || v <= current) return null;
            var assets = new List<(string, string)>();
            if (root.TryGetProperty("assets", out var arr))
                foreach (var a in arr.EnumerateArray())
                    assets.Add((a.GetProperty("name").GetString() ?? "", a.GetProperty("browser_download_url").GetString() ?? ""));
            return new ReleaseInfo(v, tag, root.GetProperty("body").GetString() ?? "",
                root.GetProperty("html_url").GetString() ?? "", root.GetProperty("prerelease").GetBoolean(), assets);
        }
        catch (Exception ex)
        {
            Log.Warn("Sürüm denetimi başarısız", ex);
            return null;
        }
    }
}
