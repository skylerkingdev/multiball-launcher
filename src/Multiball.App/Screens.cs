using System.Collections.Concurrent;
using SDL;
using SkiaSharp;
using static SDL.SDL3;

namespace Multiball.App;

unsafe sealed class Tex
{
    public SDL_Texture* Ptr;
    public int W, H;
    public long LastUsed;
    public long Bytes => (long)W * H * 4;
}

/// <summary>The third screen shows a table's score display: a dot-matrix display on many tables, reels or digits on others.</summary>
enum Role { Playfield, Backglass, ScoreDisplay }

static class RoleText
{
    /// <summary>A screen's role as it is written for people: "Playfield", "Backglass", "Score display".</summary>
    public static string Text(this Role r) => r == Role.ScoreDisplay ? "Score display" : r.ToString();
}

unsafe sealed class Screen
{
    public Role Role;
    public SDL_Window* Window;
    public SDL_Renderer* Renderer;
    public IntPtr Hwnd;
    public SDL_Rect Bounds;
    public int Rotation; // degrees; the canvas is drawn upright, then turned onto the window
    public int OutW, OutH, CanvasW, CanvasH;
    public SDL_Texture* Canvas;
    public string DisplayName = "";
    public readonly Dictionary<string, Tex?> Textures = new();
    public long TextureBytes;
    /// <summary>GPU memory for cached images on this screen; the least recently drawn go first beyond it.</summary>
    public long TextureBudget => Role == Role.Playfield ? 700L << 20 : 250L << 20;

    public static Screen Create(Role role, SDL_Rect bounds, string displayName, int rotation, bool windowed)
    {
        var s = new Screen { Role = role, Bounds = bounds, Rotation = rotation, DisplayName = displayName };
        var flags = windowed ? SDL_WindowFlags.SDL_WINDOW_RESIZABLE : SDL_WindowFlags.SDL_WINDOW_BORDERLESS;
        s.Window = SDL_CreateWindow($"Multiball Launcher {role}", bounds.w, bounds.h, flags | SDL_WindowFlags.SDL_WINDOW_HIDDEN);
        if (s.Window == null) throw new Exception("SDL_CreateWindow: " + SDL_GetError());
        SDL_SetWindowPosition(s.Window, bounds.x, bounds.y);
        s.Renderer = SDL_CreateRenderer(s.Window, (Utf8String)null);
        if (s.Renderer == null) throw new Exception("SDL_CreateRenderer: " + SDL_GetError());
        // Only the playfield paces the loop: waiting for the 60 Hz screens too would hold a 120 Hz playfield at 60.
        SDL_SetRenderVSync(s.Renderer, role == Role.Playfield ? 1 : 0);
        s.Hwnd = SDL_GetPointerProperty(SDL_GetWindowProperties(s.Window), "SDL.window.win32.hwnd", IntPtr.Zero);
        SDL_ShowWindow(s.Window);
        s.UpdateSize();
        return s;
    }

    public void UpdateSize()
    {
        if (Renderer == null) return;
        int w, h;
        SDL_GetCurrentRenderOutputSize(Renderer, &w, &h);
        OutW = w; OutH = h;
        bool turned = Rotation % 180 != 0;
        int cw = turned ? h : w, ch = turned ? w : h;
        if (Canvas != null && (cw != CanvasW || ch != CanvasH)) { SDL_DestroyTexture(Canvas); Canvas = null; }
        CanvasW = cw; CanvasH = ch;
        if (Canvas == null)
            Canvas = SDL_CreateTexture(Renderer, SDL_PixelFormat.SDL_PIXELFORMAT_ABGR8888, SDL_TextureAccess.SDL_TEXTUREACCESS_TARGET, cw, ch);
    }

    public void Begin()
    {
        SDL_SetRenderTarget(Renderer, Canvas);
        SDL_SetRenderDrawColor(Renderer, 0, 0, 0, 255);
        SDL_RenderClear(Renderer);
    }

    public void End()
    {
        SDL_SetRenderTarget(Renderer, null);
        SDL_SetRenderDrawColor(Renderer, 0, 0, 0, 255);
        SDL_RenderClear(Renderer);
        var dst = new SDL_FRect { x = (OutW - CanvasW) / 2f, y = (OutH - CanvasH) / 2f, w = CanvasW, h = CanvasH };
        SDL_RenderTextureRotated(Renderer, Canvas, null, &dst, Rotation, null, SDL_FlipMode.SDL_FLIP_NONE);
        SDL_RenderPresent(Renderer);
    }

    public void Black()
    {
        if (Renderer == null) return;
        SDL_SetRenderTarget(Renderer, null);
        SDL_SetRenderDrawColor(Renderer, 0, 0, 0, 255);
        SDL_RenderClear(Renderer);
        SDL_RenderPresent(Renderer);
    }

    public void Fill(float x, float y, float w, float h, byte r, byte g, byte b, byte a)
    {
        SDL_SetRenderDrawBlendMode(Renderer, SDL_BlendMode.SDL_BLENDMODE_BLEND);
        SDL_SetRenderDrawColor(Renderer, r, g, b, a);
        var rect = new SDL_FRect { x = x, y = y, w = w, h = h };
        SDL_RenderFillRect(Renderer, &rect);
    }

    /// <summary>Until <see cref="Unclip"/>, only this part of the canvas is drawn on.</summary>
    public void Clip(float x, float y, float w, float h)
    {
        var rect = new SDL_Rect { x = (int)x, y = (int)y, w = (int)w, h = (int)h };
        SDL_SetRenderClipRect(Renderer, &rect);
    }
    public void Unclip() => SDL_SetRenderClipRect(Renderer, null);

    // Draws a texture fitted (contain) or filling (cover) the rect.
    public void Draw(Tex t, float x, float y, float w, float h, bool cover = false, byte alpha = 255)
    {
        float s = cover ? Math.Max(w / t.W, h / t.H) : Math.Min(w / t.W, h / t.H);
        float dw = t.W * s, dh = t.H * s;
        SDL_FRect src;
        SDL_FRect dst;
        if (cover)
        {
            float sw = w / s, sh = h / s;
            src = new SDL_FRect { x = (t.W - sw) / 2, y = (t.H - sh) / 2, w = sw, h = sh };
            dst = new SDL_FRect { x = x, y = y, w = w, h = h };
        }
        else
        {
            src = new SDL_FRect { x = 0, y = 0, w = t.W, h = t.H };
            dst = new SDL_FRect { x = x + (w - dw) / 2, y = y + (h - dh) / 2, w = dw, h = dh };
        }
        SDL_SetTextureAlphaMod(t.Ptr, alpha);
        SDL_RenderTexture(Renderer, t.Ptr, &src, &dst);
    }

    public void Show() => SDL_ShowWindow(Window);
    public void Hide() => SDL_HideWindow(Window);

    /// <summary>
    /// Puts the window back on its screen at full size (a game in exclusive full screen may have changed the display
    /// mode and moved or resized our hidden windows) and makes the canvas again for the current output size.
    /// </summary>
    public void Restore()
    {
        SDL_SetWindowPosition(Window, Bounds.x, Bounds.y);
        SDL_SetWindowSize(Window, Bounds.w, Bounds.h);
        SDL_ShowWindow(Window);
        SDL_SyncWindow(Window);
        UpdateSize();
    }

    /// <summary>
    /// A game is running: give back all our video memory (pictures, canvas, the renderer and its swap chain).
    /// Nothing is drawn until CreateRenderer, when the game has ended.
    /// </summary>
    public long ReleaseRenderer()
    {
        if (Renderer == null) return 0;
        long bytes = TextureBytes + (long)CanvasW * CanvasH * 4;
        ImageLoader.DropAll(this);
        if (Canvas != null) { SDL_DestroyTexture(Canvas); Canvas = null; }
        SDL_DestroyRenderer(Renderer);
        Renderer = null;
        return bytes;
    }

    /// <summary>The renderer again after ReleaseRenderer (does nothing if it was never released).</summary>
    public void CreateRenderer()
    {
        if (Renderer != null) return;
        Renderer = SDL_CreateRenderer(Window, (Utf8String)null);
        if (Renderer == null) throw new Exception("SDL_CreateRenderer: " + SDL_GetError());
        SDL_SetRenderVSync(Renderer, Role == Role.Playfield ? 1 : 0);
        UpdateSize();
    }

    /// <summary>After a GPU device reset or loss: new renderer and canvas; all textures must be made again.</summary>
    public void RecreateRenderer()
    {
        if (Renderer == null) return; // released while a game runs: made again when it ends
        ImageLoader.DropAll(this);
        if (Canvas != null) { SDL_DestroyTexture(Canvas); Canvas = null; }
        SDL_DestroyRenderer(Renderer);
        Renderer = SDL_CreateRenderer(Window, (Utf8String)null);
        SDL_SetRenderVSync(Renderer, Role == Role.Playfield ? 1 : 0);
        UpdateSize();
    }
}

// Decodes and scales images on a worker thread; textures are created on the main thread.
unsafe sealed class ImageLoader : IDisposable
{
    readonly BlockingCollection<(Screen screen, string key, Func<SKBitmap?> make)> _requests = new();
    readonly ConcurrentQueue<(Screen screen, string key, SKBitmap? bmp)> _done = new();
    readonly Thread _thread;
    /// <summary>Images drawn and images that failed since the start: a wheel that drew nothing is not a working wheel.</summary>
    public static int Made, NotMade;

    public ImageLoader()
    {
        _thread = new Thread(() =>
        {
            foreach (var r in _requests.GetConsumingEnumerable())
            {
                SKBitmap? bmp = null;
                try { bmp = r.make(); if (bmp != null) Interlocked.Increment(ref Made); }
                catch (Exception e) { Interlocked.Increment(ref NotMade); Multiball.Core.Log.Warn($"image failed {r.key}: {e.Message}"); }
                _done.Enqueue((r.screen, r.key, bmp));
            }
        }) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "images" };
        _thread.Start();
    }

    /// <summary>Frame counter, advanced by Pump; textures remember the frame they were last drawn in.</summary>
    public long Frame { get; private set; }

    readonly HashSet<string> _failed = new();
    /// <summary>True if the image could not be made (unreadable file): draw something else instead.</summary>
    public bool Failed(string path, int maxW, int maxH) => _failed.Any(k => k.StartsWith($"{path}|{maxW}x{maxH}|", StringComparison.Ordinal));

    /// <summary>All textures of a screen are gone (GPU device reset): forget them so they are made again.</summary>
    public static void DropAll(Screen s)
    {
        foreach (var t in s.Textures.Values) if (t != null) SDL_DestroyTexture(t.Ptr);
        s.Textures.Clear();
        s.TextureBytes = 0;
    }

    /// <summary>
    /// A media file scaled to fit. With turn (degrees), an image whose shape does not match the box (landscape on a
    /// portrait canvas or the other way) is turned first: such images were saved the way the rotated screen shows
    /// them (playfield captures are), while the canvas is drawn upright. Returns the texture if ready; otherwise
    /// queues it (once) and returns null.
    /// </summary>
    public Tex? Get(Screen screen, string path, int maxW, int maxH, int turn = 0) =>
        Make(screen, $"{path}|{maxW}x{maxH}|{turn}", () => DecodeScaled(path, maxW, maxH, turn));

    public Tex? Text(Screen screen, string text, float size, SKColor color) =>
        Make(screen, $"text|{size}|{color}|{text}", () => RenderText(text, size, color));

    /// <summary>Any image made on the worker thread (generated cards), cached under key.</summary>
    public Tex? Make(Screen screen, string key, Func<SKBitmap?> make)
    {
        if (screen.Textures.TryGetValue(key, out var t))
        {
            if (t != null) t.LastUsed = Frame;
            return t;
        }
        screen.Textures[key] = null;
        _making++;
        _requests.Add((screen, key, make));
        return null;
    }

    int _making; // main thread only
    /// <summary>Images asked for are still to come: what is on the screens is about to change.</summary>
    public bool Busy => _making > 0;

    /// <summary>Drops every cached image whose key starts with prefix (e.g. a media file that was replaced).</summary>
    public void Forget(Screen screen, string prefix)
    {
        foreach (var key in screen.Textures.Keys.Where(k => k.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).ToList())
        {
            if (screen.Textures[key] is { } t) { SDL_DestroyTexture(t.Ptr); screen.TextureBytes -= t.Bytes; }
            screen.Textures.Remove(key);
        }
        _failed.RemoveWhere(k => k.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)); // the new file gets its chance
    }

    // Upload a few finished images per frame so a burst never stalls a frame; then keep each screen in its budget.
    public void Pump(IEnumerable<Screen> screens, int max = 6)
    {
        Frame++;
        for (int i = 0; i < max && _done.TryDequeue(out var d); i++)
        {
            _making--;
            if (d.bmp == null) { _failed.Add(d.key); continue; }
            if (!d.screen.Textures.ContainsKey(d.key)) { d.bmp.Dispose(); continue; } // dropped meanwhile (device reset)
            using var bmp = d.bmp;
            var tex = SDL_CreateTexture(d.screen.Renderer, SDL_PixelFormat.SDL_PIXELFORMAT_ABGR8888, SDL_TextureAccess.SDL_TEXTUREACCESS_STATIC, bmp.Width, bmp.Height);
            SDL_UpdateTexture(tex, null, bmp.GetPixels(), bmp.RowBytes);
            SDL_SetTextureBlendMode(tex, SDL_BlendMode.SDL_BLENDMODE_BLEND);
            SDL_SetTextureScaleMode(tex, SDL_ScaleMode.SDL_SCALEMODE_LINEAR);
            var t = new Tex { Ptr = tex, W = bmp.Width, H = bmp.Height, LastUsed = Frame };
            // Asked for twice (dropped and asked for again before the first was ready): the later one takes its place.
            if (d.screen.Textures[d.key] is { } first) { SDL_DestroyTexture(first.Ptr); d.screen.TextureBytes -= first.Bytes; }
            d.screen.Textures[d.key] = t;
            d.screen.TextureBytes += t.Bytes;
        }
        foreach (var s in screens)
        {
            if (s.TextureBytes <= s.TextureBudget) continue;
            // Oldest first, never anything drawn in the last second.
            foreach (var (key, t) in s.Textures.Where(kv => kv.Value != null && kv.Value.LastUsed < Frame - 120)
                         .OrderBy(kv => kv.Value!.LastUsed).Select(kv => (kv.Key, kv.Value!)).ToList())
            {
                SDL_DestroyTexture(t.Ptr);
                s.TextureBytes -= t.Bytes;
                s.Textures.Remove(key);
                if (s.TextureBytes <= s.TextureBudget * 3 / 4) break;
            }
        }
    }

    static SKBitmap? DecodeScaled(string path, int maxW, int maxH, int turn = 0)
    {
        using var decoded = DecodeFile(path);
        if (decoded == null) return null;
        bool mismatch = (decoded.Width > decoded.Height) != (maxW > maxH) && decoded.Width != decoded.Height;
        using var turned = turn % 180 != 0 && mismatch ? Turn(decoded, turn) : null;
        var src = turned ?? decoded;
        float s = Math.Min(1f, Math.Min((float)maxW / src.Width, (float)maxH / src.Height));
        var info = new SKImageInfo(Math.Max(1, (int)(src.Width * s)), Math.Max(1, (int)(src.Height * s)), SKColorType.Rgba8888, SKAlphaType.Unpremul);
        return src.Resize(info, new SKSamplingOptions(SKCubicResampler.Mitchell));
    }

    /// <summary>An image file, read through .NET (any characters in its path; a file being written is shared).</summary>
    public static SKBitmap? DecodeFile(string path)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return SKBitmap.Decode(file);
    }

    /// <summary>The bitmap turned clockwise by degrees (90, 180 or 270).</summary>
    public static SKBitmap Turn(SKBitmap src, int degrees)
    {
        degrees = ((degrees % 360) + 360) % 360;
        bool swap = degrees % 180 != 0;
        int w = src.Width, h = src.Height;
        var dst = new SKBitmap(new SKImageInfo(swap ? h : w, swap ? w : h, src.ColorType, src.AlphaType));
        using var c = new SKCanvas(dst);
        c.Clear(SKColors.Transparent);
        switch (degrees)
        {
            case 90: c.Translate(h, 0); break;
            case 180: c.Translate(w, h); break;
            case 270: c.Translate(0, w); break;
        }
        c.RotateDegrees(degrees);
        using var img = SKImage.FromBitmap(src);
        c.DrawImage(img, 0, 0, new SKSamplingOptions(SKFilterMode.Nearest));
        return dst;
    }

    static SKBitmap RenderText(string text, float size, SKColor color)
    {
        // Runs of text in the first font that has their characters (Segoe UI has no ★, game names can have anything).
        var main = SKTypeface.FromFamilyName("Segoe UI", SKFontStyle.Bold);
        using var probe = new SKFont(main, size);
        var runs = new List<(string Text, SKFont Font)>();
        try
        {
            var sb = new System.Text.StringBuilder();
            SKTypeface? current = null;
            for (int i = 0; i < text.Length; i += char.IsSurrogatePair(text, i) ? 2 : 1)
            {
                int cp = char.ConvertToUtf32(text, i);
                var face = probe.ContainsGlyph(cp) || char.IsWhiteSpace(text, i) ? main
                    : SKFontManager.Default.MatchCharacter("Segoe UI", SKFontStyle.Bold, null, cp) ?? main;
                if (current != null && face != current && sb.Length > 0)
                {
                    runs.Add((sb.ToString(), new SKFont(current, size)));
                    sb.Clear();
                }
                current = face;
                sb.Append(char.ConvertFromUtf32(cp));
            }
            if (sb.Length > 0) runs.Add((sb.ToString(), new SKFont(current ?? main, size)));
            using var paint = new SKPaint { Color = color, IsAntialias = true };
            float w = runs.Sum(r => r.Font.MeasureText(r.Text));
            var bmp = new SKBitmap(new SKImageInfo(Math.Max(1, (int)Math.Ceiling(w) + 8), (int)Math.Ceiling(size * 1.4f), SKColorType.Rgba8888, SKAlphaType.Unpremul));
            using var canvas = new SKCanvas(bmp);
            canvas.Clear(SKColors.Transparent);
            float x = 4;
            foreach (var (t, f) in runs)
            {
                canvas.DrawText(t, x, size * 1.05f, SKTextAlign.Left, f, paint);
                x += f.MeasureText(t);
            }
            return bmp;
        }
        finally { foreach (var r in runs) r.Font.Dispose(); }
    }

    public void Dispose() => _requests.CompleteAdding();
}
