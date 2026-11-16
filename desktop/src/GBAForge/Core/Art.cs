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
            warnings.Add($"{Path.GetFileName(path)} is {src.Width}x{src.Height}, under half of {w}x{h}: it will look blurry.");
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
                int dw = (int)Math.Round(src.Width * s), dh = (int)Math.Round(src.Height * s);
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

    static Image LoadImage(string path)
    {
        try
        {
            using var fs = File.OpenRead(path);
            using var img = Image.FromStream(fs);
            return new Bitmap(img);   // (a copy, so the file isn't held open)
        }
        catch (Exception e) when (e is ArgumentException or OutOfMemoryException or ExternalException)
        {
            throw new ArtException($"{Path.GetFileName(path)} isn't an image Windows can read (PNG, JPG, BMP or GIF).");
        }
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

    // ---- default art

    static (Color a, Color b) Palette(string title)
    {
        uint h = Crc32.Compute(System.Text.Encoding.UTF8.GetBytes(title));
        double hue = h % 360;
        return (FromHsl(hue, 0.55, 0.30), FromHsl((hue + 40) % 360, 0.60, 0.16));
    }

    static Color FromHsl(double h, double s, double l)
    {
        double c = (1 - Math.Abs(2 * l - 1)) * s, x = c * (1 - Math.Abs(h / 60 % 2 - 1)), m = l - c / 2;
        (double r, double g, double b) = h < 60 ? (c, x, 0.0) : h < 120 ? (x, c, 0.0) : h < 180 ? (0.0, c, x)
            : h < 240 ? (0.0, x, c) : h < 300 ? (x, 0.0, c) : (c, 0.0, x);
        return Color.FromArgb((int)((r + m) * 255), (int)((g + m) * 255), (int)((b + m) * 255));
    }

    static void Background(Graphics g, int w, int h, string title, int cell)
    {
        var (a, b) = Palette(title);
        using (var br = new LinearGradientBrush(new Rectangle(0, 0, w, h), a, b, 35f)) g.FillRectangle(br, 0, 0, w, h);
        // a faint grid of "pixels", denser towards one corner
        using var dot = new SolidBrush(Color.FromArgb(22, 255, 255, 255));
        uint seed = Crc32.Compute(System.Text.Encoding.UTF8.GetBytes(title + "#grid"));
        for (int y = 0; y < h; y += cell)
            for (int x = 0; x < w; x += cell)
            {
                seed = seed * 1103515245 + 12345;
                double chance = 0.15 + 0.5 * (x + y) / (double)(w + h);
                if ((seed >> 16) % 1000 < chance * 1000) g.FillRectangle(dot, x + 1, y + 1, cell - 2, cell - 2);
            }
    }

    static void TitleText(Graphics g, string title, RectangleF box, float maxSize, float minSize)
    {
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        var fmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisWord };
        float size = maxSize;
        Font font;
        while (true)
        {
            font = new Font("Segoe UI Semibold", size, FontStyle.Regular, GraphicsUnit.Pixel);
            var m = g.MeasureString(title, font, (int)box.Width, fmt);
            if ((m.Height <= box.Height && m.Width <= box.Width) || size <= minSize) break;
            font.Dispose();
            size -= 2;
        }
        using (font)
        {
            using var shadow = new SolidBrush(Color.FromArgb(120, 0, 0, 0));
            var sb = box;
            sb.Offset(size / 14, size / 14);
            g.DrawString(title, font, shadow, sb, fmt);
            g.DrawString(title, font, Brushes.White, box, fmt);
        }
    }

    public static byte[] DefaultIcon0(string title)
    {
        using var bmp = new Bitmap(Icon0W, Icon0H, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Background(g, Icon0W, Icon0H, title, 8);
            TitleText(g, title, new RectangleF(12, 14, Icon0W - 24, Icon0H - 46), 44, 16);
            using var tag = new Font("Segoe UI", 13, FontStyle.Regular, GraphicsUnit.Pixel);
            using var tb = new SolidBrush(Color.FromArgb(200, 255, 255, 255));
            g.DrawString("GBA Forge for PS3", tag, tb, new RectangleF(0, Icon0H - 26, Icon0W, 20),
                new StringFormat { Alignment = StringAlignment.Center });
        }
        return Png(bmp, opaque: false);
    }

    public static byte[] DefaultPic1(string title)
    {
        using var bmp = new Bitmap(Pic1W, Pic1H, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Background(g, Pic1W, Pic1H, title, 40);
            // the title low on the left, out of the way of the XMB's own text
            TitleText(g, title, new RectangleF(120, Pic1H - 360, Pic1W - 240, 220), 110, 40);
        }
        return Png(bmp, opaque: true);
    }
}

public sealed class ArtException : Exception
{
    public ArtException(string message) : base(message) { }
}
