using System;
using System.Drawing;
using System.Windows.Forms;

namespace Taiqiuplus;

public sealed class MainForm : Form
{
    private readonly GameSettings _settings;
    private readonly GameControl _game;
    private readonly ParentalControl _parental;

    private readonly MenuStrip _menu = new();
    private readonly ToolStrip _toolbar = new();
    private readonly StatusStrip _statusBar = new();

    private readonly ToolStripStatusLabel _lblPlayer = new();
    private readonly ToolStripStatusLabel _lblScore = new();
    private readonly ToolStripStatusLabel _lblShots = new();
    private readonly ToolStripStatusLabel _lblPotted = new();
    private readonly ToolStripStatusLabel _lblState = new();
    private readonly ToolStripStatusLabel _lblParental = new();
    private readonly ToolStripStatusLabel _lblRenderer = new();

    private ToolStripMenuItem _miAuto = null!;
    private ToolStripMenuItem _miD3D11 = null!;
    private ToolStripMenuItem _miGdi = null!;
    private ToolStripMenuItem _miHigh = null!;
    private ToolStripMenuItem _miMedium = null!;
    private ToolStripMenuItem _miLow = null!;
    private ToolStripMenuItem _miWarp = null!;
    private ToolStripMenuItem _miAim = null!;
    private ToolStripMenuItem _miPredict = null!;
    private ToolStripMenuItem _miFps = null!;
    private ToolStripMenuItem _miPower1 = null!;
    private ToolStripMenuItem _miPower13 = null!;
    private ToolStripMenuItem _miPower16 = null!;

    private ToolStripMenuItem _miDragPull = null!;
    private ToolStripMenuItem _miDragAim = null!;

    private ToolStripButton _btnAim = null!;
    private FormBorderStyle _oldBorder = FormBorderStyle.Sizable;
    private FormWindowState _oldState = FormWindowState.Normal;
    private bool _fullScreen;

    public MainForm(GameSettings settings)
    {
        _settings = settings;
        _game = new GameControl(settings);
        _parental = ParentalControl.Load();
        _game.Parental = _parental;

        Text = "台球+ · 触屏台球";
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(1100, 760);
        MinimumSize = new Size(920, 660);
        BackColor = Color.FromArgb(18, 24, 28);
        KeyPreview = true;
        Icon = SystemIcons.Application;

        BuildMenu();
        BuildToolbar();
        BuildStatusBar();

        _game.Dock = DockStyle.Fill;

        Controls.Add(_game);
        Controls.Add(_statusBar);
        Controls.Add(_toolbar);
        Controls.Add(_menu);
        MainMenuStrip = _menu;

        _game.StatusChanged += (_, _) => UpdateStatus();
        _game.RendererChanged += (_, _) =>
        {
            UpdateStatus();
            _lblRenderer.ToolTipText = _game.RendererLog;
        };
        _game.Message += msg =>
        {
            _lblState.Text = msg;
        };
        _game.GameFinished += OnGameFinished;

        SyncMenuChecks();
        UpdateStatus();
    }

    // ————————————————————————— 菜单 —————————————————————————

    private void BuildMenu()
    {
        _menu.Dock = DockStyle.Top;
        _menu.RenderMode = ToolStripRenderMode.Professional;
        _menu.Font = new Font(TextureFactory.UiFont, 9f);

        var game = new ToolStripMenuItem("游戏(&G)");
        game.DropDownItems.Add(MenuItem("新的一局(&N)", Keys.Control | Keys.N, (_, _) => _game.StartNewGame()));
        game.DropDownItems.Add(MenuItem("重新摆球(&R)", Keys.Control | Keys.R, (_, _) => _game.RackAgain()));
        game.DropDownItems.Add(new ToolStripSeparator());
        game.DropDownItems.Add(MenuItem("玩家名称(&P)…", Keys.None, (_, _) => EditPlayerName()));
        game.DropDownItems.Add(new ToolStripSeparator());
        game.DropDownItems.Add(MenuItem("退出(&X)", Keys.Alt | Keys.F4, (_, _) => Close()));

        var settings = new ToolStripMenuItem("设置(&S)");

        settings.DropDownItems.Add(MenuItem("玩家名称(&P)…", Keys.None, (_, _) => EditPlayerName()));
        settings.DropDownItems.Add(new ToolStripSeparator());

        var backend = new ToolStripMenuItem("渲染后端(&B)");
        _miAuto = MenuItem("自动（DX11 → 软件 → GDI+）", Keys.None, (_, _) => SetBackend(RenderBackend.Auto));
        _miD3D11 = MenuItem("始终使用 Direct3D 11", Keys.None, (_, _) => SetBackend(RenderBackend.D3D11));
        _miGdi = MenuItem("使用 GDI+ 自绘", Keys.None, (_, _) => SetBackend(RenderBackend.Gdi));
        backend.DropDownItems.Add(_miAuto);
        backend.DropDownItems.Add(_miD3D11);
        backend.DropDownItems.Add(_miGdi);
        settings.DropDownItems.Add(backend);

        var quality = new ToolStripMenuItem("画质(&Q)");
        _miHigh = MenuItem("高（2× 纹理 + 线性过滤）", Keys.None, (_, _) => SetQuality(QualityLevel.High));
        _miMedium = MenuItem("中（1.5× 纹理）", Keys.None, (_, _) => SetQuality(QualityLevel.Medium));
        _miLow = MenuItem("低（省资源，适合老机器）", Keys.None, (_, _) => SetQuality(QualityLevel.Low));
        quality.DropDownItems.Add(_miHigh);
        quality.DropDownItems.Add(_miMedium);
        quality.DropDownItems.Add(_miLow);
        settings.DropDownItems.Add(quality);

        _miWarp = MenuItem("允许 WARP 软件渲染降级", Keys.None, (_, _) => ToggleSoftwareFallback());
        settings.DropDownItems.Add(_miWarp);

        settings.DropDownItems.Add(new ToolStripSeparator());
        _miAim = MenuItem("显示瞄准辅助线", Keys.None, (_, _) => ToggleAimGuide());
        settings.DropDownItems.Add(_miAim);
        _miPredict = MenuItem("显示目标球走向预测", Keys.None, (_, _) => TogglePredict());
        settings.DropDownItems.Add(_miPredict);
        _miFps = MenuItem("显示帧率", Keys.None, (_, _) => ToggleFps());
        settings.DropDownItems.Add(_miFps);

        var power = new ToolStripMenuItem("力度倍率(&W)");
        _miPower1 = MenuItem("标准 100%", Keys.None, (_, _) => SetPower(1.0f));
        _miPower13 = MenuItem("大力 130%", Keys.None, (_, _) => SetPower(1.3f));
        _miPower16 = MenuItem("超大力 160%", Keys.None, (_, _) => SetPower(1.6f));
        power.DropDownItems.Add(_miPower1);
        power.DropDownItems.Add(_miPower13);
        power.DropDownItems.Add(_miPower16);
        settings.DropDownItems.Add(power);

        var drag = new ToolStripMenuItem("拖动方式(&D)");
        _miDragPull = MenuItem("手指位置就是球杆位置（拉杆，默认）", Keys.None, (_, _) => SetDragMode(true));
        _miDragAim = MenuItem("手指方向就是出球方向", Keys.None, (_, _) => SetDragMode(false));
        drag.DropDownItems.Add(_miDragPull);
        drag.DropDownItems.Add(_miDragAim);
        settings.DropDownItems.Add(drag);

        settings.DropDownItems.Add(new ToolStripSeparator());
        settings.DropDownItems.Add(MenuItem("家长控制(&A)…", Keys.None, (_, _) => EditParental()));

        settings.DropDownItems.Add(new ToolStripSeparator());
        settings.DropDownItems.Add(MenuItem("保存设置到文件", Keys.None, (_, _) => SaveSettings(true)));
        settings.DropDownItems.Add(MenuItem("恢复默认设置(&D)", Keys.None, (_, _) => RestoreDefaults()));

        var help = new ToolStripMenuItem("帮助(&H)");
        help.DropDownItems.Add(MenuItem("玩法说明(&F)", Keys.F1, (_, _) => ShowRules()));
        help.DropDownItems.Add(MenuItem("关于(&A)", Keys.None, (_, _) => ShowAbout()));

        _menu.Items.Add(game);
        _menu.Items.Add(settings);
        _menu.Items.Add(help);
    }

    private static ToolStripMenuItem MenuItem(string text, Keys shortcut, EventHandler onClick)
    {
        var item = new ToolStripMenuItem(text);
        if (shortcut != Keys.None)
        {
            item.ShortcutKeys = shortcut;
            item.ShowShortcutKeys = true;
        }
        item.Click += onClick;
        return item;
    }

    private void BuildToolbar()
    {
        _toolbar.Dock = DockStyle.Top;
        _toolbar.GripStyle = ToolStripGripStyle.Hidden;
        _toolbar.RenderMode = ToolStripRenderMode.Professional;
        _toolbar.Padding = new Padding(4, 2, 4, 2);
        _toolbar.ImageScalingSize = new Size(24, 24);

        ToolStripButton newGame = ToolButton("新局", "开始新的一局", (_, _) => _game.StartNewGame());
        ToolStripButton rack = ToolButton("摆球", "重新摆球（右键画布也可以）", (_, _) => _game.RackAgain());
        _btnAim = ToolButton("辅助线", "显示/隐藏瞄准辅助线", (_, _) => ToggleAimGuide());
        _btnAim.CheckOnClick = true;
        ToolStripButton name = ToolButton("玩家", "修改玩家名称", (_, _) => EditPlayerName());
        ToolStripButton full = ToolButton("全屏", "进入/退出全屏", (_, _) => ToggleFullScreen());
        ToolStripButton about = ToolButton("关于", "查看渲染后端信息", (_, _) => ShowAbout());

        _toolbar.Items.Add(newGame);
        _toolbar.Items.Add(rack);
        _toolbar.Items.Add(_btnAim);
        _toolbar.Items.Add(new ToolStripSeparator());
        _toolbar.Items.Add(name);
        _toolbar.Items.Add(full);
        _toolbar.Items.Add(new ToolStripSeparator());
        _toolbar.Items.Add(about);
    }

    private static ToolStripButton ToolButton(string text, string tip, EventHandler onClick)
    {
        var button = new ToolStripButton(text)
        {
            DisplayStyle = ToolStripItemDisplayStyle.Text,
            ToolTipText = tip,
            AutoSize = false,
            Width = 84,
            Height = 30,
            Font = new Font(TextureFactory.UiFont, 9.5f),
        };
        button.Click += onClick;
        return button;
    }

    private void BuildStatusBar()
    {
        _statusBar.Dock = DockStyle.Bottom;
        _statusBar.SizingGrip = false;
        // 固定高度 + 经典系统外观，避免文字被压扁截断（Win7 风格状态栏）
        _statusBar.AutoSize = false;
        _statusBar.Height = 26;
        _statusBar.Padding = new Padding(8, 3, 8, 3);
        _statusBar.Font = new Font(TextureFactory.UiFont, 9f);
        _statusBar.RenderMode = ToolStripRenderMode.Professional;
        _statusBar.BackColor = Color.FromArgb(238, 242, 246);
        _statusBar.ForeColor = Color.FromArgb(30, 38, 46);

        _lblPlayer.ForeColor = _statusBar.ForeColor;
        _lblScore.ForeColor = _statusBar.ForeColor;
        _lblShots.ForeColor = _statusBar.ForeColor;
        _lblPotted.ForeColor = _statusBar.ForeColor;
        _lblState.ForeColor = Color.FromArgb(20, 60, 110);
        _lblRenderer.ForeColor = Color.FromArgb(90, 100, 110);

        _lblPlayer.AutoSize = true;
        _lblScore.AutoSize = true;
        _lblShots.AutoSize = true;
        _lblPotted.AutoSize = true;
        _lblState.Spring = true;
        _lblState.TextAlign = ContentAlignment.MiddleLeft;
        _lblRenderer.AutoSize = true;
        _lblParental.AutoSize = true;
        _lblParental.ForeColor = Color.FromArgb(150, 70, 20);
        _lblParental.Font = new Font(TextureFactory.UiFont, 9f, FontStyle.Bold);

        _statusBar.Items.Add(_lblPlayer);
        _statusBar.Items.Add(new ToolStripSeparator());
        _statusBar.Items.Add(_lblScore);
        _statusBar.Items.Add(new ToolStripSeparator());
        _statusBar.Items.Add(_lblShots);
        _statusBar.Items.Add(new ToolStripSeparator());
        _statusBar.Items.Add(_lblPotted);
        _statusBar.Items.Add(new ToolStripSeparator());
        _statusBar.Items.Add(_lblState);
        _statusBar.Items.Add(_lblParental);
        _statusBar.Items.Add(_lblRenderer);
    }

    // ————————————————————————— 状态同步 —————————————————————————

    private void UpdateStatus()
    {
        string player = string.IsNullOrWhiteSpace(_settings.PlayerName) ? "玩家" : _settings.PlayerName;
        _lblPlayer.Text = "玩家：" + player;
        _lblScore.Text = "得分：" + _game.Score;
        _lblShots.Text = "杆数：" + _game.Shots;
        _lblPotted.Text = $"进球：{_game.Potted}/15";
        _lblState.Text = _game.Hint;

        if (_parental.Enabled)
        {
            _lblParental.Text = _parental.IsTimeLocked ? "家长控制：今日已用完"
                : _parental.DailyMinutes > 0 ? $"家长控制：剩 {_parental.RemainingSeconds / 60:0} 分钟"
                : "家长控制：已启用";
            _lblParental.ForeColor = _parental.IsLocked ? Color.FromArgb(190, 40, 40) : Color.FromArgb(150, 70, 20);
        }
        else
        {
            _lblParental.Text = string.Empty;
        }

        string backend = _game.RendererName;
        _lblRenderer.Text = _game.RenderTier == 0
            ? $"{backend} · FL {_game.FeatureLevel}"
            : backend;

        Text = $"台球+ · 触屏台球 — {player}";
    }

    // ————————————————————————— 设置操作 —————————————————————————

    private void SetBackend(RenderBackend backend)
    {
        if (_settings.Backend == backend) return;
        _settings.Backend = backend;
        _game.ApplySettings(_settings);
        SaveSettings(false);
        SyncMenuChecks();
        UpdateStatus();
    }

    private void SetQuality(QualityLevel quality)
    {
        if (_settings.Quality == quality) return;
        _settings.Quality = quality;
        _game.ApplySettings(_settings);
        SaveSettings(false);
        SyncMenuChecks();
    }

    private void SetPower(float scale)
    {
        _settings.PowerScale = scale;
        _game.ApplySettings(_settings);
        SaveSettings(false);
        SyncMenuChecks();
    }

    private void SetDragMode(bool pullsCue)
    {
        _settings.DragPullsCue = pullsCue;
        _game.ApplySettings(_settings);
        SaveSettings(false);
        SyncMenuChecks();
    }

    private void ToggleSoftwareFallback()
    {
        _settings.AllowSoftwareFallback = !_settings.AllowSoftwareFallback;
        _game.ApplySettings(_settings);
        SaveSettings(false);
        SyncMenuChecks();
    }

    private void ToggleAimGuide()
    {
        _settings.ShowAimGuide = !_settings.ShowAimGuide;
        _game.ApplySettings(_settings);
        SaveSettings(false);
        SyncMenuChecks();
    }

    private void TogglePredict()
    {
        _settings.ShowPredict = !_settings.ShowPredict;
        _game.ApplySettings(_settings);
        SaveSettings(false);
        SyncMenuChecks();
    }

    private void ToggleFps()
    {
        _settings.ShowFps = !_settings.ShowFps;
        _game.ApplySettings(_settings);
        SaveSettings(false);
        SyncMenuChecks();
    }

    private void RestoreDefaults()
    {
        GameSettings defaults = new() { PlayerName = _settings.PlayerName };
        _settings.Backend = defaults.Backend;
        _settings.Quality = defaults.Quality;
        _settings.ShowAimGuide = defaults.ShowAimGuide;
        _settings.ShowPredict = defaults.ShowPredict;
        _settings.AllowSoftwareFallback = defaults.AllowSoftwareFallback;
        _settings.PowerScale = defaults.PowerScale;
        _settings.ShowFps = defaults.ShowFps;
        _settings.DragPullsCue = defaults.DragPullsCue;

        _game.ApplySettings(_settings);
        SaveSettings(true);
        SyncMenuChecks();
    }

    private void EditParental()
    {
        using var dialog = new ParentalDialog(_parental);
        if (dialog.ShowDialog(this) != DialogResult.OK) return;

        _game.Parental = _parental;
        _game.Invalidate();
        UpdateStatus();
        _lblState.Text = _parental.Enabled ? "家长控制：" + _parental.DescribeState() : "家长控制已关闭";
    }

    private void SaveSettings(bool inform)
    {
        _settings.Save();
        if (inform) _lblState.Text = "设置已保存到 " + GameSettings.FilePath;
    }

    private void SyncMenuChecks()
    {
        _miAuto.Checked = _settings.Backend == RenderBackend.Auto;
        _miD3D11.Checked = _settings.Backend == RenderBackend.D3D11;
        _miGdi.Checked = _settings.Backend == RenderBackend.Gdi;

        _miHigh.Checked = _settings.Quality == QualityLevel.High;
        _miMedium.Checked = _settings.Quality == QualityLevel.Medium;
        _miLow.Checked = _settings.Quality == QualityLevel.Low;

        _miWarp.Checked = _settings.AllowSoftwareFallback;
        _miAim.Checked = _settings.ShowAimGuide;
        _miPredict.Checked = _settings.ShowPredict;
        _miFps.Checked = _settings.ShowFps;
        _miDragPull.Checked = _settings.DragPullsCue;
        _miDragAim.Checked = !_settings.DragPullsCue;

        _miPower1.Checked = Math.Abs(_settings.PowerScale - 1.0f) < 0.01f;
        _miPower13.Checked = Math.Abs(_settings.PowerScale - 1.3f) < 0.01f;
        _miPower16.Checked = Math.Abs(_settings.PowerScale - 1.6f) < 0.01f;

        if (_btnAim != null) _btnAim.Checked = _settings.ShowAimGuide;
    }

    private void EditPlayerName()
    {
        using var dialog = new NameDialog("请输入玩家名称", "玩家名称", _settings.PlayerName);
        if (dialog.ShowDialog(this) != DialogResult.OK) return;

        _settings.PlayerName = dialog.PlayerName;
        SaveSettings(false);
        _game.ApplySettings(_settings);
        _game.Invalidate();
        UpdateStatus();
    }

    // ————————————————————————— 全屏 / 对话框 —————————————————————————

    private void ToggleFullScreen()
    {
        if (!_fullScreen)
        {
            _oldBorder = FormBorderStyle;
            _oldState = WindowState;
            FormBorderStyle = FormBorderStyle.None;
            WindowState = FormWindowState.Maximized;
            _menu.Visible = false;
            _toolbar.Visible = false;
            _fullScreen = true;
        }
        else
        {
            FormBorderStyle = _oldBorder;
            WindowState = _oldState;
            _menu.Visible = true;
            _toolbar.Visible = true;
            _fullScreen = false;
        }
        _game.Focus();
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        // 全屏时菜单和工具栏都隐藏了，用 Esc 退出，避免“进得去出不来”；F11 可随时切换全屏
        if (keyData == Keys.F11)
        {
            ToggleFullScreen();
            return true;
        }
        if (_fullScreen && keyData == Keys.Escape)
        {
            ToggleFullScreen();
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    private void OnGameFinished(object? sender, EventArgs e)
    {
        UpdateStatus();
        MessageBox.Show(this,
            $"恭喜 {(_settings.PlayerName.Length == 0 ? "玩家" : _settings.PlayerName)} 清台完成！\n\n" +
            $"总得分：{_game.Score}\n用杆数：{_game.Shots}\n犯规：{_game.Fouls}\n\n" +
            "点击“游戏 → 新的一局”可以再来一局。",
            "本局结束", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private void ShowRules()
    {
        MessageBox.Show(this,
            "玩法说明\n\n" +
            "1. 白球在左侧开球点，15 颗目标球按 5+4+3+2+1 三角摆放。\n" +
            "2. 在画布上按住并拖动（触屏就是手指滑动）：手指所在的位置就是球杆位置，球朝手指的反方向打出去；离白球越远力度越大。\n" +
            "   也可以在“设置 → 拖动方式”里改成“手指方向就是出球方向”。\n" +
            "3. 松开手指/鼠标即可击球。\n" +
            "4. 键盘也可以用：← → 微调角度（按住 Shift 更精细），↑ ↓ 调力度，空格击球，R 重新摆球。\n" +
            "5. 进球按球号累加得分；白球落袋罚 5 分并自动复位。\n" +
            "6. 15 颗球全部进袋即清台通关。\n" +
            "7. 右键画布可快速重新摆球。\n" +
            "8. 全屏后按 Esc 键退出全屏。\n" +
            "9. 家长可以在“设置 → 家长控制”里设定每天能玩多久、几点到几点能玩，并设密码保护；时间一到游戏自动锁定。",
            "玩法说明", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private void ShowAbout()
    {
        string backend = _game.RenderTier switch
        {
            0 => $"Direct3D 11 硬件加速（Feature Level {_game.FeatureLevel}）",
            1 => $"Direct3D 11 WARP 软件光栅化（Feature Level {_game.FeatureLevel}）",
            2 => "GDI+ 自绘（软件渲染）",
            _ => "未初始化",
        };

        MessageBox.Show(this,
            "台球+ · 触屏台球\n" +
            "C# + Windows Forms + 自绘控件 + Silk.NET(Direct3D 11)\n\n" +
            $"当前渲染后端：{backend}\n" +
            $"渲染器：{_game.RendererName}\n\n" +
            "降级顺序：D3D11 硬件（FL 11_1→9_1）→ D3D11 WARP → GDI+ 自绘\n" +
            "本游戏没有声音，全部操作依靠按钮、菜单与滑动。\n\n" +
            "设置文件：" + GameSettings.FilePath,
            "关于 台球+", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        _game.Focus();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        _settings.Save();
        _parental.Save();
        base.OnFormClosing(e);
    }
}