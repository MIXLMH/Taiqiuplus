using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Numerics;
using System.Windows.Forms;

namespace Taiqiuplus;

/// <summary>
/// 自绘控件：继承 Control，自己画球桌、球、球杆与 HUD，并处理触屏（鼠标消息）拖动瞄准、松手击球。
/// 绘制交给可降级的渲染后端（DX11 → WARP → GDI+）。
/// </summary>
public sealed class GameControl : Control
{
    private readonly GameWorld _world = new();
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 15 };
    private readonly Stopwatch _clock = Stopwatch.StartNew();

    private GameSettings _settings;
    private IRenderer? _renderer;
    private TextTextureCache? _texts;

    private double _lastTime;
    private double _fpsAccum;
    private int _fpsFrames;
    private float _fps;

    private int _texTable;
    private int _texAtlas;
    private int _texStick;
    private int _texShadow;
    private int _texWhite;

    private float _scale = 1f;
    private PointF _offset;

    private bool _dragging;
    private float _dragPower;
    private bool _locked;

    /// <summary>家长控制（可为空表示不启用）。</summary>
    [System.ComponentModel.Browsable(false)]
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public ParentalControl? Parental { get; set; }

    public bool Locked => _locked;

    public GameControl(GameSettings settings)
    {
        _settings = settings;

        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.Opaque | ControlStyles.Selectable | ControlStyles.ResizeRedraw, true);
        TabStop = true;
        BackColor = Color.FromArgb(14, 20, 24);
        MinimumSize = new Size(480, 320);

        _timer.Tick += OnTick;
        _world.Message += msg => Message?.Invoke(msg);
        _world.Finished += () => GameFinished?.Invoke(this, EventArgs.Empty);
    }

    // ————————————————————————— 对外接口 —————————————————————————

    public event Action<string>? Message;
    public event EventHandler? StatusChanged;
    public event EventHandler? RendererChanged;
    public event EventHandler? GameFinished;

    public GameSettings Settings => _settings;

    public string RendererName => _renderer?.Name ?? "未初始化";

    public string RendererLog { get; private set; } = string.Empty;

    public string FeatureLevel => _renderer is D3D11Renderer d3d ? d3d.FeatureLevel : "-";

    public int RenderTier => _renderer?.Tier ?? 3;

    public int Score => _world.Score;
    public int Shots => _world.Shots;
    public int Potted => _world.PottedCount;
    public int Fouls => _world.Fouls;
    public string Hint => _world.Hint;
    public GameState State => _world.State;

    public string StatusText => _world.State switch
    {
        GameState.Rolling => "球在滚动…",
        GameState.Finished => "已清台",
        _ => $"瞄准中（{_world.AimAngle * 180f / MathF.PI:0}°）",
    };

    public void StartNewGame()
    {
        if (_locked) return;
        _world.NewGame();
        _dragging = false;
        _dragPower = 0f;
        StatusChanged?.Invoke(this, EventArgs.Empty);
    }

    public void RackAgain()
    {
        if (_locked) return;
        _world.RackAgain();
        _dragging = false;
        _dragPower = 0f;
        StatusChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>应用新设置；渲染相关项变化时重建后端。</summary>
    public void ApplySettings(GameSettings settings)
    {
        bool needsRebuild = _settings.Backend != settings.Backend
                            || _settings.Quality != settings.Quality
                            || _settings.AllowSoftwareFallback != settings.AllowSoftwareFallback;

        _settings = settings;
        if (needsRebuild) RebuildRenderer();
        StatusChanged?.Invoke(this, EventArgs.Empty);
    }

    // ————————————————————————— 生命周期 —————————————————————————

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        RebuildRenderer();
        _lastTime = _clock.Elapsed.TotalSeconds;
        _timer.Start();
    }

    protected override void OnHandleDestroyed(EventArgs e)
    {
        _timer.Stop();
        ReleaseRenderer();
        base.OnHandleDestroyed(e);
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        _renderer?.Resize(ClientSize.Width, ClientSize.Height);
        UpdateTransform();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (_renderer is GdiPlusRenderer gdi)
        {
            // GDI+ 后端：把离屏画布整块贴到窗口，避免逐帧直接画到窗口后被重绘擦掉
            RenderFrame();
            Bitmap? buffer = gdi.BackBuffer;
            if (buffer != null)
            {
                e.Graphics.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.NearestNeighbor;
                e.Graphics.DrawImageUnscaled(buffer, 0, 0);
            }
            return;
        }
        // DX11 直接向窗口呈现，不需要 GDI 绘制
    }

    protected override void WndProc(ref Message m)
    {
        const int WmEraseBkgnd = 0x0014;
        if (m.Msg == WmEraseBkgnd)
        {
            m.Result = (IntPtr)1;
            return;
        }
        base.WndProc(ref m);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _timer.Stop();
            _timer.Dispose();
            ReleaseRenderer();
        }
        base.Dispose(disposing);
    }

    // ————————————————————————— 渲染器 —————————————————————————

    private void ReleaseRenderer()
    {
        _texts?.Dispose();
        _texts = null;
        _renderer?.Dispose();
        _renderer = null;
        _texTable = _texAtlas = _texStick = _texShadow = _texWhite = 0;
    }

    public void RebuildRenderer()
    {
        if (!IsHandleCreated) return;

        ReleaseRenderer();

        IRenderer renderer = RendererFactory.Create(Handle, ClientSize.Width, ClientSize.Height, _settings, out string log);
        _renderer = renderer;
        RendererLog = log;
        _texts = new TextTextureCache(renderer);

        Log.Write("渲染后端：" + renderer.Name + Environment.NewLine + log);

        CreateSceneTextures(renderer);
        UpdateTransform();
        RendererChanged?.Invoke(this, EventArgs.Empty);
        StatusChanged?.Invoke(this, EventArgs.Empty);
    }

    private void CreateSceneTextures(IRenderer renderer)
    {
        float texScale = _settings.Quality switch
        {
            QualityLevel.High => 2f,
            QualityLevel.Medium => 1.5f,
            _ => 1f,
        };

        int cell = _settings.Quality switch
        {
            QualityLevel.High => 256,
            QualityLevel.Medium => 192,
            _ => 128,
        };

        (byte[] tableData, int tw, int th) = TextureFactory.TableTexture(texScale);
        _texTable = renderer.CreateTexture(tw, th, tableData, true);

        (byte[] atlasData, int aw, int ah) = TextureFactory.BallAtlas(cell);
        _texAtlas = renderer.CreateTexture(aw, ah, atlasData, true);

        (byte[] stickData, int sw, int sh) = TextureFactory.StickTexture(512, 64);
        _texStick = renderer.CreateTexture(sw, sh, stickData, true);

        (byte[] shadowData, int shw, int shh) = TextureFactory.ShadowTexture(96);
        _texShadow = renderer.CreateTexture(shw, shh, shadowData, true);

        (byte[] whiteData, int ww, int wh) = TextureFactory.WhiteTexture(8);
        _texWhite = renderer.CreateTexture(ww, wh, whiteData, false);
    }

    private void UpdateTransform()
    {
        float sw = Math.Max(1f, ClientSize.Width);
        float sh = Math.Max(1f, ClientSize.Height);
        _scale = Math.Min(sw / Table.SceneWidth, sh / Table.SceneHeight);
        if (_scale <= 0f) _scale = 0.01f;
        _offset = new PointF(
            (sw - Table.SceneWidth * _scale) * 0.5f,
            (sh - Table.SceneHeight * _scale) * 0.5f);
    }

    private PointF ToScreen(Vector2 scene) =>
        new(_offset.X + scene.X * _scale, _offset.Y + scene.Y * _scale);

    private Vector2 ToScene(PointF screen) =>
        new((screen.X - _offset.X) / _scale, (screen.Y - _offset.Y) / _scale);

    // ————————————————————————— 主循环 —————————————————————————

    private void OnTick(object? sender, EventArgs e)
    {
        double now = _clock.Elapsed.TotalSeconds;
        float dt = (float)(now - _lastTime);
        _lastTime = now;
        if (dt <= 0f) dt = 0.001f;
        if (dt > 0.08f) dt = 0.08f;

        _fpsAccum += dt;
        _fpsFrames++;
        if (_fpsAccum >= 0.5)
        {
            _fps = (float)(_fpsFrames / _fpsAccum);
            _fpsAccum = 0;
            _fpsFrames = 0;
        }

        _world.Advance(dt);

        // 家长控制：累计时长 + 判断是否锁定
        if (Parental != null)
        {
            Parental.Tick(dt);
            bool lockedNow = Parental.IsLocked;
            if (lockedNow != _locked)
            {
                _locked = lockedNow;
                if (_locked)
                {
                    _dragging = false;
                    _dragPower = 0f;
                    Capture = false;
                    Log.Write("家长控制已锁定：" + Parental.LockReason);
                }
            }
        }

        if (_renderer == null || _renderer.IsLost)
        {
            if (_renderer != null)
            {
                Log.Write("渲染器丢失，正在重建。");
                RebuildRenderer();
            }
            return;
        }

        if (_renderer is GdiPlusRenderer)
        {
            // GDI+ 后端统一走 OnPaint 呈现，避免直画窗口被重绘擦掉
            Invalidate();
        }
        else
        {
            RenderFrame();
        }

        if (_world.State == GameState.Aiming && _dragging)
        {
            // 拖动时不额外处理
        }
        StatusChanged?.Invoke(this, EventArgs.Empty);
    }

    private void RenderFrame()
    {
        IRenderer? renderer = _renderer;
        if (renderer == null) return;

        UpdateTransform();
        var sprites = new List<Sprite2D>(64);

        // 背景
        sprites.Add(Sprite2D.Fill(_texWhite, 0, 0, ClientSize.Width, ClientSize.Height, 0xFF0E1418));

        // 球桌
        if (_texTable != 0)
        {
            sprites.Add(Sprite2D.Image(_texTable,
                _offset.X, _offset.Y,
                Table.SceneWidth * _scale, Table.SceneHeight * _scale));
        }

        // 球的阴影与球体
        foreach (Ball ball in _world.Balls)
        {
            if (!ball.OnTable) continue;

            float r = Table.BallRadius * _scale;
            PointF p = ToScreen(ball.Position);

            if (_texShadow != 0)
            {
                float sr = r * 1.55f;
                sprites.Add(Sprite2D.Image(_texShadow,
                    p.X - sr + r * 0.28f, p.Y - sr * 0.9f + r * 0.42f, sr * 2f, sr * 1.8f));
            }

            if (_texAtlas != 0)
            {
                int n = Math.Clamp(ball.Number, 0, 15);
                float u = (n % 4) * 0.25f;
                float v = (n / 4) * 0.25f;
                sprites.Add(Sprite2D.Part(_texAtlas,
                    p.X - r, p.Y - r, r * 2f, r * 2f, u, v, 0.25f, 0.25f));
            }
        }

        // 瞄准辅助与球杆
        if (_world.State == GameState.Aiming)
        {
            DrawAim(sprites);
            DrawCue(sprites);
        }

        DrawHud(sprites);
        DrawParental(sprites);

        renderer.BeginFrame(0xFF0E1418);
        renderer.Draw(sprites);
        renderer.EndFrame();
    }

    private void DrawAim(List<Sprite2D> sprites)
    {
        if (!_settings.ShowAimGuide || _texWhite == 0) return;

        Vector2 origin = _world.Cue.Position;
        float angle = _world.AimAngle;
        Vector2 dir = new(MathF.Cos(angle), MathF.Sin(angle));

        GameWorld.Prediction prediction = _world.Predict(angle);
        Vector2 start = origin + dir * (Table.BallRadius + 1f);
        Vector2 end = prediction.End - dir * Table.BallRadius;

        float total = Vector2.Distance(start, end);
        if (total < 4f) total = 4f;

        int dashes = Math.Clamp((int)(total / 16f), 1, 40);
        float dashLen = total / dashes * 0.55f;
        float thickness = MathF.Max(1.2f, 1.6f * _scale);

        for (int i = 0; i < dashes; i++)
        {
            float t0 = i * (total / dashes);
            Vector2 a = start + dir * t0;
            Vector2 b = a + dir * dashLen;
            PointF sa = ToScreen(a);
            PointF sb = ToScreen(b);

            float dx = sb.X - sa.X;
            float dy = sb.Y - sa.Y;
            float len = MathF.Sqrt(dx * dx + dy * dy);
            if (len < 0.5f) continue;

            sprites.Add(Sprite2D.Part(_texWhite, sa.X, sa.Y - thickness * 0.5f, len, thickness,
                0, 0, 1, 1, MathF.Atan2(dy, dx), 0x66FFFFFF));
        }

        // 目标球预计走向
        if (_settings.ShowPredict && prediction.HitBall)
        {
            Vector2 objStart = prediction.ObjectBallCenter + prediction.ObjectBallDirection * Table.BallRadius;
            Vector2 objEnd = objStart + prediction.ObjectBallDirection * 110f;
            PointF sa = ToScreen(objStart);
            PointF sb = ToScreen(objEnd);
            float dx = sb.X - sa.X;
            float dy = sb.Y - sa.Y;
            float len = MathF.Sqrt(dx * dx + dy * dy);
            if (len > 1f)
            {
                sprites.Add(Sprite2D.Part(_texWhite, sa.X, sa.Y - 1f, len, 2f,
                    0, 0, 1, 1, MathF.Atan2(dy, dx), 0x88FFE28A));
            }
        }
    }

    private void DrawCue(List<Sprite2D> sprites)
    {
        if (_texStick == 0) return;

        Vector2 origin = _world.Cue.Position;
        float angle = _world.AimAngle;
        Vector2 dir = new(MathF.Cos(angle), MathF.Sin(angle));

        float gap = Table.BallRadius + 6f + _world.Power * 42f;
        float length = 300f;
        // 球杆在球的后方（与击球方向相反），皮头朝向白球
        Vector2 center = origin - dir * (gap + length * 0.5f);

        PointF c = ToScreen(center);
        float w = length * _scale;
        float h = MathF.Max(6f, 12f * _scale);

        sprites.Add(Sprite2D.Part(_texStick, c.X - w * 0.5f, c.Y - h * 0.5f, w, h,
            0, 0, 1, 1, angle));
    }

    private void DrawHud(List<Sprite2D> sprites)
    {
        if (_texts == null || _texWhite == 0) return;

        float dpi = DeviceDpi / 96f;
        int big = (int)Math.Clamp(18f * dpi, 12f, 30f);
        int mid = (int)Math.Clamp(14f * dpi, 10f, 24f);
        int small = (int)Math.Clamp(12f * dpi, 9f, 20f);

        string player = string.IsNullOrWhiteSpace(_settings.PlayerName) ? "玩家" : _settings.PlayerName;

        // 左上信息条
        float panelW = MathF.Max(240f, 260f * dpi);
        float panelH = 72f * dpi;
        // 面板压在球桌左上角，用较高的不透明度保证文字在木框上也清晰
        sprites.Add(Sprite2D.Fill(_texWhite, 10f * dpi, 8f * dpi, panelW, panelH, 0xE608121A));
        sprites.Add(Sprite2D.Fill(_texWhite, 10f * dpi, 8f * dpi, panelW, 2f, 0x66F0C873));

        float x = 22f * dpi;
        float y = 14f * dpi;
        AddText(sprites, player, x, y, big, Color.FromArgb(255, 255, 232, 170), true);
        AddText(sprites, $"得分 {_world.Score}    杆数 {_world.Shots}", x, y + big + 6f * dpi, mid,
            Color.FromArgb(235, 232, 240, 245));
        AddText(sprites, $"进球 {_world.PottedCount}/15    犯规 {_world.Fouls}", x,
            y + big + mid + 12f * dpi, small, Color.FromArgb(200, 170, 200, 220));

        // 右上渲染信息
        string backend = _renderer?.Name ?? "未初始化";
        TextTextureCache.Entry backendText = _texts.Get(backend, small, false, Color.FromArgb(170, 190, 210, 220));
        float bw = backendText.Width;
        sprites.Add(Sprite2D.Image(backendText.Texture,
            ClientSize.Width - bw - 18f * dpi, 14f * dpi, bw, backendText.Height));

        if (_settings.ShowFps)
        {
            TextTextureCache.Entry fpsText = _texts.Get($"FPS {_fps:0}", small, false, Color.FromArgb(160, 190, 210, 220));
            sprites.Add(Sprite2D.Image(fpsText.Texture,
                ClientSize.Width - fpsText.Width - 18f * dpi, 14f * dpi + backendText.Height + 4f, fpsText.Width, fpsText.Height));
        }

        // 底部提示
        string hint = _world.Hint;
        TextTextureCache.Entry hintText = _texts.Get(hint, mid, false, Color.FromArgb(225, 235, 240, 245));
        sprites.Add(Sprite2D.Fill(_texWhite,
            (ClientSize.Width - hintText.Width) * 0.5f - 14f * dpi,
            ClientSize.Height - hintText.Height - 20f * dpi,
            hintText.Width + 28f * dpi, hintText.Height + 8f * dpi, 0xB4071219));
        sprites.Add(Sprite2D.Image(hintText.Texture,
            (ClientSize.Width - hintText.Width) * 0.5f,
            ClientSize.Height - hintText.Height - 16f * dpi,
            hintText.Width, hintText.Height));

        // 力度条
        float barW = MathF.Min(ClientSize.Width * 0.42f, 460f * dpi);
        float barH = MathF.Max(10f, 12f * dpi);
        float barX = (ClientSize.Width - barW) * 0.5f;
        float barY = ClientSize.Height - barH - 44f * dpi;

        sprites.Add(Sprite2D.Fill(_texWhite, barX - 2, barY - 2, barW + 4, barH + 4, 0x99101820));

        float fill = Math.Clamp(_world.Power, 0f, 1f);
        if (fill <= 0f && _dragging) fill = Math.Clamp(_dragPower, 0f, 1f);
        if (fill > 0f)
        {
            uint color = fill > 0.75f
                ? 0xFFE85B4A
                : fill > 0.45f
                    ? 0xFFF2B33D
                    : 0xFF6FD08C;
            sprites.Add(Sprite2D.Fill(_texWhite, barX, barY, barW * fill, barH, color));
        }
        else
        {
            sprites.Add(Sprite2D.Fill(_texWhite, barX, barY, barW, barH, 0x33FFFFFF));
        }
    }

    private void DrawParental(List<Sprite2D> sprites)
    {
        ParentalControl? parent = Parental;
        if (parent == null || !parent.Enabled || _texts == null || _texWhite == 0) return;

        float dpi = DeviceDpi / 96f;
        int small = (int)Math.Clamp(12f * dpi, 9f, 20f);

        // 右上角剩余时间（放在后端名与帧率下面，避免压住底部提示条）
        if (parent.DailyMinutes > 0 && !_locked)
        {
            double minutes = parent.RemainingSeconds / 60.0;
            string text = minutes >= 1 ? $"家长控制：今天还能玩 {minutes:0} 分钟" : "家长控制：今天只剩不到 1 分钟";
            Color color = minutes <= 5 ? Color.FromArgb(255, 242, 179, 61) : Color.FromArgb(175, 190, 210, 220);
            TextTextureCache.Entry e = _texts.Get(text, small, false, color);
            float top = 14f * dpi + small * 2.6f + 8f * dpi;
            sprites.Add(Sprite2D.Image(e.Texture, ClientSize.Width - e.Width - 18f * dpi, top, e.Width, e.Height));
        }

        if (!_locked) return;

        // 锁定时整屏压暗并给出原因
        sprites.Add(Sprite2D.Fill(_texWhite, 0, 0, ClientSize.Width, ClientSize.Height, 0xC80B1016));

        int big = (int)Math.Clamp(26f * dpi, 18f, 40f);
        int mid = (int)Math.Clamp(15f * dpi, 11f, 26f);

        string title = "家长控制已锁定";
        TextTextureCache.Entry t = _texts.Get(title, big, true, Color.FromArgb(255, 245, 208, 128));
        sprites.Add(Sprite2D.Image(t.Texture, (ClientSize.Width - t.Width) * 0.5f,
            ClientSize.Height * 0.38f, t.Width, t.Height));

        string reason = parent.LockReason;
        TextTextureCache.Entry r = _texts.Get(reason, mid, false, Color.FromArgb(240, 232, 240, 248));
        sprites.Add(Sprite2D.Image(r.Texture, (ClientSize.Width - r.Width) * 0.5f,
            ClientSize.Height * 0.38f + t.Height + 16f * dpi, r.Width, r.Height));

        string tip = "需要调整请让家长打开 设置 → 家长控制（需要密码）";
        TextTextureCache.Entry tipText = _texts.Get(tip, mid, false, Color.FromArgb(190, 176, 196, 212));
        sprites.Add(Sprite2D.Image(tipText.Texture, (ClientSize.Width - tipText.Width) * 0.5f,
            ClientSize.Height * 0.38f + t.Height + 16f * dpi + r.Height + 10f * dpi,
            tipText.Width, tipText.Height));
    }

    private void AddText(List<Sprite2D> sprites, string text, float x, float y, int pixelSize, Color color,
        bool bold = false)
    {
        if (_texts == null) return;
        TextTextureCache.Entry entry = _texts.Get(text, pixelSize, bold, color);
        // 阴影
        TextTextureCache.Entry shadow = _texts.Get(text, pixelSize, bold, Color.FromArgb(150, 0, 0, 0));
        sprites.Add(Sprite2D.Image(shadow.Texture, x + 1.5f, y + 1.5f, shadow.Width, shadow.Height));
        sprites.Add(Sprite2D.Image(entry.Texture, x, y, entry.Width, entry.Height));
    }

    // ————————————————————————— 输入 —————————————————————————

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();

        if (_locked) return;

        if (e.Button == MouseButtons.Right)
        {
            RackAgain();
            return;
        }

        if (e.Button != MouseButtons.Left) return;
        if (_world.State != GameState.Aiming) return;

        _dragging = true;
        UpdateAim(e.Location);
        Capture = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_locked) return;
        if (_dragging) UpdateAim(e.Location);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (!_dragging) return;

        UpdateAim(e.Location);
        _dragging = false;
        Capture = false;

        float power = Math.Clamp(_dragPower, 0f, 1f);
        _dragPower = 0f;

        if (power > 0.04f)
        {
            _world.Shoot(_world.AimAngle, power);
        }
        else
        {
            _world.Power = 0f;
        }

        StatusChanged?.Invoke(this, EventArgs.Empty);
    }

    private void UpdateAim(Point location)
    {
        if (_world.State != GameState.Aiming) return;

        Vector2 scenePoint = ToScene(location);
        Vector2 cue = _world.Cue.Position;
        Vector2 delta = scenePoint - cue;
        float distance = delta.Length();

        if (distance < 1f) return;

        float angleToPointer = MathF.Atan2(delta.Y, delta.X);
        // 拉杆手感：手指所在位置就是球杆所在位置，球朝手指的反方向打出去
        _world.AimAngle = _settings.DragPullsCue
            ? NormalizeAngle(angleToPointer + MathF.PI)
            : angleToPointer;

        float minPull = Table.BallRadius * 2.2f;
        float maxPull = 260f;
        float power = (distance - minPull) / (maxPull - minPull);
        power = Math.Clamp(power, 0f, 1f);
        // 力度也受设置里的倍率影响
        power = Math.Clamp(power * _settings.PowerScale, 0f, 1f);

        _dragPower = power;
        _world.Power = power;
    }

    private static float NormalizeAngle(float angle)
    {
        const float twoPi = MathF.PI * 2f;
        angle %= twoPi;
        if (angle > MathF.PI) angle -= twoPi;
        if (angle < -MathF.PI) angle += twoPi;
        return angle;
    }

    protected override bool IsInputKey(Keys keyData) => true;

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);

        if (_locked) return;

        float step = e.Shift ? 0.1f * MathF.PI / 180f : 0.7f * MathF.PI / 180f;

        switch (e.KeyCode)
        {
            case Keys.Left:
                _world.AimAngle -= step;
                e.Handled = true;
                break;
            case Keys.Right:
                _world.AimAngle += step;
                e.Handled = true;
                break;
            case Keys.Up:
                _world.Power = Math.Clamp(_world.Power + 0.03f, 0f, 1f);
                _dragPower = _world.Power;
                e.Handled = true;
                break;
            case Keys.Down:
                _world.Power = Math.Clamp(_world.Power - 0.03f, 0f, 1f);
                _dragPower = _world.Power;
                e.Handled = true;
                break;
            case Keys.Space:
                if (_world.State == GameState.Aiming)
                {
                    float power = _world.Power > 0.05f ? _world.Power : 0.45f;
                    _world.Shoot(_world.AimAngle, power);
                    _world.Power = 0f;
                    _dragPower = 0f;
                }
                e.Handled = true;
                break;
            case Keys.R:
                RackAgain();
                e.Handled = true;
                break;
        }

        StatusChanged?.Invoke(this, EventArgs.Empty);
    }
}