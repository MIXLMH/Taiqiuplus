using System;
using System.Drawing;
using System.Windows.Forms;

namespace Taiqiuplus;

/// <summary>
/// 家长控制设置对话框：启用开关、每日时长、可用时段、密码。
/// 已经设过密码时，必须先输对密码才能改动。
/// </summary>
public sealed class ParentalDialog : Form
{
    private readonly ParentalControl _control;

    private readonly CheckBox _enabled = new();
    private readonly NumericUpDown _minutes = new();
    private readonly CheckBox _useWindow = new();
    private readonly NumericUpDown _fromHour = new();
    private readonly NumericUpDown _toHour = new();
    private readonly TextBox _currentPassword = new();
    private readonly TextBox _newPassword = new();
    private readonly Label _summary = new();
    private readonly Button _resetToday = new();

    public ParentalDialog(ParentalControl control)
    {
        _control = control;

        Text = "家长控制";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        ClientSize = new Size(460, 372);
        BackColor = Color.FromArgb(246, 248, 250);
        Font = new Font(TextureFactory.UiFont, 9.5f);

        int y = 14;

        _enabled.Text = "启用家长控制";
        _enabled.Bounds = new Rectangle(18, y, 200, 24);
        _enabled.Checked = control.Enabled;

        y += 34;
        var lblMinutes = new Label
        {
            Text = "每天最多玩（分钟，0 = 不限时）",
            Bounds = new Rectangle(18, y, 270, 22),
            TextAlign = ContentAlignment.MiddleLeft,
        };
        _minutes.Bounds = new Rectangle(296, y - 2, 90, 26);
        _minutes.Minimum = 0;
        _minutes.Maximum = 600;
        _minutes.Increment = 5;
        _minutes.Value = Math.Clamp(control.DailyMinutes, 0, 600);

        y += 34;
        _useWindow.Text = "只在指定时段允许玩";
        _useWindow.Bounds = new Rectangle(18, y, 200, 24);
        _useWindow.Checked = control.UseTimeWindow;

        y += 30;
        var lblFrom = new Label { Text = "从", Bounds = new Rectangle(36, y + 2, 26, 22) };
        _fromHour.Bounds = new Rectangle(64, y, 72, 26);
        _fromHour.Minimum = 0;
        _fromHour.Maximum = 23;
        _fromHour.Value = Math.Clamp(control.WindowStartHour, 0, 23);

        var lblTo = new Label { Text = "点到", Bounds = new Rectangle(148, y + 2, 44, 22) };
        _toHour.Bounds = new Rectangle(196, y, 72, 26);
        _toHour.Minimum = 1;
        _toHour.Maximum = 24;
        _toHour.Value = Math.Clamp(control.WindowEndHour, 1, 24);

        var lblTo2 = new Label { Text = "点", Bounds = new Rectangle(276, y + 2, 24, 22) };

        y += 38;
        var lblCur = new Label
        {
            Text = control.HasPassword ? "当前密码（修改设置需要）" : "设置密码（至少 4 位，留空则不设密码）",
            Bounds = new Rectangle(18, y, 300, 22),
            TextAlign = ContentAlignment.MiddleLeft,
        };
        _currentPassword.Bounds = new Rectangle(300, y - 2, 140, 26);
        _currentPassword.UseSystemPasswordChar = true;

        y += 32;
        var lblNew = new Label
        {
            Text = control.HasPassword ? "新密码（留空表示不修改）" : "再输一次确认",
            Bounds = new Rectangle(18, y, 300, 22),
            TextAlign = ContentAlignment.MiddleLeft,
        };
        _newPassword.Bounds = new Rectangle(300, y - 2, 140, 26);
        _newPassword.UseSystemPasswordChar = true;

        y += 40;
        _summary.Bounds = new Rectangle(18, y, 424, 44);
        _summary.Text = control.DescribeState();
        _summary.ForeColor = Color.FromArgb(60, 78, 96);

        y += 50;
        _resetToday.Text = "重置今日用时";
        _resetToday.Bounds = new Rectangle(18, y, 120, 30);
        _resetToday.Click += (_, _) =>
        {
            if (!CheckPassword()) return;
            _control.ResetToday();
            _control.Save();
            _summary.Text = _control.DescribeState();
            MessageBox.Show(this, "已把今天已玩的时间清零。", "家长控制",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
        };

        var ok = new Button
        {
            Text = "确定",
            Bounds = new Rectangle(258, y, 84, 30),
            DialogResult = DialogResult.OK,
        };
        var cancel = new Button
        {
            Text = "取消",
            Bounds = new Rectangle(350, y, 84, 30),
            DialogResult = DialogResult.Cancel,
        };

        ok.Click += (_, _) =>
        {
            if (!Apply()) DialogResult = DialogResult.None;
        };

        AcceptButton = ok;
        CancelButton = cancel;

        Controls.AddRange(new Control[]
        {
            _enabled, lblMinutes, _minutes, _useWindow,
            lblFrom, _fromHour, lblTo, _toHour, lblTo2,
            lblCur, _currentPassword, lblNew, _newPassword,
            _summary, _resetToday, ok, cancel,
        });
    }

    /// <summary>密码校验：已设密码时必须匹配。</summary>
    private bool CheckPassword()
    {
        if (!_control.HasPassword) return true;
        if (_control.VerifyPassword(_currentPassword.Text)) return true;

        MessageBox.Show(this, "密码不对，改不了。", "家长控制",
            MessageBoxButtons.OK, MessageBoxIcon.Warning);
        _currentPassword.SelectAll();
        _currentPassword.Focus();
        return false;
    }

    private bool Apply()
    {
        if (!CheckPassword()) return false;

        bool hadPassword = _control.HasPassword;
        string newPassword = _newPassword.Text;

        if (!hadPassword && _enabled.Checked && newPassword.Length < 4)
        {
            MessageBox.Show(this, "启用家长控制要设一个至少 4 位的密码，不然谁都能关掉。", "家长控制",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            _newPassword.Focus();
            return false;
        }

        if (newPassword.Length > 0 && newPassword.Length < 4)
        {
            MessageBox.Show(this, "新密码至少 4 位。", "家长控制",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            _newPassword.Focus();
            return false;
        }

        _control.Enabled = _enabled.Checked;
        _control.DailyMinutes = (int)_minutes.Value;
        _control.UseTimeWindow = _useWindow.Checked;
        _control.WindowStartHour = (int)_fromHour.Value;
        _control.WindowEndHour = (int)_toHour.Value;

        if (newPassword.Length > 0) _control.SetPassword(newPassword);

        _control.Save();
        return true;
    }
}