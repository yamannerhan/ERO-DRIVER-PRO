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
