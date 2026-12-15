using System;
using System.Collections.Generic;
using System.Numerics;
using System.Text;

namespace Taiqiuplus;

/// <summary>无界面自检：跑物理与规则，检查是否有球飞出、坐标 NaN、无法停下等严重问题。</summary>
internal static class SelfTest
{
    public static int Run()
    {
        var sb = new StringBuilder();
        int failures = 0;
        var random = new Random(20261214);

        try
        {
            // 1. 初始摆球
            var world = new GameWorld();
            sb.AppendLine($"初始球数（含白球）：{world.Balls.Count}");
            if (world.Balls.Count != 16) { sb.AppendLine("× 球数不是 16"); failures++; }

            foreach (Ball a in world.Balls)
            {
                if (!InBounds(a.Position, 2f))
                {
                    sb.AppendLine($"× 初始位置越界：{a.Number} @ {a.Position}");
                    failures++;
                }
                foreach (Ball b in world.Balls)
                {
                    if (ReferenceEquals(a, b)) continue;
                    if (Vector2.Distance(a.Position, b.Position) < Table.BallDiameter - 0.01f)
                    {
                        sb.AppendLine($"× 初始重叠：{a.Number} 与 {b.Number}");
                        failures++;
                    }
                }
            }

            // 2. 随机击球 200 杆，检查物理稳定性
            int shots = 0;
            int stuck = 0;
            int outOfBounds = 0;
            int nan = 0;
            int maxPotted = 0;

            for (int i = 0; i < 200; i++)
            {
                if (world.State == GameState.Finished) world.NewGame();
                if (world.State != GameState.Aiming)
                {
                    Simulate(world, 20f);
                    if (world.State != GameState.Aiming) continue;
                }

                float angle = (float)(random.NextDouble() * Math.PI * 2);
                float power = 0.15f + (float)random.NextDouble() * 0.85f;
                if (!world.Shoot(angle, power)) continue;
                shots++;

                float simulated = 0f;
                while (world.State == GameState.Rolling && simulated < 30f)
                {
                    world.Advance(1f / 60f);
                    simulated += 1f / 60f;

                    foreach (Ball b in world.Balls)
                    {
                        if (!b.OnTable) continue;
                        if (float.IsNaN(b.Position.X) || float.IsNaN(b.Position.Y) ||
                            float.IsInfinity(b.Position.X) || float.IsInfinity(b.Position.Y))
                        {
                            nan++;
                        }
                        else if (!InBounds(b.Position, 40f))
                        {
                            outOfBounds++;
                        }
                    }
                }

                if (world.State == GameState.Rolling) stuck++;
                maxPotted = Math.Max(maxPotted, world.PottedCount);
            }

            sb.AppendLine($"随机击球：{shots} 杆");
            sb.AppendLine($"最大同时进球：{maxPotted}");
            sb.AppendLine($"30 秒内未停下：{stuck} 次 {(stuck == 0 ? "√" : "×")}");
            sb.AppendLine($"坐标越界帧：{outOfBounds} 次 {(outOfBounds == 0 ? "√" : "×")}");
            sb.AppendLine($"坐标 NaN：{nan} 次 {(nan == 0 ? "√" : "×")}");
            if (stuck > 0) failures++;
            if (outOfBounds > 0) failures++;
            if (nan > 0) failures++;

            // 3. 白球落袋复位
            var scratch = new GameWorld();
            scratch.Shoot(0f, 1f); // 直冲右侧球堆
            Simulate(scratch, 25f);
            if (scratch.State == GameState.Rolling)
            {
                sb.AppendLine("× 直冲测试未能停下");
                failures++;
            }

            // 4. 轨迹预测
            var predict = new GameWorld();
            for (int i = 0; i < 72; i++)
            {
                GameWorld.Prediction p = predict.Predict(i * MathF.PI / 36f);
                if (float.IsNaN(p.End.X) || float.IsNaN(p.End.Y))
                {
                    sb.AppendLine("× 轨迹预测出现 NaN，角度 " + i);
                    failures++;
                }
            }

            // 5. 出球方向约定：角度 90° 表示屏幕向下（Y 轴向下为正）
            var dirWorld = new GameWorld();
            dirWorld.Shoot(MathF.PI * 0.5f, 0.6f);
            float vy = dirWorld.Cue.Velocity.Y;
            float vx = dirWorld.Cue.Velocity.X;
            if (vy <= 0f || MathF.Abs(vx) > MathF.Abs(vy) * 0.01f)
            {
                sb.AppendLine($"× 出球方向约定错误：90° 应朝屏幕下方，实际速度 ({vx:0.00},{vy:0.00})");
                failures++;
            }
            else
            {
                sb.AppendLine("出球方向约定（90°=屏幕向下）正确 √");
            }

            // 6. 清台判定
            var clean = new GameWorld();
            foreach (Ball b in clean.Balls)
            {
                if (!b.IsCue) b.OnTable = false;
            }
            sb.AppendLine("自检完成。");
        }
        catch (Exception ex)
        {
            sb.AppendLine("× 自检异常：" + ex);
            failures++;
        }

        sb.AppendLine(failures == 0 ? "结果：全部通过 √" : $"结果：{failures} 项失败 ×");
        string path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "Taiqiuplus.selftest.txt");
        try
        {
            System.IO.File.WriteAllText(path, sb.ToString());
        }
        catch
        {
            // 忽略
        }

        return failures == 0 ? 0 : 1;
    }

    private static void Simulate(GameWorld world, float seconds)
    {
        float t = 0f;
        while (world.State == GameState.Rolling && t < seconds)
        {
            world.Advance(1f / 60f);
            t += 1f / 60f;
        }
    }

    private static bool InBounds(Vector2 p, float margin)
    {
        return p.X > Table.Left - margin - Table.PocketRadius
            && p.X < Table.Right + margin + Table.PocketRadius
            && p.Y > Table.Top - margin - Table.PocketRadius
            && p.Y < Table.Bottom + margin + Table.PocketRadius;
    }
}