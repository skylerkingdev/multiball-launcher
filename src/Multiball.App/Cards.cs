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

    static SKColor Hue(string seed, float sat, float light)
    {
        uint h = 2166136261;
        foreach (var c in seed.ToLowerInvariant()) h = (h ^ c) * 16777619;
        return SKColor.FromHsl(h % 360, sat, light);
    }

    /// <summary>A card for a whole screen: title, a details line, and a small footer (the list).</summary>
    public static SKBitmap Screen(int w, int h, string title, string? details, string? footer, bool dmd)
    {
        var bmp = new SKBitmap(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Unpremul));
        using var c = new SKCanvas(bmp);
        var accent = Hue(title, dmd ? 100 : 55, dmd ? 55 : 45);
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
                    new[] { Hue(title, 45, 22), new SKColor(10, 10, 14) }, SKShaderTileMode.Clamp),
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
