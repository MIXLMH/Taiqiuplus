using System;
using System.Collections.Generic;
using System.Numerics;

namespace Taiqiuplus;

public enum GameState
{
    /// <summary>可以瞄准/击球。</summary>
    Aiming,
    /// <summary>球在滚动。</summary>
    Rolling,
    /// <summary>全部清台，本局结束。</summary>
    Finished,
}

/// <summary>台球物理与规则（无渲染依赖，可在自检中直接跑）。</summary>
public sealed class GameWorld
{
    // —— 物理常量（逻辑单位/秒）——
    private const float Friction = 250f;            // 台呢滚动阻力
    private const float BallRestitution = 0.94f;    // 球球恢复系数
    private const float CushionRestitution = 0.82f; // 库边恢复系数
    private const float CushionFriction = 0.985f;   // 库边切向摩擦
    private const float MinSpeed = 3.5f;            // 静止阈值
    private const float MaxShotSpeed = 1900f;
    private const float FixedStep = 1f / 240f;
    private const float PocketCapture = 0.86f;      // 入袋判定系数

    private float _accumulator;

    public List<Ball> Balls { get; } = new();
    public Ball Cue => Balls[0];
    public GameState State { get; private set; } = GameState.Aiming;

    public int Score { get; private set; }
    public int Shots { get; private set; }
    public int PottedCount { get; private set; }
    public int Fouls { get; private set; }

    /// <summary>当前瞄准角度（弧度）。</summary>
    public float AimAngle { get; set; }
    /// <summary>当前力度 0..1。</summary>
    public float Power { get; set; }

    public string Hint { get; private set; } = "按住并向反方向拖动瞄准，松手击球";

    public event Action<string>? Message;

    public GameWorld()
    {
        NewGame();
    }

    // ————————————————————————————— 开局 —————————————————————————————

    public void NewGame()
    {
        Balls.Clear();
        Score = 0;
        Shots = 0;
        PottedCount = 0;
        Fouls = 0;
        AimAngle = 0f;
        Power = 0f;
        State = GameState.Aiming;
        _accumulator = 0f;

        Balls.Add(new Ball(0, Table.HeadSpot));

        int[] rack = Table.RackRows;
        int i = 0;
        foreach (Vector2 p in Table.RackPositions())
        {
            if (i >= rack.Length) break;
            Balls.Add(new Ball(rack[i], p));
            i++;
        }

        Hint = "按住球桌拖动可调整球杆方向与力度，松手击球";
        Message?.Invoke("新的一局开始，共 15 颗目标球");
    }

    /// <summary>重新摆球（保留总分与杆数）。</summary>
    public void RackAgain()
    {
        if (State == GameState.Rolling) return;

        Balls.Clear();
        Balls.Add(new Ball(0, Table.HeadSpot));
        int[] rack = Table.RackRows;
        int i = 0;
        foreach (Vector2 p in Table.RackPositions())
        {
            if (i >= rack.Length) break;
            Balls.Add(new Ball(rack[i], p));
            i++;
        }

        PottedCount = 0;
        Power = 0f;
        State = GameState.Aiming;
        Hint = "已重新摆球";
        Message?.Invoke("重新摆球完成");
    }

    // ————————————————————————————— 击球 —————————————————————————————

    public bool CanShoot => State == GameState.Aiming && Cue.OnTable;

    /// <summary>按角度与力度出杆。power 取 0..1。</summary>
    public bool Shoot(float angle, float power)
    {
        if (!CanShoot) return false;
        power = Math.Clamp(power, 0.02f, 1f);
        AimAngle = angle;
        Power = power;

        float speed = 260f + power * (MaxShotSpeed - 260f);
        Cue.Velocity = new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * speed;
        foreach (Ball b in Balls) b.PottedThisShot = false;

        Shots++;
        State = GameState.Rolling;
        Hint = "球在滚动…";
        return true;
    }

    // ————————————————————————————— 推进 —————————————————————————————

    public void Advance(float deltaSeconds)
    {
        if (deltaSeconds <= 0f) return;
        if (deltaSeconds > 0.1f) deltaSeconds = 0.1f;

        if (State != GameState.Rolling)
        {
            _accumulator = 0f;
            return;
        }

        _accumulator += deltaSeconds;
        int guard = 0;
        while (_accumulator >= FixedStep && guard < 32)
        {
            StepPhysics(FixedStep);
            _accumulator -= FixedStep;
            guard++;
        }

        if (_accumulator > FixedStep * 32) _accumulator = 0f;

        if (State == GameState.Rolling && AllStopped()) EndShot();
    }

    private bool AllStopped()
    {
        foreach (Ball b in Balls)
        {
            if (b.OnTable && b.Velocity.LengthSquared() > 0.01f) return false;
        }
        return true;
    }

    // ————————————————————————————— 物理 —————————————————————————————

    private void StepPhysics(float dt)
    {
        // 1) 摩擦 + 位移
        foreach (Ball b in Balls)
        {
            if (!b.OnTable) continue;
            float speed = b.Velocity.Length();
            if (speed <= 0.0001f)
            {
                b.Velocity = Vector2.Zero;
                continue;
            }

            float delta = Friction * dt;
            if (speed <= delta || speed < MinSpeed)
            {
                b.Velocity = Vector2.Zero;
            }
            else
            {
                b.Velocity -= b.Velocity / speed * delta;
            }

            b.Position += b.Velocity * dt;
        }

        // 2) 球与球
        for (int i = 0; i < Balls.Count; i++)
        {
            Ball a = Balls[i];
            if (!a.OnTable) continue;
            for (int j = i + 1; j < Balls.Count; j++)
            {
                Ball b = Balls[j];
                if (!b.OnTable) continue;
                ResolveBallCollision(a, b);
            }
        }

        // 3) 袋口与库边
        foreach (Ball b in Balls)
        {
            if (!b.OnTable) continue;
            if (TryPocket(b)) continue;
            ResolveCushions(b);
        }
    }

    private static void ResolveBallCollision(Ball a, Ball b)
    {
        Vector2 delta = b.Position - a.Position;
        float distSq = delta.LengthSquared();
        float minDist = a.Radius + b.Radius;
        if (distSq >= minDist * minDist || distSq < 1e-6f) return;

        float dist = MathF.Sqrt(distSq);
        Vector2 normal = delta / dist;
        float overlap = minDist - dist;

        a.Position -= normal * (overlap * 0.5f);
        b.Position += normal * (overlap * 0.5f);

        Vector2 relative = b.Velocity - a.Velocity;
        float along = Vector2.Dot(relative, normal);
        if (along >= 0f) return; // 正在分离

        float impulse = -(1f + BallRestitution) * along * 0.5f;
        a.Velocity -= normal * impulse;
        b.Velocity += normal * impulse;
    }

    private static bool TryPocket(Ball b)
    {
        float capture = Table.PocketRadius * PocketCapture;
        foreach (Vector2 pocket in Table.Pockets)
        {
            if (Vector2.DistanceSquared(b.Position, pocket) <= capture * capture)
            {
                b.OnTable = false;
                b.PottedThisShot = true;
                b.Stop();
                b.Position = pocket;
                return true;
            }
        }
        return false;
    }

    private static bool NearPocketMouth(Vector2 position)
    {
        float mouth = Table.PocketRadius * 1.75f;
        foreach (Vector2 pocket in Table.Pockets)
        {
            if (Vector2.DistanceSquared(position, pocket) <= mouth * mouth) return true;
        }
        return false;
    }

    private static void ResolveCushions(Ball b)
    {
        float r = b.Radius;
        float left = Table.Left + r;
        float right = Table.Right - r;
        float top = Table.Top + r;
        float bottom = Table.Bottom - r;

        Vector2 pos = b.Position;
        Vector2 vel = b.Velocity;
        bool mouth = NearPocketMouth(pos);

        if (!mouth && pos.X < left)
        {
            pos.X = left;
            if (vel.X < 0)
            {
                vel.X = -vel.X * CushionRestitution;
                vel.Y *= CushionFriction;
            }
        }
        else if (!mouth && pos.X > right)
        {
            pos.X = right;
            if (vel.X > 0)
            {
                vel.X = -vel.X * CushionRestitution;
                vel.Y *= CushionFriction;
            }
        }

        if (!mouth && pos.Y < top)
        {
            pos.Y = top;
            if (vel.Y < 0)
            {
                vel.Y = -vel.Y * CushionRestitution;
                vel.X *= CushionFriction;
            }
        }
        else if (!mouth && pos.Y > bottom)
        {
            pos.Y = bottom;
            if (vel.Y > 0)
            {
                vel.Y = -vel.Y * CushionRestitution;
                vel.X *= CushionFriction;
            }
        }

        // 极端情况下防止球飞出场景
        pos.X = Math.Clamp(pos.X, Table.Left - r * 3f, Table.Right + r * 3f);
        pos.Y = Math.Clamp(pos.Y, Table.Top - r * 3f, Table.Bottom + r * 3f);

        b.Position = pos;
        b.Velocity = vel;
    }

    // ————————————————————————————— 一杆结束 —————————————————————————————

    private void EndShot()
    {
        int gained = 0;
        int pottedNow = 0;
        bool cuePotted = false;

        foreach (Ball b in Balls)
        {
            if (b.OnTable) continue;
            if (b.IsCue)
            {
                if (b.PottedThisShot) cuePotted = true;
                continue;
            }
            if (b.PottedThisShot)
            {
                pottedNow++;
                gained += b.Number;
            }
        }

        PottedCount += pottedNow;
        Score += gained;

        foreach (Ball b in Balls) b.Stop();

        string msg;
        if (cuePotted)
        {
            Fouls++;
            Score = Math.Max(0, Score - 5);
            PlaceCueBall();
            msg = pottedNow > 0
                ? $"进 {pottedNow} 颗（+{gained}），但白球落袋，罚 5 分"
                : "白球落袋，罚 5 分，白球已复位";
        }
        else if (pottedNow > 0)
        {
            msg = $"进了 {pottedNow} 颗球，+{gained} 分";
        }
        else
        {
            msg = "空杆，继续加油";
        }

        foreach (Ball b in Balls) b.PottedThisShot = false;

        if (PottedCount >= 15)
        {
            State = GameState.Finished;
            Hint = "清台完成！";
            Message?.Invoke(msg + $"，全清台！总得分 {Score}，共用 {Shots} 杆");
            Finished?.Invoke();
            return;
        }

        State = GameState.Aiming;
        Power = 0f;
        Hint = cuePotted ? "白球已复位，重新瞄准" : "瞄准并击球";
        Message?.Invoke(msg);
    }

    public event Action? Finished;

    private void PlaceCueBall()
    {
        Ball cue = Cue;
        Vector2 spot = Table.HeadSpot;
        if (IsFree(spot, cue)) { cue.Position = spot; cue.OnTable = true; cue.Stop(); return; }

        // 沿中线向两侧寻找空位
        for (float offset = Table.BallDiameter; offset < Table.Play.Width * 0.5f; offset += Table.BallDiameter)
        {
            foreach (float sign in new[] { 1f, -1f })
            {
                var candidate = new Vector2(
                    Math.Clamp(spot.X + offset * sign, Table.Left + cue.Radius, Table.Right - cue.Radius),
                    spot.Y);
                if (IsFree(candidate, cue))
                {
                    cue.Position = candidate;
                    cue.OnTable = true;
                    cue.Stop();
                    return;
                }
            }
        }

        cue.Position = spot;
        cue.OnTable = true;
        cue.Stop();
    }

    private bool IsFree(Vector2 position, Ball self)
    {
        foreach (Ball b in Balls)
        {
            if (ReferenceEquals(b, self) || !b.OnTable) continue;
            if (Vector2.DistanceSquared(b.Position, position) < MathF.Pow(b.Radius + self.Radius, 2)) return false;
        }
        return position.X > Table.Left + self.Radius && position.X < Table.Right - self.Radius
            && position.Y > Table.Top + self.Radius && position.Y < Table.Bottom - self.Radius;
    }

    // ————————————————————————————— 轨迹预测 —————————————————————————————

    public readonly struct Prediction
    {
        public readonly bool HitBall;
        public readonly Vector2 End;
        public readonly Vector2 ObjectBallCenter;
        public readonly Vector2 ObjectBallDirection;

        public Prediction(bool hitBall, Vector2 end, Vector2 objectCenter, Vector2 objectDir)
        {
            HitBall = hitBall;
            End = end;
            ObjectBallCenter = objectCenter;
            ObjectBallDirection = objectDir;
        }
    }

    /// <summary>从白球沿 angle 射线，找出第一个碰撞点（球或库边）。</summary>
    public Prediction Predict(float angle)
    {
        Vector2 origin = Cue.Position;
        Vector2 dir = new(MathF.Cos(angle), MathF.Sin(angle));

        float best = float.MaxValue;
        bool hitBall = false;
        Vector2 hitCenter = default;
        Vector2 objDir = default;

        float radiusSum = Table.BallRadius * 2f;

        foreach (Ball b in Balls)
        {
            if (!b.OnTable || b.IsCue) continue;
            Vector2 toBall = b.Position - origin;
            float proj = Vector2.Dot(toBall, dir);
            if (proj <= 0f) continue;
            float perpSq = toBall.LengthSquared() - proj * proj;
            if (perpSq > radiusSum * radiusSum) continue;
            float back = MathF.Sqrt(MathF.Max(0f, radiusSum * radiusSum - perpSq));
            float t = proj - back;
            if (t < 0f || t >= best) continue;
            best = t;
            hitBall = true;
            hitCenter = b.Position;
            Vector2 normal = Vector2.Normalize(b.Position - (origin + dir * t));
            objDir = normal;
        }

        // 库边
        float wallT = WallDistance(origin, dir);
        if (wallT < best)
        {
            best = wallT;
            hitBall = false;
        }

        if (best == float.MaxValue) best = 0f;
        Vector2 end = origin + dir * best;
        return new Prediction(hitBall, end, hitCenter, objDir);
    }

    private static float WallDistance(Vector2 origin, Vector2 dir)
    {
        float t = float.MaxValue;
        if (dir.X > 1e-4f) t = MathF.Min(t, (Table.Right - origin.X) / dir.X);
        if (dir.X < -1e-4f) t = MathF.Min(t, (Table.Left - origin.X) / dir.X);
        if (dir.Y > 1e-4f) t = MathF.Min(t, (Table.Bottom - origin.Y) / dir.Y);
        if (dir.Y < -1e-4f) t = MathF.Min(t, (Table.Top - origin.Y) / dir.Y);
        return MathF.Max(0f, t);
    }
}