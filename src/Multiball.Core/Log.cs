namespace Multiball.Core;

/// <summary>Daily log files (multiball-yyyyMMdd.log), newest 14 kept, each capped at 5 MB.</summary>
public static class Log
{
    static readonly object Gate = new();
    static string? _dir;
    const long MaxBytes = 5 * 1024 * 1024;

    public static void Init(string dir)
    {
        _dir = dir;
        Directory.CreateDirectory(dir);
        try
        {
            foreach (var old in Directory.GetFiles(dir, "multiball-*.log").OrderByDescending(f => f).Skip(14))
                File.Delete(old);
        }
        catch { }
    }

    public static event Action<string>? Written;

    public static void Info(string msg) => Write("INFO", msg);
    public static void Warn(string msg) => Write("WARN", msg);
    public static void Error(string msg) => Write("ERROR", msg);

    static void Write(string level, string msg)
    {
        var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {level,-5} {msg}";
        lock (Gate)
        {
            if (_dir != null)
            {
                var path = System.IO.Path.Combine(_dir, $"multiball-{DateTime.Now:yyyyMMdd}.log");
                try
                {
                    if (!File.Exists(path) || new FileInfo(path).Length < MaxBytes)
                        File.AppendAllText(path, line + Environment.NewLine);
                }
                catch { }
            }
        }
        Written?.Invoke(line);
    }
}
