using System.Text.RegularExpressions;
using EroDriverPro.Models;

namespace EroDriverPro.Services;

/// <summary>
/// Dependencies CLI "-chain" çıktısını ayrıştırır. Satır biçimi:  "├ MODÜL (STRATEJİ) : YOL"
/// Eksik modüllerde strateji NOT_FOUND olur ve yol boştur. Kutu çizim karakteri kod sayfasına göre bozulabilir; bu yüzden yok sayılır.
/// </summary>
public static class DependenciesParser
{
    private static readonly Regex Line = new(@"(?<mod>[\w.\-$@+]+) \((?<strat>[A-Za-z_]+)\) : (?<path>.*)$", RegexOptions.Compiled);

    private static readonly Regex ImportLine = new(@"^\s*Import from module\s+(?<mod>\S+)\s*:", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// <summary>"-imports" çıktısından içe aktarılan modül adlarını okur ("Import from module X.dll :").</summary>
    public static List<string> ParseImports(IEnumerable<string> lines)
        => lines.Select(l => ImportLine.Match(l)).Where(m => m.Success).Select(m => m.Groups["mod"].Value).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    public static List<DepModule> Parse(IEnumerable<string> lines)
    {
        var list = new List<DepModule>();
        foreach (var raw in lines)
        {
            var m = Line.Match(raw);
            if (!m.Success) continue;
            list.Add(new DepModule(m.Groups["mod"].Value, m.Groups["strat"].Value, m.Groups["path"].Value.Trim()));
        }
        return list;
    }
}
