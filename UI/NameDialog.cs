using System;
using System.Drawing;
using System.Windows.Forms;

namespace Taiqiuplus;

/// <summary>玩家名称输入框（按钮：确定 / 取消）。</summary>
public sealed class NameDialog : Form
{
    private readonly TextBox _textBox = new();

    public NameDialog(string prompt, string title, string initial = "")
    {
        Text = title;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        ClientSize = new Size(360, 150);
        BackColor = Color.FromArgb(246, 248, 250);
        Font = new Font(TextureFactory.UiFont, 9.5f);

        var label = new Label
        {
            Text = prompt,
            AutoSize = false,
            Bounds = new Rectangle(18, 16, 324, 24),
            TextAlign = ContentAlignment.MiddleLeft,
        };

        _textBox.Bounds = new Rectangle(18, 46, 324, 26);
        _textBox.Text = initial;
        _textBox.MaxLength = 24;
        _textBox.SelectAll();

        var ok = new Button
        {
            Text = "确定",
            Bounds = new Rectangle(182, 92, 78, 30),
            DialogResult = DialogResult.OK,
        };
        var cancel = new Button
        {
            Text = "取消",
            Bounds = new Rectangle(268, 92, 78, 30),
            DialogResult = DialogResult.Cancel,
        };

        ok.Click += (_, _) => Commit();
        AcceptButton = ok;
        CancelButton = cancel;

        Controls.AddRange(new Control[] { label, _textBox, ok, cancel });
    }

    public string PlayerName { get; private set; } = string.Empty;

    private void Commit()
    {
        string name = _textBox.Text.Trim();
        if (name.Length > 24) name = name[..24];
        PlayerName = name;
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        _textBox.Focus();
    }
}