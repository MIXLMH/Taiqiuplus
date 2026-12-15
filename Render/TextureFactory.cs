using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;

namespace Taiqiuplus;

/// <summary>用 GDI+ 生成纹理位图（球面、球桌、球杆、文字），再交给渲染后端上传。</summary>
public static class TextureFactory
{
    public static readonly string UiFont = PickFont();

    private static string PickFont()
    {
        string[] candidates = { "Microsoft YaHei UI", "Microsoft YaHei", "Segoe UI", "Arial" };
        try
        {
            using var installed = new InstalledFontCollection();
            foreach (string name in candidates)
            {
                foreach (FontFamily f in installed.Families)
                {
                    if (string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase)) return name;
                }
            }
        }
        catch
        {
            // 忽略：字体枚举失败就用默认
        }
        return "Segoe UI";
    }

    public static Font MakeFont(float pixelSize, bool bold)
    {
        FontStyle style = bold ? FontStyle.Bold : FontStyle.Regular;
        try
        {
            return new Font(UiFont, pixelSize, style, GraphicsUnit.Pixel);
        }
        catch
        {
            return new Font(FontFamily.GenericSansSerif, pixelSize, style, GraphicsUnit.Pixel);
        }
    }

    // ————————————————————————— 位图 → BGRA —————————————————————————

    public static byte[] ToBgra(Bitmap bitmap, out int width, out int height)
    {
        width = bitmap.Width;
        height = bitmap.Height;
        var data = new byte[width * height * 4];
        BitmapData? info = null;
        try
        {
            info = bitmap.LockBits(new Rectangle(0, 0, width, height),
                ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            for (int y = 0; y < height; y++)
            {
                IntPtr src = info.Scan0 + y * info.Stride;
                Marshal.Copy(src, data, y * width * 4, width * 4);
            }
        }
        finally
        {
            if (info != null) bitmap.UnlockBits(info);
        }
        return data;
    }

    private static (byte[] data, int w, int h) Bake(Bitmap bitmap)
    {
        try
        {
            return (ToBgra(bitmap, out int w, out int h), w, h);
        }
        finally
        {
            bitmap.Dispose();
        }
    }

    private static Bitmap NewCanvas(int w, int h)
    {
        var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.Clear(Color.Transparent);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        return bmp;
    }

    // ————————————————————————— 球面图集 —————————————————————————

    /// <summary>4×4 图集：格子索引 = 球号（0 号是白球）。</summary>
    public static (byte[] data, int w, int h) BallAtlas(int cell)
    {
        int size = cell * 4;
        Bitmap bmp = NewCanvas(size, size);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            for (int n = 0; n <= 15; n++)
            {
                int cx = (n % 4) * cell;
                int cy = (n / 4) * cell;
                DrawBallFace(g, n, cx, cy, cell);
            }
        }
        return Bake(bmp);
    }

    private static void DrawBallFace(Graphics g, int number, int ox, int oy, int cell)
    {
        float cx = ox + cell * 0.5f;
        float cy = oy + cell * 0.5f;
        float r = cell * 0.47f;

        var circle = new RectangleF(cx - r, cy - r, r * 2, r * 2);
        Color baseColor = Table.BallColors[Math.Clamp(number, 0, 15)];

        GraphicsState state = g.Save();
        // 只在格子内绘制，避免相邻格子串色
        g.SetClip(new RectangleF(ox, oy, cell, cell));

        using (var path = new GraphicsPath())
        {
            path.AddEllipse(circle);
            if (number == 0)
            {
                using var white = new SolidBrush(Color.FromArgb(255, 248, 246, 240));
                g.FillPath(white, path);
            }
            else if (Table.IsStripe(number))
            {
                using var white = new SolidBrush(Color.FromArgb(255, 248, 246, 240));
                g.FillPath(white, path);

                GraphicsState s2 = g.Save();
                g.SetClip(path);
                using var band = new SolidBrush(baseColor);
                g.FillRectangle(band, ox, cy - r * 0.52f, cell, r * 1.04f);
                g.Restore(s2);
            }
            else
            {
                using var solid = new SolidBrush(baseColor);
                g.FillPath(solid, path);
            }
        }

        // 球体明暗
        using (var path = new GraphicsPath())
        {
            path.AddEllipse(circle);
            using var shade = new LinearGradientBrush(
                new RectangleF(cx - r, cy - r, r * 2, r * 2),
                Color.FromArgb(150, 255, 255, 255),
                Color.FromArgb(120, 0, 0, 0),
                45f);
            var blend = new ColorBlend(3)
            {
                Colors = new[]
                {
                    Color.FromArgb(165, 255, 255, 255),
                    Color.FromArgb(0, 255, 255, 255),
                    Color.FromArgb(135, 0, 0, 0),
                },
                Positions = new[] { 0f, 0.52f, 1f },
            };
            shade.InterpolationColors = blend;
            g.FillPath(shade, path);
        }

        // 号码
        if (number > 0)
        {
            float nr = cell * 0.19f;
            using var patch = new SolidBrush(Color.FromArgb(244, 252, 252, 250));
            g.FillEllipse(patch, cx - nr, cy - nr, nr * 2, nr * 2);

            using Font font = MakeFont(cell * 0.20f, true);
            string text = number.ToString();
            using var format = new StringFormat
            {
                Alignment = StringAlignment.Center,
                LineAlignment = StringAlignment.Center,
            };
            using var brush = new SolidBrush(Color.FromArgb(235, 25, 25, 28));
            g.DrawString(text, font, brush, new RectangleF(cx - nr, cy - nr * 0.96f, nr * 2, nr * 2), format);
        }

        // 边缘暗线，让球更有立体感
        using (var pen = new Pen(Color.FromArgb(70, 0, 0, 0), MathF.Max(1f, cell * 0.012f)))
        {
            g.DrawEllipse(pen, circle);
        }

        g.Restore(state);
    }

    // ————————————————————————— 球桌 —————————————————————————

    public static (byte[] data, int w, int h) TableTexture(float scale)
    {
        int w = Math.Max(64, (int)MathF.Round(Table.SceneWidth * scale));
        int h = Math.Max(64, (int)MathF.Round(Table.SceneHeight * scale));
        Bitmap bmp = NewCanvas(w, h);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;

            RectangleF frame = ScaleRect(Table.Frame, scale);
            RectangleF play = ScaleRect(Table.Play, scale);

            // 木框
            using (var wood = new LinearGradientBrush(
                new RectangleF(frame.X, frame.Y, frame.Width, frame.Height),
                Color.FromArgb(255, 122, 74, 34),
                Color.FromArgb(255, 58, 32, 14),
                90f))
            {
                var blend = new ColorBlend(4)
                {
                    Colors = new[]
                    {
                        Color.FromArgb(255, 138, 88, 42),
                        Color.FromArgb(255, 92, 52, 22),
                        Color.FromArgb(255, 70, 38, 16),
                        Color.FromArgb(255, 104, 62, 28),
                    },
                    Positions = new[] { 0f, 0.45f, 0.75f, 1f },
                };
                wood.InterpolationColors = blend;
                g.FillRectangle(wood, frame);
            }

            // 木框外沿高光
            using (var edge = new Pen(Color.FromArgb(90, 255, 225, 180), MathF.Max(1f, scale * 1.4f)))
            {
                g.DrawRectangle(edge, frame.X + 1, frame.Y + 1, frame.Width - 2, frame.Height - 2);
            }

            // 台呢
            using (var felt = new LinearGradientBrush(play,
                Color.FromArgb(255, 26, 130, 76), Color.FromArgb(255, 12, 88, 50), 60f))
            {
                g.FillRectangle(felt, play);
            }

            // 台呢中心提亮
            using (var center = new GraphicsPath())
            {
                center.AddEllipse(
                    play.X + play.Width * 0.12f,
                    play.Y + play.Height * 0.1f,
                    play.Width * 0.76f,
                    play.Height * 0.8f);
                using var glow = new PathGradientBrush(center)
                {
                    CenterColor = Color.FromArgb(46, 120, 235, 160),
                    SurroundColors = new[] { Color.FromArgb(0, 120, 235, 160) },
                };
                g.FillPath(glow, center);
            }

            // 库边内沿阴影
            float sh = MathF.Max(1.2f, scale * 2.4f);
            using (var shadow = new Pen(Color.FromArgb(110, 0, 0, 0), sh * 2f))
            {
                g.DrawRectangle(shadow, play.X, play.Y, play.Width, play.Height);
            }
            using (var lip = new Pen(Color.FromArgb(70, 210, 255, 220), MathF.Max(1f, scale)))
            {
                g.DrawRectangle(lip, play.X - sh * 1.6f, play.Y - sh * 1.6f,
                    play.Width + sh * 3.2f, play.Height + sh * 3.2f);
            }

            // 发球线与置球点
            using (var line = new Pen(Color.FromArgb(46, 255, 255, 255), MathF.Max(1f, scale)))
            {
                float headX = Table.HeadSpot.X * scale;
                g.DrawLine(line, headX, play.Y, headX, play.Bottom);
            }
            foreach (Vector2Like spot in new[]
                     {
                         new Vector2Like(Table.HeadSpot.X, Table.HeadSpot.Y),
                         new Vector2Like(Table.FootSpot.X, Table.FootSpot.Y),
                     })
            {
                using var dot = new SolidBrush(Color.FromArgb(90, 255, 255, 255));
                float rr = MathF.Max(1.5f, scale * 2.2f);
                g.FillEllipse(dot, spot.X * scale - rr, spot.Y * scale - rr, rr * 2, rr * 2);
            }

            // 袋口
            foreach (System.Numerics.Vector2 pocket in Table.Pockets)
            {
                float px = pocket.X * scale;
                float py = pocket.Y * scale;
                float pr = Table.PocketRadius * scale;

                using (var ring = new SolidBrush(Color.FromArgb(120, 0, 0, 0)))
                {
                    g.FillEllipse(ring, px - pr * 1.18f, py - pr * 1.18f, pr * 2.36f, pr * 2.36f);
                }
                using (var hole = new LinearGradientBrush(
                    new RectangleF(px - pr, py - pr, pr * 2, pr * 2),
                    Color.FromArgb(255, 8, 8, 10), Color.FromArgb(255, 0, 0, 0), 90f))
                {
                    g.FillEllipse(hole, px - pr, py - pr, pr * 2, pr * 2);
                }
                using var rimPen = new Pen(Color.FromArgb(110, 220, 220, 220), MathF.Max(1f, scale * 1.2f));
                g.DrawEllipse(rimPen, px - pr, py - pr, pr * 2, pr * 2);
            }

            // 木框菱形标记
            DrawDiamonds(g, scale);
        }
        return Bake(bmp);
    }

    private readonly struct Vector2Like
    {
        public Vector2Like(float x, float y) { X = x; Y = y; }
        public float X { get; }
        public float Y { get; }
    }

    private static void DrawDiamonds(Graphics g, float scale)
    {
        float railMidTop = (Table.Play.Top - Table.RailWidth * 0.5f) * scale;
        float railMidBottom = (Table.Play.Bottom + Table.RailWidth * 0.5f) * scale;
        float railMidLeft = (Table.Play.Left - Table.RailWidth * 0.5f) * scale;
        float railMidRight = (Table.Play.Right + Table.RailWidth * 0.5f) * scale;

        float d = MathF.Max(2.2f, 3.6f * scale);
        using var brush = new SolidBrush(Color.FromArgb(190, 250, 246, 232));

        for (int i = 1; i <= 7; i++)
        {
            float x = (Table.Play.Left + Table.Play.Width * i / 8f) * scale;
            g.FillEllipse(brush, x - d, railMidTop - d, d * 2, d * 2);
            g.FillEllipse(brush, x - d, railMidBottom - d, d * 2, d * 2);
        }
        for (int i = 1; i <= 3; i++)
        {
            float y = (Table.Play.Top + Table.Play.Height * i / 4f) * scale;
            g.FillEllipse(brush, railMidLeft - d, y - d, d * 2, d * 2);
            g.FillEllipse(brush, railMidRight - d, y - d, d * 2, d * 2);
        }
    }

    private static RectangleF ScaleRect(RectangleF r, float scale) =>
        new(r.X * scale, r.Y * scale, r.Width * scale, r.Height * scale);

    // ————————————————————————— 球杆 —————————————————————————

    public static (byte[] data, int w, int h) StickTexture(int w, int h)
    {
        Bitmap bmp = NewCanvas(w, h);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;

            float tipHalf = h * 0.13f;
            float buttHalf = h * 0.42f;
            float cy = h * 0.5f;

            var shaft = new[]
            {
                new PointF(w * 0.005f, cy - buttHalf),
                new PointF(w * 0.978f, cy - tipHalf),
                new PointF(w * 0.978f, cy + tipHalf),
                new PointF(w * 0.005f, cy + buttHalf),
            };

            using (var path = new GraphicsPath())
            {
                path.AddPolygon(shaft);
                using var brush = new LinearGradientBrush(
                    new RectangleF(0, 0, w, h),
                    Color.FromArgb(255, 236, 205, 156),
                    Color.FromArgb(255, 120, 72, 32),
                    90f);
                var blend = new ColorBlend(4)
                {
                    Colors = new[]
                    {
                        Color.FromArgb(255, 248, 226, 186),
                        Color.FromArgb(255, 214, 172, 116),
                        Color.FromArgb(255, 150, 96, 46),
                        Color.FromArgb(255, 92, 52, 22),
                    },
                    Positions = new[] { 0f, 0.35f, 0.75f, 1f },
                };
                brush.InterpolationColors = blend;
                g.FillPath(brush, path);
            }

            // 皮头（杆头细的一侧朝右，渲染时正对白球）
            using (var tip = new SolidBrush(Color.FromArgb(255, 46, 92, 140)))
            {
                g.FillRectangle(tip, w * 0.978f, cy - tipHalf, w * 0.022f, tipHalf * 2f);
            }
            // 先角
            using (var ferrule = new SolidBrush(Color.FromArgb(255, 246, 246, 244)))
            {
                g.FillRectangle(ferrule, w * 0.928f, cy - tipHalf * 1.02f, w * 0.05f, tipHalf * 2.04f);
            }
            // 尾部配重
            using (var butt = new SolidBrush(Color.FromArgb(255, 44, 28, 18)))
            {
                g.FillRectangle(butt, 0, cy - buttHalf, w * 0.07f, buttHalf * 2f);
            }
        }
        return Bake(bmp);
    }

    // ————————————————————————— 阴影 / 纯白 —————————————————————————

    public static (byte[] data, int w, int h) ShadowTexture(int size)
    {
        Bitmap bmp = NewCanvas(size, size);
        using (var g = Graphics.FromImage(bmp))
        {
            using var path = new GraphicsPath();
            path.AddEllipse(0, 0, size, size);
            using var brush = new PathGradientBrush(path)
            {
                CenterColor = Color.FromArgb(130, 0, 0, 0),
                SurroundColors = new[] { Color.FromArgb(0, 0, 0, 0) },
            };
            g.FillPath(brush, path);
        }
        return Bake(bmp);
    }

    public static (byte[] data, int w, int h) WhiteTexture(int size)
    {
        Bitmap bmp = NewCanvas(size, size);
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.White);
        }
        return Bake(bmp);
    }

    // ————————————————————————— 文字 —————————————————————————

    public static (byte[] data, int w, int h) TextTexture(string text, int pixelSize, bool bold, Color color)
    {
        if (string.IsNullOrEmpty(text)) text = " ";

        using Font font = MakeFont(pixelSize, bold);
        using var format = new StringFormat(StringFormat.GenericTypographic)
        {
            FormatFlags = StringFormatFlags.MeasureTrailingSpaces,
        };

        SizeF measured;
        using (var probe = Graphics.FromHwnd(IntPtr.Zero))
        {
            measured = probe.MeasureString(text, font, new PointF(0, 0), format);
        }

        int w = Math.Max(2, (int)MathF.Ceiling(measured.Width) + 4);
        int h = Math.Max(2, (int)MathF.Ceiling(measured.Height) + 4);

        Bitmap bmp = NewCanvas(w, h);
        using (var g = Graphics.FromImage(bmp))
        {
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            using var brush = new SolidBrush(color);
            g.DrawString(text, font, brush, new PointF(2, 2), format);
        }
        return Bake(bmp);
    }
}