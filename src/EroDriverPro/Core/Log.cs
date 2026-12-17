namespace EroDriverPro.Core;

/// <summary>Basit dosya günlüğü: %LOCALAPPDATA%\EroDriverPro\logs\yyyyMMdd.log</summary>
public static class Log
{
    private static readonly object Gate = new();
    private static readonly string Dir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "EroDriverPro", "logs");

    public static void Info(string message) => Write("BİLGİ", message, null);
    public static void Warn(string message, Exception? ex = null) => Write("UYARI", message, ex);
    public static void Error(string message, Exception? ex = null) => Write("HATA", message, ex);

    private static void Write(string level, string message, Exception? ex)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(Dir);
                var line = $"{DateTime.Now:HH:mm:ss.fff} [{level}] {message}{(ex is null ? "" : " | " + ex)}{Environment.NewLine}";
                File.AppendAllText(Path.Combine(Dir, $"{DateTime.Now:yyyyMMdd}.log"), line);
            }
        }
        catch { /* günlük yazılamıyorsa uygulama çalışmaya devam eder */ }
    }
}
