using System;
using System.Collections.Generic;
using System.Drawing;
using System.Numerics;

namespace Taiqiuplus;

/// <summary>球桌几何：逻辑坐标（不随窗口大小变化）。</summary>
public static class Table
{
    /// <summary>场景逻辑宽度。</summary>
    public const float SceneWidth = 1080f;
    /// <summary>场景逻辑高度。</summary>
    public const float SceneHeight = 620f;

    /// <summary>球台边库（木框）宽度。</summary>
    public const float RailWidth = 32f;

    /// <summary>台呢（有效击球区）。</summary>
    public static readonly RectangleF Play = new(44f, 80f, 992f, 496f);

    public static float Left => Play.Left;
    public static float Top => Play.Top;
    public static float Right => Play.Right;
    public static float Bottom => Play.Bottom;
    public static float CenterX => Play.Left + Play.Width / 2f;
    public static float CenterY => Play.Top + Play.Height / 2f;

    /// <summary>整个球台外框（含木框）。</summary>
    public static RectangleF Frame => RectangleF.FromLTRB(
        Play.Left - RailWidth,
        Play.Top - RailWidth,
        Play.Right + RailWidth,
        Play.Bottom + RailWidth);

    public const float BallRadius = 11f;
    public const float BallDiameter = BallRadius * 2f;
    public const float PocketRadius = 21f;

    /// <summary>开球点与置球点。</summary>
    public static Vector2 HeadSpot => new(Play.Left + Play.Width * 0.25f, CenterY);
    public static Vector2 FootSpot => new(Play.Left + Play.Width * 0.75f, CenterY);

    public static Vector2[] BuildPockets()
    {
        // 角袋稍微向外挪一点，视觉上更自然
        const float ox = 4f;
        return new[]
        {
            new Vector2(Play.Left - ox * 0.2f, Play.Top - ox * 0.2f),
            new Vector2(CenterX, Play.Top - ox * 0.5f),
            new Vector2(Play.Right + ox * 0.2f, Play.Top - ox * 0.2f),
            new Vector2(Play.Left - ox * 0.2f, Play.Bottom + ox * 0.2f),
            new Vector2(CenterX, Play.Bottom + ox * 0.5f),
            new Vector2(Play.Right + ox * 0.2f, Play.Bottom + ox * 0.2f),
        };
    }

    public static readonly Vector2[] Pockets = BuildPockets();

    /// <summary>标准 16 球颜色。</summary>
    public static readonly Color[] BallColors =
    {
        Color.White,        // 0 白球
        Color.FromArgb(255, 214, 40),   // 1 黄
        Color.FromArgb(30, 80, 190),    // 2 蓝
        Color.FromArgb(205, 40, 45),    // 3 红
        Color.FromArgb(120, 60, 150),   // 4 紫
        Color.FromArgb(235, 130, 30),   // 5 橙
        Color.FromArgb(20, 130, 80),    // 6 绿
        Color.FromArgb(140, 30, 45),    // 7 栗
        Color.FromArgb(28, 28, 30),     // 8 黑
        Color.FromArgb(255, 214, 40),   // 9
        Color.FromArgb(30, 80, 190),    // 10
        Color.FromArgb(205, 40, 45),    // 11
        Color.FromArgb(120, 60, 150),   // 12
        Color.FromArgb(235, 130, 30),   // 13
        Color.FromArgb(20, 130, 80),    // 14
        Color.FromArgb(140, 30, 45),    // 15
    };

    public static bool IsStripe(int number) => number >= 9 && number <= 15;

    /// <summary>5+4+3+2+1 三角摆位（1 号在顶点，靠近白球）。</summary>
    public static readonly int[] RackRows =
    {
        1,
        2, 9,
        10, 8, 3,
        11, 4, 12, 5,
        13, 6, 14, 7, 15,
    };

    public static IEnumerable<Vector2> RackPositions()
    {
        float dx = BallDiameter * 0.8660254f; // 行间距
        int index = 0;
        for (int row = 0; row < 5; row++)
        {
            int count = row + 1;
            float x = FootSpot.X + row * dx;
            float y0 = CenterY - (count - 1) * BallRadius;
            for (int i = 0; i < count; i++)
            {
                index++;
                yield return new Vector2(x, y0 + i * BallDiameter);
            }
            if (index > 20) yield break;
        }
    }
}