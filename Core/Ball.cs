using System;
using System.Drawing;
using System.Numerics;

namespace Taiqiuplus;

public sealed class Ball
{
    public Ball(int number, Vector2 position)
    {
        Number = number;
        Position = position;
        Radius = Table.BallRadius;
    }

    public int Number { get; }
    public bool IsCue => Number == 0;
    public float Radius { get; }
    public Vector2 Position { get; set; }
    public Vector2 Velocity { get; set; }
    /// <summary>仍在台面上（未被击入袋）。</summary>
    public bool OnTable { get; set; } = true;
    /// <summary>本杆被击入袋。</summary>
    public bool PottedThisShot { get; set; }

    public Color Color => Table.BallColors[Math.Clamp(Number, 0, 15)];
    public bool IsStripe => Table.IsStripe(Number);

    public float Speed => Velocity.Length();

    public void Stop() => Velocity = Vector2.Zero;

    public Ball Clone() => new(Number, Position)
    {
        Velocity = Velocity,
        OnTable = OnTable,
        PottedThisShot = PottedThisShot,
    };
}