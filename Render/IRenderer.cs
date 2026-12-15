using System;
using System.Collections.Generic;

namespace Taiqiuplus;

public interface IRenderer : IDisposable
{
    /// <summary>后端名称，例如 “Direct3D 11 (FL11_0)”。</summary>
    string Name { get; }

    /// <summary>0 = 硬件 DX11，1 = 软件 DX11(WARP)，2 = GDI+。</summary>
    int Tier { get; }

    bool IsLost { get; }

    int Width { get; }

    int Height { get; }

    /// <summary>创建纹理，返回句柄。</summary>
    int CreateTexture(int width, int height, byte[] bgra, bool linearFilter);

    void ReleaseTexture(int handle);

    void BeginFrame(uint clearArgb);

    void Draw(List<Sprite2D> sprites);

    void EndFrame();

    void Resize(int width, int height);
}

public static class ColorUtil
{
    public static uint Argb(byte a, byte r, byte g, byte b) =>
        (uint)((a << 24) | (r << 16) | (g << 8) | b);

    public static uint WithAlpha(uint argb, byte alpha) =>
        (argb & 0x00FFFFFFu) | ((uint)alpha << 24);
}