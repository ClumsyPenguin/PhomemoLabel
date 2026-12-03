using QRCoder;
using SkiaSharp;

namespace PhomemoLabel.Printing;

/// <summary>1-bit raster of a label. <see cref="Rows"/> is packed MSB first, 1 = black.</summary>
public sealed record LabelRaster(int Width, int Height, byte[] Packed, byte[] PreviewPng)
{
    public int BytesPerRow => Width / 8;
}

public static class LabelRenderer
{
    public static LabelRaster Render(LabelSettings s)
    {
        int w = Math.Max(8, s.WidthDots), h = Math.Max(8, s.HeightDots);
        using var bmp = new SKBitmap(w, h, SKColorType.Rgba8888, SKAlphaType.Premul);
        using (var canvas = new SKCanvas(bmp))
        {
            canvas.Clear(SKColors.White);
            const int margin = 12;
            var area = new SKRect(margin, margin, w - margin, h - margin);

            if (!string.IsNullOrWhiteSpace(s.QrText))
            {
                float side = Math.Min(area.Height, area.Width * 0.4f);
                var qrRect = new SKRect(area.Right - side, area.Top + (area.Height - side) / 2, area.Right, area.Top + (area.Height + side) / 2);
                DrawQr(canvas, s.QrText, qrRect);
                area = new SKRect(area.Left, area.Top, qrRect.Left - margin, area.Bottom);
            }

            if (!string.IsNullOrWhiteSpace(s.Text))
                DrawText(canvas, s, area);
        }

        SKBitmap src = bmp;
        SKBitmap? rot = null;
        if (s.Rotate180)
        {
            rot = new SKBitmap(w, h, SKColorType.Rgba8888, SKAlphaType.Premul);
            using var c = new SKCanvas(rot);
            c.RotateDegrees(180, w / 2f, h / 2f);
            c.DrawBitmap(bmp, 0, 0);
            src = rot;
        }

        // Printer feed correction, applied to the pixels so preview == print.
        int dy = (int)Math.Round(s.OffsetYMm * LabelSettings.DotsPerMm);
        dy = Math.Clamp(dy, -(h - 8), h - 8);
        using var shifted = new SKBitmap(w, h, SKColorType.Rgba8888, SKAlphaType.Premul);
        using (var c2 = new SKCanvas(shifted))
        {
            c2.Clear(SKColors.White);
            c2.DrawBitmap(src, 0, dy);
        }
        rot?.Dispose();
        return Pack(shifted, w, h);
    }

    private static void DrawQr(SKCanvas canvas, string text, SKRect rect)
    {
        using var gen = new QRCodeGenerator();
        using var data = gen.CreateQrCode(text, QRCodeGenerator.ECCLevel.M);
        var m = data.ModuleMatrix; // includes 4-module quiet zone; strip it
        const int quiet = 4;
        int n = m.Count - quiet * 2;
        float cell = (float)Math.Floor(Math.Min(rect.Width, rect.Height) / n);
        if (cell < 1) cell = 1;
        float size = cell * n;
        float ox = rect.Left + (rect.Width - size) / 2, oy = rect.Top + (rect.Height - size) / 2;
        using var paint = new SKPaint { Color = SKColors.Black, IsAntialias = false };
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
                if (m[y + quiet][x + quiet])
                    canvas.DrawRect(ox + x * cell, oy + y * cell, cell, cell, paint);
    }

    private static void DrawText(SKCanvas canvas, LabelSettings s, SKRect area)
    {
        using var typeface = ResolveTypeface(s.Bold);
        using var paint = new SKPaint { Color = SKColors.Black, IsAntialias = false };

        var logical = s.Text.Replace("\r", "").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
        if (s.EmphasizeFirstLine && logical.Count >= 2)
        {
            DrawHierarchy(canvas, s, area, typeface, paint, logical);
            return;
        }

        // Shrink until every line fits the width and the block fits the height.
        float size = s.FitToLabel ? area.Height * 1.5f : s.FontSizePx;
        SKFont font = null!;
        List<string> lines;
        while (true)
        {
            font?.Dispose();
            font = new SKFont(typeface, size) { Edging = SKFontEdging.Alias };
            lines = Wrap(s.Text, font, area.Width);
            var fm = font.Metrics;
            float block = lines.Count * (-fm.Ascent + fm.Descent + fm.Leading);
            bool fits = lines.All(l => font.MeasureText(l) <= area.Width) && block <= area.Height;
            if (fits || size <= 10) break;
            size -= 2;
        }
        if (s.FitToLabel && s.ZoomPercent < 100)
        {
            font.Dispose();
            size = Math.Max(8, size * Math.Clamp(s.ZoomPercent, 30, 100) / 100f);
            font = new SKFont(typeface, size) { Edging = SKFontEdging.Alias };
            lines = Wrap(s.Text, font, area.Width);
        }
        using var _ = font;

        // Single line: centre the visible glyphs in the area, both ways (ignores Align).
        if (lines.Count == 1)
        {
            font.MeasureText(lines[0], out var ink);
            float x1 = area.Left + (area.Width - ink.Width) / 2 - ink.Left;
            float y1 = area.Top + (area.Height - ink.Height) / 2 - ink.Top;
            canvas.DrawText(lines[0], x1, y1, SKTextAlign.Left, font, paint);
            return;
        }

        var m = font.Metrics;
        float lineH = -m.Ascent + m.Descent + m.Leading;
        float total = lines.Count * lineH;
        float y = area.Top + Math.Max(0, (area.Height - total) / 2) - m.Ascent;

        foreach (var line in lines)
        {
            float lw = font.MeasureText(line);
            float x = s.Align switch
            {
                TextAlign.Left => area.Left,
                TextAlign.Right => area.Right - lw,
                _ => area.Left + (area.Width - lw) / 2,
            };
            canvas.DrawText(line, x, y, SKTextAlign.Left, font, paint);
            y += lineH;
        }
    }

    /// <summary>First line large, the rest at 55 % size; one shared scale shrinks until everything fits the area.</summary>
    private static void DrawHierarchy(SKCanvas canvas, LabelSettings s, SKRect area, SKTypeface typeface, SKPaint paint, List<string> lines)
    {
        float Scale(int i) => i == 0 ? 1f : 0.55f;
        const float gapFactor = 0.12f;

        float size = s.FitToLabel ? area.Height * 1.5f : s.FontSizePx;
        for (; size > 8; size -= 1)
        {
            float total = 0; bool fits = true;
            for (int i = 0; i < lines.Count; i++)
            {
                using var f = new SKFont(typeface, size * Scale(i));
                var fm = f.Metrics;
                total += -fm.Ascent + fm.Descent;
                if (i > 0) total += size * gapFactor;
                if (f.MeasureText(lines[i]) > area.Width) { fits = false; break; }
            }
            if (fits && total <= area.Height) break;
        }

        if (s.FitToLabel && s.ZoomPercent < 100)
            size = Math.Max(8, size * Math.Clamp(s.ZoomPercent, 30, 100) / 100f);

        var heights = new List<(SKFont font, float asc, float h)>();
        float block = 0;
        for (int i = 0; i < lines.Count; i++)
        {
            var f = new SKFont(typeface, size * Scale(i)) { Edging = SKFontEdging.Alias };
            var fm = f.Metrics;
            float h = -fm.Ascent + fm.Descent;
            heights.Add((f, -fm.Ascent, h));
            block += h + (i > 0 ? size * gapFactor : 0);
        }

        float y = area.Top + Math.Max(0, (area.Height - block) / 2);
        for (int i = 0; i < lines.Count; i++)
        {
            var (f, asc, h) = heights[i];
            if (i > 0) y += size * gapFactor;
            float lw = f.MeasureText(lines[i]);
            float x = s.Align switch
            {
                TextAlign.Left => area.Left,
                TextAlign.Right => area.Right - lw,
                _ => area.Left + (area.Width - lw) / 2,
            };
            canvas.DrawText(lines[i], x, y + asc, SKTextAlign.Left, f, paint);
            y += h;
            f.Dispose();
        }
    }

    /// <summary>Preferred label fonts in order. Helvetica on macOS, Arial on Windows, DejaVu Sans on Linux.</summary>
    public static readonly string[] FontFamilies = ["Helvetica", "Arial", "Segoe UI", "DejaVu Sans"];

    /// <summary>
    /// First installed family from <see cref="FontFamilies"/>. Skia's FromFamilyName never returns null for a
    /// missing family (it silently substitutes), so match on the family name it actually returned.
    /// </summary>
    public static SKTypeface ResolveTypeface(bool bold)
    {
        var style = bold ? SKFontStyle.Bold : SKFontStyle.Normal;
        foreach (var family in FontFamilies)
        {
            var tf = SKFontManager.Default.MatchFamily(family, style);
            if (tf is not null && string.Equals(tf.FamilyName, family, StringComparison.OrdinalIgnoreCase)) return tf;
            tf?.Dispose();
        }
        return SKTypeface.FromFamilyName(null, style) ?? SKTypeface.Default;
    }

    private static List<string> Wrap(string text, SKFont font, float maxWidth)
    {
        var result = new List<string>();
        foreach (var raw in text.Replace("\r", "").Split('\n'))
        {
            var cur = "";
            foreach (var word in raw.Split(' '))
            {
                var trial = cur.Length == 0 ? word : cur + " " + word;
                if (cur.Length > 0 && font.MeasureText(trial) > maxWidth) { result.Add(cur); cur = word; }
                else cur = trial;
            }
            result.Add(cur);
        }
        return result;
    }

    private static LabelRaster Pack(SKBitmap src, int w, int h)
    {
        int bpr = w / 8;
        var packed = new byte[bpr * h];
        using var preview = new SKBitmap(w, h, SKColorType.Rgba8888, SKAlphaType.Premul);
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                var c = src.GetPixel(x, y);
                bool black = (c.Red * 299 + c.Green * 587 + c.Blue * 114) / 1000 < 128;
                if (black) packed[y * bpr + x / 8] |= (byte)(0x80 >> (x % 8));
                preview.SetPixel(x, y, black ? SKColors.Black : SKColors.White);
            }
        using var img = SKImage.FromBitmap(preview);
        using var png = img.Encode(SKEncodedImageFormat.Png, 100);
        return new LabelRaster(w, h, packed, png.ToArray());
    }
}
