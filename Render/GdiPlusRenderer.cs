using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace Taiqiuplus;

/// <summary>GDI+ 兜底渲染后端：任何显卡都能跑，作为最低一级降级。</summary>
public sealed class GdiPlusRenderer : IRenderer
{
    private readonly IntPtr _hwnd;
    private readonly Dictionary<int, Bitmap> _textures = new();
    private int _nextHandle = 1;
    private Graphics? _graphics;
    private Bitmap? _backBuffer;
    private bool _disposed;

    public GdiPlusRenderer(IntPtr hwnd, int width, int height)
    {
        _hwnd = hwnd;
        Width = Math.Max(1, width);
        Height = Math.Max(1, height);
    }

    /// <summary>当前帧的离屏画布；控件在 OnPaint 里把它整块贴到窗口，避免被重绘擦除。</summary>
    public Bitmap? BackBuffer => _backBuffer;

    public string Name => "GDI+ 自绘（软件）";
    public int Tier => 2;
    public bool IsLost => false;
    public int Width { get; private set; }
    public int Height { get; private set; }

    public int CreateTexture(int width, int height, byte[] bgra, bool linearFilter)
    {
        if (_disposed) return 0;
        width = Math.Max(1, width);
        height = Math.Max(1, height);

        var bmp = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        BitmapData? info = null;
        try
        {
            info = bmp.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.WriteOnly,
                PixelFormat.Format32bppArgb);
            for (int y = 0; y < height; y++)
            {
                IntPtr dst = info.Scan0 + y * info.Stride;
                System.Runtime.InteropServices.Marshal.Copy(bgra, y * width * 4, dst, width * 4);
            }
        }
        finally
        {
            if (info != null) bmp.UnlockBits(info);
        }

        int handle = _nextHandle++;
        _textures[handle] = bmp;
        return handle;
    }

    public void ReleaseTexture(int handle)
    {
        if (_textures.TryGetValue(handle, out Bitmap? bmp))
        {
            bmp.Dispose();
            _textures.Remove(handle);
        }
    }

    public void BeginFrame(uint clearArgb)
    {
        if (_disposed) return;

        if (_backBuffer == null || _backBuffer.Width != Width || _backBuffer.Height != Height)
        {
            _graphics?.Dispose();
            _graphics = null;
            _backBuffer?.Dispose();
            _backBuffer = new Bitmap(Width, Height, PixelFormat.Format32bppPArgb);
        }

        if (_graphics == null)
        {
            _graphics = Graphics.FromImage(_backBuffer);
            _graphics.SmoothingMode = SmoothingMode.AntiAlias;
            _graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
            _graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
            _graphics.CompositingMode = CompositingMode.SourceOver;
        }

        var color = Color.FromArgb(
            (int)((clearArgb >> 24) & 0xFF),
            (int)((clearArgb >> 16) & 0xFF),
            (int)((clearArgb >> 8) & 0xFF),
            (int)(clearArgb & 0xFF));
        _graphics.Clear(color);
    }

    public void Draw(List<Sprite2D> sprites)
    {
        if (_disposed || _graphics == null) return;

        foreach (Sprite2D s in sprites)
        {
            Color tint = Color.FromArgb(
                (int)((s.Tint >> 24) & 0xFF),
                (int)((s.Tint >> 16) & 0xFF),
                (int)((s.Tint >> 8) & 0xFF),
                (int)(s.Tint & 0xFF));

            if (s.Solid)
            {
                using var brush = new SolidBrush(tint);
                _graphics.FillRectangle(brush, s.X, s.Y, s.W, s.H);
                continue;
            }

            if (!_textures.TryGetValue(s.Texture, out Bitmap? bmp)) continue;

            float srcX = s.SrcU * bmp.Width;
            float srcY = s.SrcV * bmp.Height;
            float srcW = s.SrcW * bmp.Width;
            float srcH = s.SrcH * bmp.Height;
            if (srcW <= 0.5f || srcH <= 0.5f) continue;

            GraphicsState state = _graphics.Save();
            if (MathF.Abs(s.Rotation) > 0.0001f)
            {
                float cx = s.X + s.W * 0.5f;
                float cy = s.Y + s.H * 0.5f;
                _graphics.TranslateTransform(cx, cy);
                _graphics.RotateTransform(s.Rotation * 180f / MathF.PI);
                _graphics.TranslateTransform(-cx, -cy);
            }

            var destRect = new RectangleF(s.X, s.Y, s.W, s.H);
            var srcRect = new RectangleF(srcX, srcY, srcW, srcH);
            _graphics.DrawImage(bmp, destRect, srcRect, GraphicsUnit.Pixel);

            _graphics.Restore(state);
        }
    }

    public void EndFrame()
    {
        // 画面已在离屏位图里，由控件 OnPaint 贴到窗口
    }

    public void Resize(int width, int height)
    {
        Width = Math.Max(1, width);
        Height = Math.Max(1, height);
        _graphics?.Dispose();
        _graphics = null;
        _backBuffer?.Dispose();
        _backBuffer = null;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _graphics?.Dispose();
        _graphics = null;
        _backBuffer?.Dispose();
        _backBuffer = null;
        foreach (Bitmap bmp in _textures.Values) bmp.Dispose();
        _textures.Clear();
    }
}