using SkiaSharp;

namespace Multiball.App;

/// <summary>
/// Generated images for games without media: a card per screen in the built-in look, and a title plate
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

    /// <summary>The look's color: a playlist's own color ("#rrggbb", set in the companion), else near black.</summary>
    public static SKColor ThemeColor(string? color) =>
        color != null && SKColor.TryParse(color, out var c) ? c : new SKColor(46, 46, 54);

    /// <summary>The generated wheel: a round badge with a ring in the kind's color and the title in the middle.</summary>
    public static SKBitmap WheelBadge(int size, string title, string? details, SKColor color)
    {
        var bmp = new SKBitmap(new SKImageInfo(size, size, SKColorType.Rgba8888, SKAlphaType.Premul));
        using var c = new SKCanvas(bmp);
        c.Clear(SKColors.Transparent);
        float cx = size / 2f, r = size * 0.47f, ring = size * 0.026f;
        c.Save();
        c.ClipRoundRect(new SKRoundRect(new SKRect(cx - r, cx - r, cx + r, cx + r), r, r), antialias: true);
        color.ToHsl(out var hh, out var ss, out _);
        using (var fill = new SKPaint
        {
            Shader = SKShader.CreateRadialGradient(new SKPoint(cx, cx * 0.8f), r * 1.15f,
                new[] { SKColor.FromHsl(hh, Math.Min(ss, 45), 20), new SKColor(10, 10, 14) }, SKShaderTileMode.Clamp),
        })
            c.DrawRect(0, 0, size, size, fill);
        c.Restore();
        using (var outer = new SKPaint { Color = color, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = ring })
            c.DrawCircle(cx, cx, r - ring / 2, outer);
        using (var inner = new SKPaint { Color = new SKColor(0, 0, 0, 120), IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = size * 0.006f })
            c.DrawCircle(cx, cx, r - ring - size * 0.003f, inner);
        float tw = r * 1.42f, tx = cx - tw / 2;
        float bottom = DrawWrapped(c, title, Bold, SKColors.White, tx, cx - r * 0.52f, tw, r * 0.86f, 3, center: true, middle: true);
        using var line = new SKPaint { Color = color.WithAlpha(210), StrokeWidth = size * 0.006f, IsAntialias = true };
        c.DrawLine(cx - r * 0.28f, bottom + r * 0.08f, cx + r * 0.28f, bottom + r * 0.08f, line);
        if (details != null) DrawWrapped(c, details, Regular, new SKColor(200, 200, 208), tx + tw * 0.1f, bottom + r * 0.14f, tw * 0.8f, r * 0.13f, 1, center: true);
        return bmp;
    }

    public static readonly SKColor MarkColor = new(243, 178, 60);

    /// <summary>PinBot's icon (src/pinbot.svg there), for a table with a competition.</summary>
    public static SKBitmap CompetitionMark(int size)
    {
        var bmp = new SKBitmap(new SKImageInfo(size, size, SKColorType.Rgba8888, SKAlphaType.Premul));
        using var c = new SKCanvas(bmp);
        c.Clear(SKColors.Transparent);
        c.Scale(size / 64f);
        using var p = new SKPaint { IsAntialias = true };
        void Circle(float x, float y, float r, SKColor color) { p.Color = color; c.DrawCircle(x, y, r, p); }
        SKColor dark = new(18, 18, 24), orange = new(235, 110, 40);
        p.Color = dark;
        c.DrawRoundRect(0, 0, 64, 64, 14, 14, p);
        p.Color = MarkColor;
        c.DrawRect(30.5f, 13, 3, 9, p);
        Circle(32, 12, 5, orange);
        Circle(11.5f, 38, 4, MarkColor);
        Circle(52.5f, 38, 4, MarkColor);
        Circle(32, 38, 18, new(233, 233, 240));
        p.Color = dark;
        c.DrawRoundRect(18.5f, 32, 27, 13, 6.5f, 6.5f, p);
        Circle(25.5f, 38.5f, 3.6f, orange);
        Circle(38.5f, 38.5f, 3.6f, orange);
        Circle(24, 27, 3, SKColors.White);
        return bmp;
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
    public static SKBitmap Screen(int w, int h, string title, string? details, string? footer, bool scoreDisplay, SKColor? kind = null)
    {
        var bmp = new SKBitmap(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Unpremul));
        using var c = new SKCanvas(bmp);
        var accent = kind ?? Hue(title, scoreDisplay ? 100 : 55, scoreDisplay ? 55 : 45);
        if (scoreDisplay)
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
        var titleColor = scoreDisplay ? accent : SKColors.White;
        float titleBottom = DrawWrapped(c, title, Bold, titleColor, margin, h * (scoreDisplay ? 0.12f : 0.22f), w - 2 * margin, h * (scoreDisplay ? 0.56f : 0.38f), 3, center: true);
        if (!string.IsNullOrEmpty(details))
            DrawWrapped(c, details, Regular, scoreDisplay ? accent.WithAlpha(210) : new SKColor(215, 215, 220), margin, Math.Max(titleBottom, h * 0.66f) + h * 0.01f,
                w - 2 * margin, h * 0.12f, 1, center: true);
        if (!string.IsNullOrEmpty(footer) && !scoreDisplay)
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

    public static List<string> Wrap(SKFont font, string text, float width)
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
