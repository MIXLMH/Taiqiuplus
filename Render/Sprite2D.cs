using System;

namespace Taiqiuplus;

/// <summary>一个待绘制的精灵（设备像素坐标）。</summary>
public struct Sprite2D
{
    public int Texture;
    public float X, Y, W, H;
    public float SrcU, SrcV, SrcW, SrcH;
    /// <summary>绕目标矩形中心旋转（弧度）。</summary>
    public float Rotation;
    /// <summary>0xAARRGGBB 叠加色。</summary>
    public uint Tint;
    /// <summary>为 true 时按纯色块绘制（GDI+ 后端走快速路径）。</summary>
    public bool Solid;

    public static Sprite2D Image(int texture, float x, float y, float w, float h)
    {
        return new Sprite2D
        {
            Texture = texture,
            X = x,
            Y = y,
            W = w,
            H = h,
            SrcU = 0f,
            SrcV = 0f,
            SrcW = 1f,
            SrcH = 1f,
            Tint = 0xFFFFFFFF,
        };
    }

    public static Sprite2D Part(int texture, float x, float y, float w, float h,
        float u, float v, float uw, float vh, float rotation = 0f, uint tint = 0xFFFFFFFF)
    {
        return new Sprite2D
        {
            Texture = texture,
            X = x,
            Y = y,
            W = w,
            H = h,
            SrcU = u,
            SrcV = v,
            SrcW = uw,
            SrcH = vh,
            Rotation = rotation,
            Tint = tint,
        };
    }

    public static Sprite2D Fill(int texture, float x, float y, float w, float h, uint argb)
    {
        Sprite2D s = Image(texture, x, y, w, h);
        s.Tint = argb;
        s.Solid = true;
        return s;
    }
}