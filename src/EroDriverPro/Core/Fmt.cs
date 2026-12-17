namespace EroDriverPro.Core;

public static class Fmt
{
    public static string Bytes(long b)
    {
        const double gb = 1024d * 1024 * 1024;
        if (b >= gb) return $"{b / gb:0.0} GB";
        var mb = b / 1024d / 1024;
        if (mb >= 1) return $"{mb:0.#} MB";
        return $"{b / 1024d:0} KB";
    }

    public static string Remaining(TimeSpan? t)
        => t is null ? "~ --:--:--" : $"~ {(int)t.Value.TotalHours:00}:{t.Value.Minutes:00}:{t.Value.Seconds:00}";
}
