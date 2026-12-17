using System.ComponentModel;
using System.Text.Json;

namespace EroDriverPro.Core;

public sealed record HistoryEntry(
    [property: DisplayName("Zaman")] DateTime Time,
    [property: DisplayName("Alan")] string Area,
    [property: DisplayName("İşlem")] string Action,
    [property: DisplayName("Sonuç")] string Result,
    [property: DisplayName("Ayrıntı")] string Detail);

/// <summary>Bakım ve yedekleme işlemlerinin kalıcı geçmişi (%LOCALAPPDATA%\EroDriverPro\history.jsonl).</summary>
public static class OpHistory
{
    private static readonly object Gate = new();
    public static string FilePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "EroDriverPro", "history.jsonl");

    public static void Add(string area, string action, string result, string detail = "")
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
                File.AppendAllText(FilePath, JsonSerializer.Serialize(new HistoryEntry(DateTime.Now, area, action, result, detail.Length > 400 ? detail[..400] : detail)) + Environment.NewLine);
            }
        }
        catch (Exception ex) { Log.Warn("Geçmiş yazılamadı", ex); }
    }

    public static List<HistoryEntry> ReadAll(string? area = null)
    {
        var list = new List<HistoryEntry>();
        try
        {
            if (!File.Exists(FilePath)) return list;
            foreach (var line in File.ReadLines(FilePath))
            {
                try { var e = JsonSerializer.Deserialize<HistoryEntry>(line); if (e is not null && (area is null || e.Area == area)) list.Add(e); } catch { }
            }
        }
        catch (Exception ex) { Log.Warn("Geçmiş okunamadı", ex); }
        list.Reverse();
        return list;
    }
}
