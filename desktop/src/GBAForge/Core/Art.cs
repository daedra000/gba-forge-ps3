// ICON0 (320x176) and PIC1 (1920x1080): the user's images fitted to size, or our own default
// art made from the title. The default is original: colours from the title, a pixel-grid motif,
// the title, a small "GBA Forge" tag. No logos, no box art.
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;

namespace GBAForge.Core;

public static class Art
{
    public const int Icon0W = 320, Icon0H = 176;
    public const int Pic1W = 1920, Pic1H = 1080;

    /// <summary>
    /// The user's image at w x h. ICON0 is fitted whole and keeps its transparency, padded with
    /// transparent pixels (the XMB draws icons over its background). PIC1 fills the whole
    /// 1920x1080 screen: scaled to cover it and cropped to it, centred, opaque. Warnings for small images.
    /// </summary>
    public static byte[] FitImage(string path, int w, int h, List<string> warnings)
    {
        using var src = LoadImage(path);
        if (src.Width < w / 2 || src.Height < h / 2)
            warnings.Add(L.T("{0} is {1}x{2}, under half of {3}x{4}: it will look blurry.", Path.GetFileName(path), src.Width, src.Height, w, h));
        using var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            bool icon = w == Icon0W && h == Icon0H;
            g.Clear(icon ? Color.Transparent : EdgeColour(src));
            g.CompositingMode = CompositingMode.SourceOver;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.CompositingQuality = CompositingQuality.HighQuality;
            using var ia = new ImageAttributes();
            ia.SetWrapMode(WrapMode.TileFlipXY);   // (no dark fringe at the edges)
            if (icon)
            {
                // fit: the smaller scale, the whole image, transparent around it
                double s = Math.Min((double)w / src.Width, (double)h / src.Height);
                // (at least a pixel each way: a picture a hundred times wider than tall is a line, not nothing)
                int dw = Math.Max(1, (int)Math.Round(src.Width * s)), dh = Math.Max(1, (int)Math.Round(src.Height * s));
                g.DrawImage(src, new Rectangle((w - dw) / 2, (h - dh) / 2, dw, dh), 0, 0, src.Width, src.Height, GraphicsUnit.Pixel, ia);
            }
            else
            {
                // cover: the bigger scale, the overflow cropped evenly from both sides
                double c = Math.Max((double)w / src.Width, (double)h / src.Height);
                double sw = w / c, sh = h / c;
                g.DrawImage(src, new Rectangle(0, 0, w, h), (float)((src.Width - sw) / 2), (float)((src.Height - sh) / 2), (float)sw, (float)sh, GraphicsUnit.Pixel, ia);
            }
        }
        return Png(bmp, opaque: w == Pic1W);
    }

    /// <summary>The biggest picture taken: 64 megapixels (8000 x 8000), and 100 MB of file. Bigger ones are
    /// refused before they're decoded (one of 20000 x 20000 would need 1.6 GB of memory, twice).</summary>
    public const long MaxPixels = 64_000_000, MaxFileBytes = 100L << 20;

    static Image LoadImage(string path)
    {
        try
        {
            if (new FileInfo(path).Length > MaxFileBytes)
                throw new ArtException(L.T("{0} is over {1} MB: too big to use. Save it smaller first.", Path.GetFileName(path), MaxFileBytes >> 20), notAnImage: true);
            using var fs = File.OpenRead(path);
            // (its size from the header first: validateImageData off, the pixels aren't decoded yet)
            using var img = Image.FromStream(fs, useEmbeddedColorManagement: false, validateImageData: false);
            if ((long)img.Width * img.Height > MaxPixels)
                throw new ArtException(L.T("{0} is {1}x{2}: over 64 megapixels, too big to use. Save it smaller first.", Path.GetFileName(path), img.Width, img.Height), notAnImage: true);
            var copy = new Bitmap(img);   // (a copy, so the file isn't held open)
            Orient(img, copy);
            return copy;
        }
        catch (Exception e) when (e is ArgumentException or OutOfMemoryException or ExternalException)
        {
            throw new ArtException(L.T("{0} isn't an image Windows can read (PNG, JPG, BMP or GIF).", Path.GetFileName(path)), notAnImage: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            // (moved, deleted, still being downloaded, no permission)
            throw new ArtException(L.T("{0} can't be read ({1}).", Path.GetFileName(path), e.Message));
        }
    }

    // a photo from a phone or camera is stored as the sensor saw it, with a note (EXIF orientation, tag 0x0112)
    // of how to turn it: turned here, as Windows shows it, so it isn't on its side on the XMB
    static void Orient(Image src, Bitmap copy)
    {
        if (!src.PropertyIdList.Contains(0x0112)) return;
        var item = src.GetPropertyItem(0x0112);
        if (item?.Value == null || item.Value.Length < 2) return;
        var turn = BitConverter.ToUInt16(item.Value, 0) switch
        {
            2 => RotateFlipType.RotateNoneFlipX,
            3 => RotateFlipType.Rotate180FlipNone,
            4 => RotateFlipType.Rotate180FlipX,
            5 => RotateFlipType.Rotate90FlipX,
            6 => RotateFlipType.Rotate90FlipNone,
            7 => RotateFlipType.Rotate270FlipX,
            8 => RotateFlipType.Rotate270FlipNone,
            _ => RotateFlipType.RotateNoneFlipNone,
        };
        if (turn != RotateFlipType.RotateNoneFlipNone) copy.RotateFlip(turn);
    }

    static Color EdgeColour(Image img)
    {
        using var b = new Bitmap(img);
        long r = 0, g = 0, bl = 0, n = 0;
        for (int x = 0; x < b.Width; x += Math.Max(1, b.Width / 32))
            foreach (int y in new[] { 0, b.Height - 1 })
            {
                var c = b.GetPixel(x, y);
                r += c.R; g += c.G; bl += c.B; n++;
            }
        for (int y = 0; y < b.Height; y += Math.Max(1, b.Height / 32))
            foreach (int x in new[] { 0, b.Width - 1 })
            {
                var c = b.GetPixel(x, y);
                r += c.R; g += c.G; bl += c.B; n++;
            }
        return n == 0 ? Color.Black : Color.FromArgb((int)(r / n), (int)(g / n), (int)(bl / n));
    }

    static byte[] Png(Bitmap bmp, bool opaque)
    {
        using var ms = new MemoryStream();
        if (opaque)
        {
            using var rgb = new Bitmap(bmp.Width, bmp.Height, PixelFormat.Format24bppRgb);
            using (var g = Graphics.FromImage(rgb)) g.DrawImageUnscaled(bmp, 0, 0);
            rgb.Save(ms, ImageFormat.Png);
        }
        else bmp.Save(ms, ImageFormat.Png);
        return ms.ToArray();
    }

    // ---- default art: original, from the title. One colour per game (PS3 World Deployer's
    // month colours, picked by the title), XMB-style waves, and the game's initials on a
    // dot-matrix "screen" in the launcher's own 5x7 pixel font. No logos, no console shapes.

    static readonly string[] Hues = { "#8E9AAB", "#C9A227", "#4E9F3D", "#D4729F", "#3FA06C", "#8A63C9", "#2A9D96", "#3F8FE0", "#5E55C9", "#C98F2A", "#A8673A", "#C64545" };
    static readonly Color Night = Color.FromArgb(14, 18, 23), Paper = Color.FromArgb(22, 28, 36);

    // launcher/src/font5x7.h: ASCII 32..126, 7 rows each, bit 4 = the leftmost of 5 columns
    static readonly byte[] Font5x7 =
    {
        0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x04, 0x04, 0x04, 0x04, 0x04, 0x00, 0x04, 0x0A, 0x0A, 0x00,
        0x00, 0x00, 0x00, 0x00, 0x0A, 0x1F, 0x0A, 0x0A, 0x1F, 0x0A, 0x00, 0x04, 0x0F, 0x14, 0x0E, 0x05, 0x1E,
        0x04, 0x18, 0x19, 0x02, 0x04, 0x08, 0x13, 0x03, 0x0C, 0x12, 0x14, 0x08, 0x15, 0x12, 0x0D, 0x04, 0x04,
        0x00, 0x00, 0x00, 0x00, 0x00, 0x02, 0x04, 0x08, 0x08, 0x08, 0x04, 0x02, 0x08, 0x04, 0x02, 0x02, 0x02,
        0x04, 0x08, 0x00, 0x04, 0x15, 0x0E, 0x15, 0x04, 0x00, 0x00, 0x04, 0x04, 0x1F, 0x04, 0x04, 0x00, 0x00,
        0x00, 0x00, 0x00, 0x0C, 0x04, 0x08, 0x00, 0x00, 0x00, 0x1F, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
        0x00, 0x0C, 0x0C, 0x00, 0x01, 0x02, 0x04, 0x08, 0x10, 0x00, 0x0E, 0x11, 0x13, 0x15, 0x19, 0x11, 0x0E,
        0x04, 0x0C, 0x04, 0x04, 0x04, 0x04, 0x0E, 0x0E, 0x11, 0x01, 0x02, 0x04, 0x08, 0x1F, 0x1F, 0x02, 0x04,
        0x02, 0x01, 0x11, 0x0E, 0x02, 0x06, 0x0A, 0x12, 0x1F, 0x02, 0x02, 0x1F, 0x10, 0x1E, 0x01, 0x01, 0x11,
        0x0E, 0x06, 0x08, 0x10, 0x1E, 0x11, 0x11, 0x0E, 0x1F, 0x01, 0x02, 0x04, 0x08, 0x08, 0x08, 0x0E, 0x11,
        0x11, 0x0E, 0x11, 0x11, 0x0E, 0x0E, 0x11, 0x11, 0x0F, 0x01, 0x02, 0x0C, 0x00, 0x0C, 0x0C, 0x00, 0x0C,
        0x0C, 0x00, 0x00, 0x0C, 0x0C, 0x00, 0x0C, 0x04, 0x08, 0x02, 0x04, 0x08, 0x10, 0x08, 0x04, 0x02, 0x00,
        0x00, 0x1F, 0x00, 0x1F, 0x00, 0x00, 0x08, 0x04, 0x02, 0x01, 0x02, 0x04, 0x08, 0x0E, 0x11, 0x01, 0x02,
        0x04, 0x00, 0x04, 0x0E, 0x11, 0x01, 0x0D, 0x15, 0x15, 0x0E, 0x0E, 0x11, 0x11, 0x11, 0x1F, 0x11, 0x11,
        0x1E, 0x11, 0x11, 0x1E, 0x11, 0x11, 0x1E, 0x0E, 0x11, 0x10, 0x10, 0x10, 0x11, 0x0E, 0x1C, 0x12, 0x11,
        0x11, 0x11, 0x12, 0x1C, 0x1F, 0x10, 0x10, 0x1E, 0x10, 0x10, 0x1F, 0x1F, 0x10, 0x10, 0x1E, 0x10, 0x10,
        0x10, 0x0E, 0x11, 0x10, 0x17, 0x11, 0x11, 0x0F, 0x11, 0x11, 0x11, 0x1F, 0x11, 0x11, 0x11, 0x0E, 0x04,
        0x04, 0x04, 0x04, 0x04, 0x0E, 0x07, 0x02, 0x02, 0x02, 0x02, 0x12, 0x0C, 0x11, 0x12, 0x14, 0x18, 0x14,
        0x12, 0x11, 0x10, 0x10, 0x10, 0x10, 0x10, 0x10, 0x1F, 0x11, 0x1B, 0x15, 0x15, 0x11, 0x11, 0x11, 0x11,
        0x11, 0x19, 0x15, 0x13, 0x11, 0x11, 0x0E, 0x11, 0x11, 0x11, 0x11, 0x11, 0x0E, 0x1E, 0x11, 0x11, 0x1E,
        0x10, 0x10, 0x10, 0x0E, 0x11, 0x11, 0x11, 0x15, 0x12, 0x0D, 0x1E, 0x11, 0x11, 0x1E, 0x14, 0x12, 0x11,
        0x0F, 0x10, 0x10, 0x0E, 0x01, 0x01, 0x1E, 0x1F, 0x04, 0x04, 0x04, 0x04, 0x04, 0x04, 0x11, 0x11, 0x11,
        0x11, 0x11, 0x11, 0x0E, 0x11, 0x11, 0x11, 0x11, 0x11, 0x0A, 0x04, 0x11, 0x11, 0x11, 0x15, 0x15, 0x15,
        0x0A, 0x11, 0x11, 0x0A, 0x04, 0x0A, 0x11, 0x11, 0x11, 0x11, 0x11, 0x0A, 0x04, 0x04, 0x04, 0x1F, 0x01,
        0x02, 0x04, 0x08, 0x10, 0x1F, 0x0E, 0x08, 0x08, 0x08, 0x08, 0x08, 0x0E, 0x00, 0x10, 0x08, 0x04, 0x02,
        0x01, 0x00, 0x0E, 0x02, 0x02, 0x02, 0x02, 0x02, 0x0E, 0x04, 0x0A, 0x11, 0x00, 0x00, 0x00, 0x00, 0x00,
        0x00, 0x00, 0x00, 0x00, 0x00, 0x1F, 0x08, 0x04, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x0E, 0x01,
        0x0F, 0x11, 0x0F, 0x10, 0x10, 0x16, 0x19, 0x11, 0x11, 0x1E, 0x00, 0x00, 0x0E, 0x10, 0x10, 0x11, 0x0E,
        0x01, 0x01, 0x0D, 0x13, 0x11, 0x11, 0x0F, 0x00, 0x00, 0x0E, 0x11, 0x1F, 0x10, 0x0E, 0x06, 0x09, 0x08,
        0x1C, 0x08, 0x08, 0x08, 0x00, 0x0F, 0x11, 0x11, 0x0F, 0x01, 0x0E, 0x10, 0x10, 0x16, 0x19, 0x11, 0x11,
        0x11, 0x04, 0x00, 0x0C, 0x04, 0x04, 0x04, 0x0E, 0x02, 0x00, 0x06, 0x02, 0x02, 0x12, 0x0C, 0x10, 0x10,
        0x12, 0x14, 0x18, 0x14, 0x12, 0x0C, 0x04, 0x04, 0x04, 0x04, 0x04, 0x0E, 0x00, 0x00, 0x1A, 0x15, 0x15,
        0x11, 0x11, 0x00, 0x00, 0x16, 0x19, 0x11, 0x11, 0x11, 0x00, 0x00, 0x0E, 0x11, 0x11, 0x11, 0x0E, 0x00,
        0x00, 0x1E, 0x11, 0x1E, 0x10, 0x10, 0x00, 0x00, 0x0D, 0x13, 0x0F, 0x01, 0x01, 0x00, 0x00, 0x16, 0x19,
        0x10, 0x10, 0x10, 0x00, 0x00, 0x0E, 0x10, 0x0E, 0x01, 0x1E, 0x08, 0x08, 0x1C, 0x08, 0x08, 0x09, 0x06,
        0x00, 0x00, 0x11, 0x11, 0x11, 0x13, 0x0D, 0x00, 0x00, 0x11, 0x11, 0x11, 0x0A, 0x04, 0x00, 0x00, 0x11,
        0x11, 0x15, 0x15, 0x0A, 0x00, 0x00, 0x11, 0x0A, 0x04, 0x0A, 0x11, 0x00, 0x00, 0x11, 0x11, 0x0F, 0x01,
        0x0E, 0x00, 0x00, 0x1F, 0x02, 0x04, 0x08, 0x1F, 0x02, 0x04, 0x04, 0x08, 0x04, 0x04, 0x02, 0x04, 0x04,
        0x04, 0x04, 0x04, 0x04, 0x04, 0x08, 0x04, 0x04, 0x02, 0x04, 0x04, 0x08, 0x00, 0x00, 0x08, 0x15, 0x02,
        0x00, 0x00
    };

    static Color Hue(string title)
    {
        uint h = Crc32.Compute(System.Text.Encoding.UTF8.GetBytes(title.Trim().ToUpperInvariant()));
        string x = Hues[h % (uint)Hues.Length];
        return Color.FromArgb(Convert.ToInt32(x[1..3], 16), Convert.ToInt32(x[3..5], 16), Convert.ToInt32(x[5..7], 16));
    }

    static Color Mix(Color a, Color b, double t) => Color.FromArgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));

    /// <summary>Up to two letters for the title: the first letters of its first two words (skipping "the", "a"...), or of its one word.</summary>
    public static string Initials(string title)
    {
        // accents off (É -> E), and only what the pixel font has (A-Z, 0-9): a title in another script
        // (Cyrillic, Japanese, Arabic...) has none, and gets "GB" rather than "??". (A table, not
        // Normalize: the app runs with invariant globalization, which has no normalization)
        var words = title.Split(new[] { ' ', '-', ':', '_', '.', '&' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(w => new string(w.ToUpperInvariant().Select(Unaccent).Where(c => c is >= 'A' and <= 'Z' or >= '0' and <= '9').ToArray()))
            .Where(w => w.Length > 0).ToList();
        var main = words.Where(w => !new[] { "THE", "A", "AN", "OF", "AND" }.Contains(w)).ToList();
        if (main.Count == 0) main = words;
        return main.Count >= 2 ? $"{main[0][0]}{main[1][0]}" : main.Count == 1 ? main[0][..Math.Min(2, main[0].Length)] : "GB";
    }

    static readonly string AccentFrom = "ÀÁÂÃÄÅĀĂĄÇĆĈĊČĎÐÈÉÊËĒĔĖĘĚĜĞĠĢĤÌÍÎÏĨĪĬĮİĴĶĹĻĽĿŁÑŃŅŇÒÓÔÕÖØŌŎŐŔŖŘŚŜŞŠŢŤÙÚÛÜŨŪŬŮŰŲŴÝŸŶŹŻŽ";
    static readonly string AccentTo   = "AAAAAAAAACCCCCDDEEEEEEEEEGGGGHIIIIIIIIIJKLLLLLNNNNOOOOOOOOORRRSSSSTTUUUUUUUUUUWYYYZZZ";
    static char Unaccent(char c) { int i = AccentFrom.IndexOf(c); return i >= 0 ? AccentTo[i] : c; }

    /// <summary>The initials as a dot matrix: each font pixel a rounded dot, lit or faintly unlit.</summary>
    static void DotMatrix(Graphics g, string text, float x, float y, float cell, Color lit, Color unlit)
    {
        float dot = cell * 0.82f, r = cell * 0.18f;
        using var on = new SolidBrush(lit);
        using var off = new SolidBrush(unlit);
        for (int k = 0; k < text.Length; k++)
        {
            int ci = text[k] - 32;
            float gx = x + k * 6 * cell;
            for (int row = 0; row < 7; row++)
                for (int col = 0; col < 5; col++)
                {
                    bool set = (Font5x7[ci * 7 + row] & (0x10 >> col)) != 0;
                    var rect = new RectangleF(gx + col * cell, y + row * cell, dot, dot);
                    using var path = Rounded(rect, r);
                    g.FillPath(set ? on : off, path);
                }
        }
    }

    static GraphicsPath Rounded(RectangleF r, float radius)
    {
        var p = new GraphicsPath();
        float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
        if (d <= 0.5f) { p.AddRectangle(r); return p; }
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    /// <summary>XMB-style waves: soft sine ribbons across the picture.</summary>
    static void Waves(Graphics g, int w, int h, Color c, float scale, int seed)
    {
        var lines = new (double baseY, double amp, double freq, double phase, float width, int alpha)[]
        {
            (0.62, 0.10, 1.10, 0.0, 2.2f, 90), (0.68, 0.08, 0.85, 1.7, 1.6f, 60),
            (0.74, 0.12, 1.35, 3.1, 1.2f, 45), (0.58, 0.06, 0.70, 4.4, 1.0f, 35),
        };
        foreach (var (baseY, amp, freq, phase0, width, alpha) in lines)
        {
            double phase = phase0 + seed % 7 * 0.6;
            var pts = new PointF[161];
            for (int i = 0; i <= 160; i++)
            {
                double t = i / 160.0;
                double y = baseY + amp * Math.Sin((t * freq * 2 + phase / Math.PI) * Math.PI) * (0.7 + 0.3 * Math.Sin(t * Math.PI));
                pts[i] = new PointF((float)(t * w), (float)(y * h));
            }
            using var pen = new Pen(Color.FromArgb(alpha, c), width * scale);
            g.DrawCurve(pen, pts, 0.5f);
        }
    }

    static void Base(Graphics g, int w, int h, Color hue, double glowX, double glowY, double strength)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        using (var b = new LinearGradientBrush(new Rectangle(0, 0, w, h), Mix(Night, hue, 0.30 * strength), Night, 70f)) g.FillRectangle(b, 0, 0, w, h);
        // a soft glow of the game's colour
        using var glow = new GraphicsPath();
        float gw = w * 1.2f, gh = h * 1.4f;
        glow.AddEllipse((float)(w * glowX - gw / 2), (float)(h * glowY - gh / 2), gw, gh);
        using var pb = new PathGradientBrush(glow) { CenterColor = Color.FromArgb((int)(150 * strength), hue), SurroundColors = new[] { Color.FromArgb(0, hue) } };
        g.FillPath(pb, glow);
    }

    public static byte[] DefaultIcon0(string title)
    {
        title = title.Trim().Length > 0 ? title.Trim() : "GBA game";
        var hue = Hue(title);
        int seed = (int)(Crc32.Compute(System.Text.Encoding.UTF8.GetBytes(title)) % 1000);
        using var bmp = new Bitmap(Icon0W, Icon0H, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            Base(g, Icon0W, Icon0H, hue, 0.15, 0.10, 1.0);
            Waves(g, Icon0W, Icon0H, Mix(hue, Color.White, 0.45), 1f, seed);

            // the screen: a dark rounded panel, the initials lit in the game's colour
            var screen = new RectangleF(14, 30, 116, 116);
            using (var sp = Rounded(screen, 12))
            {
                using (var b = new SolidBrush(Color.FromArgb(235, Night))) g.FillPath(b, sp);
                using (var p = new Pen(Color.FromArgb(120, Mix(hue, Color.White, 0.5)), 1.5f)) g.DrawPath(p, sp);
            }
            string ini = Initials(title);
            float cell = ini.Length == 1 ? 12f : 8.6f;
            float tw = (ini.Length * 6 - 1) * cell, th = 7 * cell;
            DotMatrix(g, ini, screen.X + (screen.Width - tw) / 2 + cell * 0.09f, screen.Y + (screen.Height - th) / 2,
                cell, Mix(hue, Color.White, 0.40), Color.FromArgb(16, 255, 255, 255));

            // the title, right of the screen
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            var box = new RectangleF(142, 22, Icon0W - 154, Icon0H - 44);
            var fmt = new StringFormat { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisWord };
            float size = 32;
            Font font;
            while (true)
            {
                font = new Font("Segoe UI Semibold", size, FontStyle.Regular, GraphicsUnit.Pixel);
                var m = g.MeasureString(title, font, (int)box.Width, fmt);
                // (and its longest word on one line: a long one-word title shouldn't break mid-word)
                float widest = title.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(w => g.MeasureString(w, font).Width).DefaultIfEmpty(0).Max();
                if ((m.Height <= box.Height && m.Width <= box.Width + 1 && widest <= box.Width) || size <= 12) break;
                font.Dispose();
                size -= 1.5f;
            }
            using (font)
            {
                var sb = box;
                sb.Offset(0, 2);
                using (var shadow = new SolidBrush(Color.FromArgb(150, 0, 0, 0))) g.DrawString(title, font, shadow, sb, fmt);
                g.DrawString(title, font, Brushes.White, box, fmt);
            }
            // a hairline of the colour along the bottom
            using (var b = new SolidBrush(Color.FromArgb(200, hue))) g.FillRectangle(b, 0, Icon0H - 3, Icon0W, 3);
        }
        return Png(bmp, opaque: false);
    }

    public static byte[] DefaultPic1(string title)
    {
        title = title.Trim().Length > 0 ? title.Trim() : "GBA game";
        var hue = Hue(title);
        int seed = (int)(Crc32.Compute(System.Text.Encoding.UTF8.GetBytes(title)) % 1000);
        using var bmp = new Bitmap(Pic1W, Pic1H, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            Base(g, Pic1W, Pic1H, hue, 0.80, 0.30, 0.85);
            // the initials, huge and faint, on the right (the XMB's own text sits on the left)
            string ini = Initials(title);
            float cell = 64f;
            float tw = (ini.Length * 6 - 1) * cell;
            DotMatrix(g, ini, Pic1W - tw - 170, 170, cell, Color.FromArgb(92, Mix(hue, Color.White, 0.45)), Color.FromArgb(5, 255, 255, 255));
            Waves(g, Pic1W, Pic1H, Mix(hue, Color.White, 0.35), 3.2f, seed);
            // a gentle vignette
            using var vig = new GraphicsPath();
            vig.AddRectangle(new RectangleF(-Pic1W * 0.25f, -Pic1H * 0.25f, Pic1W * 1.5f, Pic1H * 1.5f));
            using var vb = new PathGradientBrush(vig) { CenterColor = Color.FromArgb(0, 0, 0, 0), SurroundColors = new[] { Color.FromArgb(150, 0, 0, 0) } };
            g.FillRectangle(vb, 0, 0, Pic1W, Pic1H);
        }
        return Png(bmp, opaque: true);
    }
}

public sealed class ArtException : Exception
{
    /// <summary>The file was read but isn't a picture (not: it couldn't be read, which may pass).</summary>
    public bool NotAnImage { get; }
    public ArtException(string message, bool notAnImage = false) : base(message) { NotAnImage = notAnImage; }
}
