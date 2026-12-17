using Multiball.Core;
using SkiaSharp;

namespace Multiball.App;

/// <summary>
/// Generated images for games without media (R-LIB-7): a card per screen in the built-in look, and a title plate
/// for the wheel. Colors come from the title, so each game keeps its own look.
/// </summary>
static class Cards
{
    static readonly SKTypeface Bold = SKTypeface.FromFamilyName("Segoe UI", SKFontStyle.Bold);
    static readonly SKTypeface Regular = SKTypeface.FromFamilyName("Segoe UI", SKFontStyle.Normal);

    static SKColor Dark(SKColor c)
    {
        c.ToHsl(out var h, out var s, out _);
        return SKColor.FromHsl(h, Math.Min(s, 40), 20);
    }

    static SKColor Hue(string seed, float sat, float light)
    {
        uint h = 2166136261;
        foreach (var c in seed.ToLowerInvariant()) h = (h ^ c) * 16777619;
        return SKColor.FromHsl(h % 360, sat, light);
    }

    /// <summary>
    /// One color per kind of game, so the generated look stays calm and consistent: the era tag of a VPX table
    /// (EM, SS, DMD), else the list. Unknown kinds get a neutral rose.
    /// </summary>
    public static SKColor KindColor(string list, IEnumerable<string> tags)
    {
        foreach (var t in tags)
        {
            if (t.Equals("EM", StringComparison.OrdinalIgnoreCase)) return new SKColor(214, 160, 76);
            if (t.Equals("SS", StringComparison.OrdinalIgnoreCase)) return new SKColor(64, 172, 190);
            if (t.Equals("DMD", StringComparison.OrdinalIgnoreCase)) return new SKColor(235, 112, 44);
        }
        return list.ToLowerInvariant() switch
        {
            "pinball-fx" => new SKColor(74, 132, 232),
            "pinball-fx-midnight" => new SKColor(152, 96, 222),
            "pinball-fx-classic" => new SKColor(92, 182, 112),
            _ => new SKColor(206, 96, 146),
        };
    }

    /// <summary>
    /// The generated wheel: a round badge with a ring in the kind's color. With a captured playfield, the badge shows a
    /// crop of it just above the flippers and the title on a dark band below; without, the title in the middle.
    /// </summary>
    public static SKBitmap WheelBadge(int size, string title, string? details, SKColor color, string? playfieldCapture, int turn)
    {
        var bmp = new SKBitmap(new SKImageInfo(size, size, SKColorType.Rgba8888, SKAlphaType.Premul));
        using var c = new SKCanvas(bmp);
        c.Clear(SKColors.Transparent);
        float cx = size / 2f, r = size * 0.47f, ring = size * 0.026f;
        using var crop = playfieldCapture != null ? PlayfieldCrop(playfieldCapture, turn) : null;
        c.Save();
        c.ClipRoundRect(new SKRoundRect(new SKRect(cx - r, cx - r, cx + r, cx + r), r, r), antialias: true);
        if (crop != null)
        {
            using (var cropImg = SKImage.FromBitmap(crop)) c.DrawImage(cropImg, new SKRect(cx - r, cx - r, cx + r, cx + r), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None));
            using var shade = new SKPaint
            {
                Shader = SKShader.CreateLinearGradient(new SKPoint(0, cx - r), new SKPoint(0, cx + r),
                    new[] { new SKColor(0, 0, 0, 0), new SKColor(0, 0, 0, 40), new SKColor(0, 0, 0, 225) },
                    new[] { 0f, 0.45f, 0.78f }, SKShaderTileMode.Clamp),
            };
            c.DrawRect(0, 0, size, size, shade);
        }
        else
        {
            color.ToHsl(out var hh, out var ss, out _);
            using var fill = new SKPaint
            {
                Shader = SKShader.CreateRadialGradient(new SKPoint(cx, cx * 0.8f), r * 1.15f,
                    new[] { SKColor.FromHsl(hh, Math.Min(ss, 45), 20), new SKColor(10, 10, 14) }, SKShaderTileMode.Clamp),
            };
            c.DrawRect(0, 0, size, size, fill);
        }
        c.Restore();
        using (var outer = new SKPaint { Color = color, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = ring })
            c.DrawCircle(cx, cx, r - ring / 2, outer);
        using (var inner = new SKPaint { Color = new SKColor(0, 0, 0, 120), IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = size * 0.006f })
            c.DrawCircle(cx, cx, r - ring - size * 0.003f, inner);
        float tw = r * 1.42f, tx = cx - tw / 2;
        if (crop != null)
        {
            float bottom = DrawWrapped(c, title, Bold, SKColors.White, tx, cx + r * 0.30f, tw, r * 0.36f, 2, center: true, middle: true);
            if (details != null) DrawWrapped(c, details, Regular, new SKColor(215, 215, 222), tx + tw * 0.1f, bottom + size * 0.004f, tw * 0.8f, r * 0.11f, 1, center: true);
        }
        else
        {
            float bottom = DrawWrapped(c, title, Bold, SKColors.White, tx, cx - r * 0.52f, tw, r * 0.86f, 3, center: true, middle: true);
            using var line = new SKPaint { Color = color.WithAlpha(210), StrokeWidth = size * 0.006f, IsAntialias = true };
            c.DrawLine(cx - r * 0.28f, bottom + r * 0.08f, cx + r * 0.28f, bottom + r * 0.08f, line);
            if (details != null) DrawWrapped(c, details, Regular, new SKColor(200, 200, 208), tx + tw * 0.1f, bottom + r * 0.14f, tw * 0.8f, r * 0.13f, 1, center: true);
        }
        return bmp;
    }

    /// <summary>
    /// A square from the middle of a captured playfield, just above the flippers, turned upright first (the capture is
    /// saved the way the rotated screen shows it). Null if the file can't be read.
    /// </summary>
    static SKBitmap? PlayfieldCrop(string path, int turn)
    {
        try
        {
            using var decoded = SKBitmap.Decode(path);
            if (decoded == null) return null;
            using var turned = turn % 180 != 0 && decoded.Width > decoded.Height ? ImageLoader.Turn(decoded, turn) : null;
            var src = turned ?? decoded;
            // Centered a little left of the middle: nearly every table has its shooter lane down the right side, so
            // the playing area (and the flippers) sit left of the screen's middle.
            int side = (int)(src.Width * 0.62f);
            int x = Math.Clamp((int)(src.Width * 0.46f) - side / 2, 0, src.Width - side), y = Math.Clamp((int)(src.Height * 0.70f) - side / 2, 0, src.Height - side);
            var outBmp = new SKBitmap(new SKImageInfo(512, 512, SKColorType.Rgba8888, SKAlphaType.Premul));
            using var cc = new SKCanvas(outBmp);
            using var paint = new SKPaint { IsAntialias = true };
            using var img = SKImage.FromBitmap(src);
            cc.DrawImage(img, new SKRect(x, y, x + side, y + side), new SKRect(0, 0, 512, 512), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None), paint);
            return outBmp;
        }
        catch (Exception e) { Log.Warn($"playfield crop of {path}: {e.Message}"); return null; }
    }

    /// <summary>A plain playfield backdrop in the kind's color: a soft glow up top fading to near black, no text.</summary>
    public static SKBitmap Backdrop(int w, int h, SKColor kind)
    {
        var bmp = new SKBitmap(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Premul));
        using var c = new SKCanvas(bmp);
        c.Clear(new SKColor(8, 8, 12));
        kind.ToHsl(out var hh, out var ss, out _);
        using var glow = new SKPaint
        {
            Shader = SKShader.CreateRadialGradient(new SKPoint(w / 2f, h * 0.28f), Math.Max(w, h) * 0.6f,
                new[] { SKColor.FromHsl(hh, Math.Min(ss, 50), 30), new SKColor(8, 8, 12) }, SKShaderTileMode.Clamp),
        };
        c.DrawRect(0, 0, w, h, glow);
        return bmp;
    }

    /// <summary>A card for a whole screen: title, a details line, and a small footer (the list).</summary>
    public static SKBitmap Screen(int w, int h, string title, string? details, string? footer, bool dmd, SKColor? kind = null)
    {
        var bmp = new SKBitmap(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Unpremul));
        using var c = new SKCanvas(bmp);
        var accent = kind ?? Hue(title, dmd ? 100 : 55, dmd ? 55 : 45);
        if (dmd)
        {
            c.Clear(new SKColor(8, 4, 0));
            using var dots = new SKPaint { Color = new SKColor(40, 20, 0), IsAntialias = true };
            float pitch = Math.Max(4, h / 64f);
            for (float y = pitch / 2; y < h; y += pitch)
                for (float x = pitch / 2; x < w; x += pitch) c.DrawCircle(x, y, pitch * 0.32f, dots);
            accent = new SKColor(255, 120, 30);
        }
        else
        {
            using var bg = new SKPaint
            {
                Shader = SKShader.CreateLinearGradient(new SKPoint(0, 0), new SKPoint(w * 0.3f, h),
                    new[] { kind is { } k ? Dark(k) : Hue(title, 45, 22), new SKColor(10, 10, 14) }, SKShaderTileMode.Clamp),
            };
            c.DrawRect(0, 0, w, h, bg);
            using var line = new SKPaint { Color = accent.WithAlpha(200), StrokeWidth = Math.Max(2, Math.Min(w, h) / 120f), IsAntialias = true };
            c.DrawLine(w * 0.12f, h * 0.62f, w * 0.88f, h * 0.62f, line);
        }
        float margin = Math.Min(w, h) * 0.08f;
        var titleColor = dmd ? accent : SKColors.White;
        float titleBottom = DrawWrapped(c, title, Bold, titleColor, margin, h * (dmd ? 0.12f : 0.22f), w - 2 * margin, h * (dmd ? 0.56f : 0.38f), 3, center: true);
        if (!string.IsNullOrEmpty(details))
            DrawWrapped(c, details, Regular, dmd ? accent.WithAlpha(210) : new SKColor(215, 215, 220), margin, Math.Max(titleBottom, h * 0.66f) + h * 0.01f,
                w - 2 * margin, h * 0.12f, 1, center: true);
        if (!string.IsNullOrEmpty(footer) && !dmd)
            DrawWrapped(c, footer, Regular, new SKColor(150, 150, 160), margin, h * 0.86f, w - 2 * margin, h * 0.06f, 1, center: true);
        return bmp;
    }

    /// <summary>A wheel plate: the title on a rounded badge, transparent around it.</summary>
    public static SKBitmap WheelTitle(int size, string title)
    {
        var bmp = new SKBitmap(new SKImageInfo(size, size, SKColorType.Rgba8888, SKAlphaType.Unpremul));
        using var c = new SKCanvas(bmp);
        c.Clear(SKColors.Transparent);
        var rect = new SKRect(size * 0.04f, size * 0.22f, size * 0.96f, size * 0.78f);
        using var fill = new SKPaint { Color = new SKColor(16, 16, 22, 235), IsAntialias = true };
        using var border = new SKPaint { Color = Hue(title, 60, 55), IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = size * 0.02f };
        c.DrawRoundRect(rect, size * 0.08f, size * 0.08f, fill);
        c.DrawRoundRect(rect, size * 0.08f, size * 0.08f, border);
        DrawWrapped(c, title, Bold, SKColors.White, rect.Left + size * 0.06f, rect.Top + size * 0.05f, rect.Width - size * 0.12f, rect.Height - size * 0.1f, 3, center: true, middle: true);
        return bmp;
    }

    /// <summary>Draws text wrapped into at most maxLines inside the box, as large as fits. Returns the bottom.</summary>
    static float DrawWrapped(SKCanvas c, string text, SKTypeface face, SKColor color, float x, float y, float w, float h, int maxLines, bool center, bool middle = false)
    {
        float size = h / Math.Min(maxLines, 1.15f);
        List<string> lines = new() { text };
        using var font = new SKFont(face, size);
        for (; size > 8; size *= 0.92f)
        {
            font.Size = size;
            lines = Wrap(font, text, w);
            if (lines.Count <= maxLines && lines.Count * size * 1.15f <= h && lines.All(l => font.MeasureText(l) <= w)) break;
        }
        using var paint = new SKPaint { Color = color, IsAntialias = true };
        float lineH = size * 1.15f;
        float top = middle ? y + (h - lines.Count * lineH) / 2 : y;
        for (int i = 0; i < lines.Count; i++)
        {
            float lw = font.MeasureText(lines[i]);
            float lx = center ? x + (w - lw) / 2 : x;
            c.DrawText(lines[i], lx, top + i * lineH + size, SKTextAlign.Left, font, paint);
        }
        return top + lines.Count * lineH;
    }

    static List<string> Wrap(SKFont font, string text, float width)
    {
        var lines = new List<string>();
        var current = "";
        foreach (var word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var attempt = current.Length == 0 ? word : current + " " + word;
            if (font.MeasureText(attempt) <= width || current.Length == 0) current = attempt;
            else { lines.Add(current); current = word; }
        }
        if (current.Length > 0) lines.Add(current);
        return lines;
    }
}
