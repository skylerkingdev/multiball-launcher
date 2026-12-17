using System.Collections.Concurrent;
using SDL;
using SkiaSharp;
using static SDL.SDL3;

namespace Multiball.App;

unsafe sealed class Tex
{
    public SDL_Texture* Ptr;
    public int W, H;
}

enum Role { Playfield, Backglass, Dmd }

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

    public static Screen Create(Role role, SDL_Rect bounds, string displayName, int rotation, bool windowed)
    {
        var s = new Screen { Role = role, Bounds = bounds, Rotation = rotation, DisplayName = displayName };
        var flags = windowed ? SDL_WindowFlags.SDL_WINDOW_RESIZABLE : SDL_WindowFlags.SDL_WINDOW_BORDERLESS;
        s.Window = SDL_CreateWindow($"Multiball {role}", bounds.w, bounds.h, flags | SDL_WindowFlags.SDL_WINDOW_HIDDEN);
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
}

// Decodes and scales images on a worker thread; textures are created on the main thread.
unsafe sealed class ImageLoader : IDisposable
{
    readonly BlockingCollection<(Screen screen, string key, Func<SKBitmap?> make)> _requests = new();
    readonly ConcurrentQueue<(Screen screen, string key, SKBitmap? bmp)> _done = new();
    readonly Thread _thread;

    public ImageLoader()
    {
        _thread = new Thread(() =>
        {
            foreach (var r in _requests.GetConsumingEnumerable())
            {
                SKBitmap? bmp = null;
                try { bmp = r.make(); } catch (Exception e) { Multiball.Core.Log.Warn($"image failed {r.key}: {e.Message}"); }
                _done.Enqueue((r.screen, r.key, bmp));
            }
        }) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "images" };
        _thread.Start();
    }

    // Returns the texture if ready; otherwise queues it (once) and returns null.
    public Tex? Get(Screen screen, string path, int maxW, int maxH)
    {
        var key = $"{path}|{maxW}x{maxH}";
        if (screen.Textures.TryGetValue(key, out var t)) return t;
        screen.Textures[key] = null;
        _requests.Add((screen, key, () => DecodeScaled(path, maxW, maxH)));
        return null;
    }

    public Tex? Text(Screen screen, string text, float size, SKColor color)
    {
        var key = $"text|{size}|{color}|{text}";
        if (screen.Textures.TryGetValue(key, out var t)) return t;
        screen.Textures[key] = null;
        _requests.Add((screen, key, () => RenderText(text, size, color)));
        return null;
    }

    // Upload a few finished images per frame so a burst never stalls a frame.
    public void Pump(int max = 6)
    {
        for (int i = 0; i < max && _done.TryDequeue(out var d); i++)
        {
            if (d.bmp == null) continue;
            using var bmp = d.bmp;
            var tex = SDL_CreateTexture(d.screen.Renderer, SDL_PixelFormat.SDL_PIXELFORMAT_ABGR8888, SDL_TextureAccess.SDL_TEXTUREACCESS_STATIC, bmp.Width, bmp.Height);
            SDL_UpdateTexture(tex, null, bmp.GetPixels(), bmp.RowBytes);
            SDL_SetTextureBlendMode(tex, SDL_BlendMode.SDL_BLENDMODE_BLEND);
            SDL_SetTextureScaleMode(tex, SDL_ScaleMode.SDL_SCALEMODE_LINEAR);
            d.screen.Textures[d.key] = new Tex { Ptr = tex, W = bmp.Width, H = bmp.Height };
        }
    }

    static SKBitmap? DecodeScaled(string path, int maxW, int maxH)
    {
        using var src = SKBitmap.Decode(path);
        if (src == null) return null;
        float s = Math.Min(1f, Math.Min((float)maxW / src.Width, (float)maxH / src.Height));
        var info = new SKImageInfo(Math.Max(1, (int)(src.Width * s)), Math.Max(1, (int)(src.Height * s)), SKColorType.Rgba8888, SKAlphaType.Unpremul);
        return src.Resize(info, new SKSamplingOptions(SKCubicResampler.Mitchell));
    }

    static SKBitmap RenderText(string text, float size, SKColor color)
    {
        using var font = new SKFont(SKTypeface.FromFamilyName("Segoe UI", SKFontStyle.Bold), size);
        using var paint = new SKPaint { Color = color, IsAntialias = true };
        float w = font.MeasureText(text);
        var bmp = new SKBitmap(new SKImageInfo(Math.Max(1, (int)Math.Ceiling(w) + 8), (int)Math.Ceiling(size * 1.4f), SKColorType.Rgba8888, SKAlphaType.Unpremul));
        using var canvas = new SKCanvas(bmp);
        canvas.Clear(SKColors.Transparent);
        canvas.DrawText(text, 4, size * 1.05f, SKTextAlign.Left, font, paint);
        return bmp;
    }

    public void Dispose() => _requests.CompleteAdding();
}
