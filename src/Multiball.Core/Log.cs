using System.Globalization;
using System.Text.RegularExpressions;

namespace Multiball.Core;

/// <summary>
/// Daily log files (multiball-yyyyMMdd.log). A day's file that reaches 5 MB goes on in multiball-yyyyMMdd.1.log,
/// .2.log and so on, so a busy day loses nothing. The newest 14 days are kept, and no more than 50 MB in all per
/// prefix: the oldest files go first.
/// </summary>
public static class Log
{
    static readonly object Gate = new();
    static string? _dir;
    static string _prefix = "multiball";
    static string? _path;
    static DateTime _day;
    public const long MaxBytes = 5 * 1024 * 1024;
    public const long MaxTotalBytes = 50 * 1024 * 1024;
    public const int KeepDays = 14;

    /// <summary>Logs to &lt;dir&gt;\&lt;prefix&gt;-yyyyMMdd.log; each process uses its own prefix (the app, the supervisor).</summary>
    public static void Init(string dir, string prefix = "multiball")
    {
        lock (Gate)
        {
            _dir = dir;
            _prefix = prefix;
            _path = null;
            Directory.CreateDirectory(dir);
            Prune(dir, prefix);
        }
    }

    public static event Action<string>? Written;

    public static void Info(string msg) => Write("INFO", msg);
    public static void Warn(string msg) => Write("WARN", msg);
    public static void Error(string msg) => Write("ERROR", msg);

    static void Write(string level, string msg)
    {
        var now = DateTime.Now;
        var line = $"{now:yyyy-MM-dd HH:mm:ss.fff} {level,-5} {msg}";
        lock (Gate)
        {
            if (_dir != null)
            {
                try
                {
                    var path = FileFor(now);
                    File.AppendAllText(path, line + Environment.NewLine);
                }
                catch { }
            }
        }
        Written?.Invoke(line);
    }

    // The file to write to now: today's, or its next part once it is full.
    static string FileFor(DateTime now)
    {
        if (_path != null && _day == now.Date && Size(_path) < MaxBytes) return _path;
        bool rolled = _path != null && _day == now.Date;
        _day = now.Date;
        _path = PartFor(_dir!, _prefix, now.Date);
        if (rolled) Prune(_dir!, _prefix);
        return _path;
    }

    /// <summary>The first file of the day (base, then .1, .2, …) that is not full yet.</summary>
    public static string PartFor(string dir, string prefix, DateTime day)
    {
        for (int n = 0; ; n++)
        {
            var path = Path.Combine(dir, n == 0 ? $"{prefix}-{day:yyyyMMdd}.log" : $"{prefix}-{day:yyyyMMdd}.{n}.log");
            if (Size(path) < MaxBytes) return path;
        }
    }

    static long Size(string path)
    {
        try { var f = new FileInfo(path); return f.Exists ? f.Length : 0; }
        catch { return 0; }
    }

    /// <summary>
    /// Keeps the newest <see cref="KeepDays"/> days of a prefix's logs and at most <see cref="MaxTotalBytes"/> of them;
    /// the oldest files go first, never the file being written.
    /// </summary>
    public static void Prune(string dir, string prefix)
    {
        try
        {
            var name = new Regex($@"^{Regex.Escape(prefix)}-(?<day>\d{{8}})(?:\.(?<n>\d+))?\.log$", RegexOptions.IgnoreCase);
            var files = Directory.GetFiles(dir, $"{prefix}-*.log")
                .Select(f => (Path: f, M: name.Match(Path.GetFileName(f))))
                .Where(x => x.M.Success)
                .Select(x => (x.Path, Day: x.M.Groups["day"].Value, N: x.M.Groups["n"].Success ? int.Parse(x.M.Groups["n"].Value, CultureInfo.InvariantCulture) : 0))
                .OrderByDescending(x => x.Day, StringComparer.Ordinal).ThenByDescending(x => x.N)
                .ToList();
            var days = files.Select(f => f.Day).Distinct().Take(KeepDays).ToHashSet();
            long total = 0;
            bool first = true;
            foreach (var f in files)
            {
                total += Size(f.Path);
                bool keep = first || (days.Contains(f.Day) && total <= MaxTotalBytes);
                first = false;
                if (!keep && !string.Equals(f.Path, _path, StringComparison.OrdinalIgnoreCase))
                    try { File.Delete(f.Path); } catch { }
            }
        }
        catch { }
    }

    /// <summary>The newest log files in the folder (any prefix), newest first.</summary>
    public static List<string> Newest(string dir, int count)
    {
        try
        {
            if (!Directory.Exists(dir)) return new();
            return new DirectoryInfo(dir).GetFiles("*.log").OrderByDescending(f => f.LastWriteTimeUtc).ThenByDescending(f => f.Name, StringComparer.OrdinalIgnoreCase)
                .Take(count).Select(f => f.FullName).ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return new(); }
    }
}
