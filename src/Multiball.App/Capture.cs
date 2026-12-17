using System.Diagnostics;
using Multiball.Core;
using Multiball.Platform;
using SkiaSharp;

namespace Multiball.App;

/// <summary>
/// Captures stills of a running game (R-LIB-4): after the list's CaptureDelay, five frames over 20 s from each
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
    readonly Stopwatch _clock = new();
    readonly DateTime _launchedAt;
    int _next;
    public bool Done { get; private set; }

    public CaptureJob(IPlatform platform, Library lib, Game game, IEnumerable<Screen> screens, double delay)
    {
        _platform = platform;
        _game = game;
        _launchedAt = DateTime.Now.AddSeconds(-2);
        var needed = lib.CaptureNeeded(game);
        _targets = screens.Select(s => (Type: TypeOf(s.Role), Screen: s))
            .Where(t => needed.Contains(t.Type))
            .Select(t => (t.Type, t.Screen, lib.CapturePath(game, t.Type)!)).ToList();
        // Spread over 20 s so a table that is still loading at the first frame (a grey loading screen, scored 0) still
        // gives a real one later.
        _times = new[] { delay, delay + 4, delay + 8, delay + 14, delay + 20 };
        Done = _targets.Count == 0;
    }

    static string TypeOf(Role r) => r switch { Role.Playfield => MediaTypes.Playfield, Role.Backglass => MediaTypes.Backglass, _ => MediaTypes.Dmd };

    /// <summary>The game window is up: start the clock.</summary>
    public void Start()
    {
        if (Done) return;
        _clock.Restart();
        Log.Info($"capture planned for {_game.Name}: {string.Join(", ", _targets.Select(t => t.Type))} after {_times[0]} s");
    }

    /// <summary>Call while the game runs; takes a frame when one is due.</summary>
    public void Tick()
    {
        if (Done || !_clock.IsRunning || _clock.Elapsed.TotalSeconds < _times[_next]) return;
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
            double score = Score(px, needColor: type != MediaTypes.Dmd);
            if (score > 0 && (!_best.TryGetValue(type, out var cur) || score >= cur.Score)) _best[type] = (score, px);
        }
        if (++_next >= _times.Length) Finish();
    }

    /// <summary>The game ended (or all frames are taken): save what was good enough, off the UI thread.</summary>
    public void Finish(Action? saved = null)
    {
        if (Done) return;
        Done = true;
        var work = _targets.Where(t => _best.ContainsKey(t.Type)).Select(t => (t.Type, t.Screen.Bounds.w, t.Screen.Bounds.h, t.Screen.Rotation, t.Path, _best[t.Type].Pixels)).ToList();
        var missed = _targets.Where(t => !_best.ContainsKey(t.Type)).Select(t => t.Type).ToList();
        if (missed.Count > 0) Log.Info($"capture {_game.Name}: no usable frame for {string.Join(", ", missed)} (black, flat or not reached)");
        if (work.Count == 0) return;
        var name = _game.Name;
        Task.Run(() =>
        {
            foreach (var (type, w, h, rotation, path, pixels) in work)
            {
                try
                {
                    Save(pixels, w, h, rotation, path);
                    Log.Info($"captured {type} still for {name}");
                }
                catch (Exception e) { Log.Warn($"capture {name} {type} failed: {e.Message}"); }
            }
            CapturesSaved = true;
        });
    }

    /// <summary>Set by the saving thread; the UI clears media lookups when it sees it.</summary>
    public static volatile bool CapturesSaved;

    // Sampled pixels: frames that are almost black, almost flat or almost grey score 0 (black exclusive full screen, and
    // loading screens, which are grey: VPX's "Preparing" screen); otherwise more detail, color and brightness score higher.
    // Color is the Hasler–Süsstrunk measure: about 0 for grey, ~23 for the loading screen (its logo), 50+ for a playfield, backglass or DMD.
    internal static double Score(byte[] bgra, bool needColor)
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
        if (n == 0) return 0;
        double mean = sum / n, sd = Math.Sqrt(Math.Max(0, sum2 / n - mean * mean));
        double mrg = rg / n, myb = yb / n;
        double color = Math.Sqrt(Math.Max(0, rg2 / n - mrg * mrg) + Math.Max(0, yb2 / n - myb * myb)) + 0.3 * Math.Sqrt(mrg * mrg + myb * myb);
        if (mean < 14 || sd < 10 || (needColor && color < 35)) return 0; // DMDs may be plain grey or white
        return sd + mean * 0.2 + color * 0.5;
    }

    static void Save(byte[] bgra, int w, int h, int rotation, string path)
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
