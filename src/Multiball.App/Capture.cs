using System.Diagnostics;
using Multiball.Core;
using Multiball.Platform;
using SkiaSharp;

namespace Multiball.App;

/// <summary>
/// Captures stills of a running game: after the list's CaptureDelay, five frames over 20 s from each
/// screen that has no media; the most detailed frame that is neither black nor flat is kept, turned upright the way
/// the screen is rotated, and saved where Library.FindMedia looks for captures. A game in exclusive full screen
/// usually captures black, and such frames are simply not kept.
/// </summary>
sealed class CaptureJob
{
    readonly IPlatform _platform;
    readonly Game _game;
    readonly List<(string Type, Screen Screen, string Path)> _targets;
    readonly double[] _times;
    readonly Dictionary<string, (double Score, byte[] Pixels)> _best = new();
    readonly Dictionary<string, (double Score, byte[] Pixels)> _fallback = new();
    readonly Stopwatch _clock = new();
    readonly DateTime _launchedAt;
    int _next;
    bool _started;
    DateTime? _loadingFrom;
    public bool Done { get; private set; }

    public CaptureJob(IPlatform platform, Library lib, Game game, IEnumerable<Screen> screens, double delay, bool anyList = false, bool retake = false)
    {
        _platform = platform;
        _game = game;
        _launchedAt = DateTime.Now.AddSeconds(-2);
        var needed = lib.CaptureNeeded(game, anyList, retake);
        _targets = screens.Select(s => (Type: TypeOf(s.Role), Screen: s))
            .Where(t => needed.Contains(t.Type))
            .Select(t => (t.Type, t.Screen, lib.CapturePath(game, t.Type)!)).ToList();
        // Spread over 20 s so a table that is still loading at the first frame (a grey loading screen, scored 0) still
        // gives a real one later.
        _times = new[] { delay, delay + 4, delay + 8, delay + 14, delay + 20 };
        Done = _targets.Count == 0;
    }

    static string TypeOf(Role r) => r switch { Role.Playfield => MediaTypes.Playfield, Role.Backglass => MediaTypes.Backglass, _ => MediaTypes.ScoreDisplay };

    /// <summary>The game window is up: start the clock.</summary>
    public void Start()
    {
        if (Done) return;
        _started = true;
        _clock.Restart();
        Log.Info($"capture planned for {_game.Name}: {string.Join(", ", _targets.Select(t => t.Type))} after {_times[0]} s");
    }

    /// <summary>
    /// Call while the game runs; takes a frame when one is due. While the game is still loading (its window not
    /// responding: VPX builds a big table with a frozen window) the clock waits, so the delay counts from a table that
    /// is up and has had time to light, not from its loading screen.
    /// </summary>
    public void Tick(bool loading = false)
    {
        if (Done || !_started) return;
        if (loading)
        {
            if (_clock.IsRunning) { _clock.Stop(); _loadingFrom = DateTime.Now; }
            return;
        }
        if (!_clock.IsRunning)
        {
            _clock.Start();
            if (_loadingFrom is { } from) Log.Info($"capture {_game.Name}: waited {(DateTime.Now - from).TotalSeconds:0.0} s for the table to load");
            _loadingFrom = null;
        }
        if (_clock.Elapsed.TotalSeconds < _times[_next]) return;
        foreach (var (type, screen, _) in _targets)
        {
            var b = screen.Bounds;
            // Only a screen the game covers: its window belongs to a process started for this launch (the game, or one
            // it started, like a B2S backglass). A table with no backglass leaves that monitor to the desktop or
            // whatever app was there, and that must never be captured.
            var owner = _platform.WindowProcessStartedAt(b.x + b.w / 2, b.y + b.h / 2);
            if (owner == null || owner < _launchedAt) continue;
            var px = _platform.CaptureScreen(b.x, b.y, b.w, b.h);
            if (px == null) continue;
            double score = Score(px, needColor: type != MediaTypes.ScoreDisplay);
            if (score <= 0)
            {
                var (mean, sd, color) = Stats(px);
                // A dark, muted table (Dark Chaos: color ~29) never reaches the color bar; loading screens stay under ~23.
                // Kept as a fallback, used only if no frame of this screen passes.
                bool fallback = type != MediaTypes.ScoreDisplay && mean >= 14 && sd >= 10 && color >= 25;
                Log.Info($"capture {_game.Name} {MediaTypes.Text(type)} at {_times[_next]} s: {(fallback ? "kept as a fallback" : "not used")} (brightness {mean:0}, detail {sd:0}, color {color:0})");
                double fs = sd + mean * 0.2 + color * 0.5;
                if (fallback && (!_fallback.TryGetValue(type, out var f) || fs >= f.Score)) _fallback[type] = (fs, px);
            }
            if (score > 0 && (!_best.TryGetValue(type, out var cur) || score >= cur.Score)) _best[type] = (score, px);
        }
        if (++_next >= _times.Length) Finish();
    }

    /// <summary>
    /// The game ended (or all frames are taken): save what was good enough, off the UI thread. Returns the screens
    /// that get a picture (empty if it was finished before).
    /// </summary>
    public List<string> Finish()
    {
        if (Done) return _saving;
        Done = true;
        foreach (var (type, f) in _fallback)
            if (!_best.ContainsKey(type)) { _best[type] = f; Log.Info($"capture {_game.Name}: {MediaTypes.Text(type)} uses a darker frame (none passed the usual check)"); }
        var work = _targets.Where(t => _best.ContainsKey(t.Type)).Select(t => (t.Type, t.Screen.Bounds.w, t.Screen.Bounds.h, t.Screen.Rotation, t.Path, _best[t.Type].Pixels)).ToList();
        var missed = _targets.Where(t => !_best.ContainsKey(t.Type)).Select(t => t.Type).ToList();
        if (missed.Count > 0) Log.Info($"capture {_game.Name}: no usable frame for {string.Join(", ", missed)} (black, flat or not reached)");
        _saving = work.Select(w => w.Type).ToList();
        if (work.Count == 0) return _saving;
        var name = _game.Name;
        Task.Run(() =>
        {
            foreach (var (type, w, h, rotation, path, pixels) in work)
            {
                try
                {
                    Save(pixels, w, h, rotation, path);
                    Log.Info($"captured {MediaTypes.Text(type)} still for {name}");
                }
                catch (Exception e) { Log.Warn($"capture {name} {MediaTypes.Text(type)} failed: {e.Message}"); }
            }
            CapturesSaved = true;
        });
        return _saving;
    }

    List<string> _saving = new();

    /// <summary>Stops this capture without saving anything (the user took the pictures by hand).</summary>
    public void Cancel()
    {
        if (!Done) Log.Info($"capture {_game.Name}: planned capture dropped, the pictures were taken by hand");
        Done = true;
    }

    /// <summary>
    /// The capture key: one frame of every screen the game covers, now, saved over the game's pictures. Frames that are
    /// black or flat (a screen the game left blank, exclusive full screen) are not kept. Returns the screen types kept
    /// and the ones that were blank, for the note shown back on the wheel.
    /// </summary>
    public static (List<string> Kept, List<string> Blank) TakeNow(IPlatform platform, Library lib, Game game, IEnumerable<Screen> screens, DateTime launchedAt)
    {
        var blank = new List<string>();
        var work = new List<(string Type, int W, int H, int Rotation, string Path, byte[] Pixels)>();
        foreach (var s in screens)
        {
            var type = TypeOf(s.Role);
            var b = s.Bounds;
            var owner = platform.WindowProcessStartedAt(b.x + b.w / 2, b.y + b.h / 2);
            if (owner == null || owner < launchedAt || lib.CapturePath(game, type) is not { } path) continue;
            var px = platform.CaptureScreen(b.x, b.y, b.w, b.h);
            if (px == null) continue;
            var (mean, sd, _) = Stats(px);
            if (sd < 10 || (mean < 14 && type != MediaTypes.ScoreDisplay)) { Log.Info($"capture key {game.Name} {MediaTypes.Text(type)}: black or flat, not kept"); blank.Add(type); continue; }
            work.Add((type, b.w, b.h, s.Rotation, path, px));
        }
        Log.Info($"capture key for {game.Name}: {(work.Count == 0 ? "nothing usable" : string.Join(", ", work.Select(w => w.Type)))}");
        var kept = work.Select(w => w.Type).ToList();
        if (work.Count == 0) return (kept, blank);
        var name = game.Name;
        Task.Run(() =>
        {
            foreach (var (type, w, h, rotation, path, pixels) in work)
            {
                try { Save(pixels, w, h, rotation, path); Log.Info($"captured {MediaTypes.Text(type)} still for {name} (capture key)"); }
                catch (Exception e) { Log.Warn($"capture {name} {MediaTypes.Text(type)} failed: {e.Message}"); }
            }
            CapturesSaved = true;
        });
        return (kept, blank);
    }

    /// <summary>Set by the saving thread; the UI clears media lookups when it sees it.</summary>
    public static volatile bool CapturesSaved;

    // Sampled pixels: frames that are almost black, almost flat or almost grey score 0 (black exclusive full screen, and
    // loading screens, which are grey: VPX's "Preparing" screen); otherwise more detail, color and brightness score higher.
    // Color is the Hasler–Süsstrunk measure: about 0 for grey, ~23 for the loading screen (its logo), 50+ for a playfield, backglass or score display.
    internal static double Score(byte[] bgra, bool needColor)
    {
        var (mean, sd, color) = Stats(bgra);
        // score displays may be plain grey or white, and mostly black around their digits (Vector: brightness 10, detail 25)
        if (sd < 10 || (needColor && (mean < 14 || color < 35))) return 0;
        return sd + mean * 0.2 + color * 0.5;
    }

    /// <summary>Brightness (mean luma), detail (its spread) and colorfulness of sampled pixels.</summary>
    internal static (double Mean, double Sd, double Color) Stats(byte[] bgra)
    {
        long n = 0; double sum = 0, sum2 = 0, rg = 0, rg2 = 0, yb = 0, yb2 = 0;
        for (int i = 0; i + 3 < bgra.Length; i += 4 * 61)
        {
            double b = bgra[i], g = bgra[i + 1], r = bgra[i + 2];
            double y = 0.114 * b + 0.587 * g + 0.299 * r;
            sum += y; sum2 += y * y;
            double a = r - g, c = 0.5 * (r + g) - b;
            rg += a; rg2 += a * a; yb += c; yb2 += c * c;
            n++;
        }
        if (n == 0) return (0, 0, 0);
        double mean = sum / n, sd = Math.Sqrt(Math.Max(0, sum2 / n - mean * mean));
        double mrg = rg / n, myb = yb / n;
        double color = Math.Sqrt(Math.Max(0, rg2 / n - mrg * mrg) + Math.Max(0, yb2 / n - myb * myb)) + 0.3 * Math.Sqrt(mrg * mrg + myb * myb);
        return (mean, sd, color);
    }

    internal static void Save(byte[] bgra, int w, int h, int rotation, string path)
    {
        using var raw = new SKBitmap(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Opaque));
        System.Runtime.InteropServices.Marshal.Copy(bgra, 0, raw.GetPixels(), Math.Min(bgra.Length, raw.ByteCount));
        // The screen shows our canvas turned by `rotation`; turn the frame back so it is stored upright.
        int back = (360 - rotation % 360) % 360;
        bool swap = back % 180 != 0;
        using var upright = new SKBitmap(new SKImageInfo(swap ? h : w, swap ? w : h, SKColorType.Bgra8888, SKAlphaType.Opaque));
        using (var c = new SKCanvas(upright))
        {
            switch (back)
            {
                case 90: c.Translate(h, 0); break;
                case 180: c.Translate(w, h); break;
                case 270: c.Translate(0, w); break;
            }
            c.RotateDegrees(back);
            using var img = SKImage.FromBitmap(raw);
            c.DrawImage(img, 0, 0, new SKSamplingOptions(SKFilterMode.Nearest));
        }
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + ".tmp";
        using (var img = SKImage.FromBitmap(upright))
        using (var data = img.Encode(SKEncodedImageFormat.Png, 90))
        using (var f = File.Create(tmp))
            data.SaveTo(f);
        File.Move(tmp, path, overwrite: true);
    }
}
