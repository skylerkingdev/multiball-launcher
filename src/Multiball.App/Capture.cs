using System.Diagnostics;
using Multiball.Core;
using Multiball.Platform;
using SkiaSharp;

namespace Multiball.App;

/// <summary>
/// Captures stills of a running game (R-LIB-4): after the list's CaptureDelay, three frames 3 s apart from each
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
    int _next;
    public bool Done { get; private set; }

    public CaptureJob(IPlatform platform, Library lib, Game game, IEnumerable<Screen> screens, double delay)
    {
        _platform = platform;
        _game = game;
        var needed = lib.CaptureNeeded(game);
        _targets = screens.Select(s => (Type: TypeOf(s.Role), Screen: s))
            .Where(t => needed.Contains(t.Type))
            .Select(t => (t.Type, t.Screen, lib.CapturePath(game, t.Type)!)).ToList();
        _times = new[] { delay, delay + 3, delay + 6 };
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
            var px = _platform.CaptureScreen(b.x, b.y, b.w, b.h);
            if (px == null) continue;
            double score = Score(px);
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

    // Sampled luminance: frames that are almost black or almost flat (loading screens, black exclusive full screen)
    // score 0; otherwise more detail and some brightness score higher.
    static double Score(byte[] bgra)
    {
        long n = 0; double sum = 0, sum2 = 0;
        for (int i = 0; i + 3 < bgra.Length; i += 4 * 61)
        {
            double y = 0.114 * bgra[i] + 0.587 * bgra[i + 1] + 0.299 * bgra[i + 2];
            sum += y; sum2 += y * y; n++;
        }
        if (n == 0) return 0;
        double mean = sum / n, sd = Math.Sqrt(Math.Max(0, sum2 / n - mean * mean));
        if (mean < 14 || sd < 10) return 0;
        return sd + mean * 0.2;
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
