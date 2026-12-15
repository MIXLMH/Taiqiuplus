using System;
using System.IO;
using System.Windows.Forms;

namespace Taiqiuplus;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        foreach (string a in args)
        {
            if (a.Equals("--selftest", StringComparison.OrdinalIgnoreCase))
            {
                Environment.ExitCode = SelfTest.Run();
                return;
            }
        }

        ApplicationConfiguration.Initialize();

        GameSettings settings = GameSettings.Load();
        if (string.IsNullOrWhiteSpace(settings.PlayerName))
        {
            using var dialog = new NameDialog("请输入玩家名称", "欢迎来到台球+");
            if (dialog.ShowDialog() == DialogResult.OK)
            {
                settings.PlayerName = dialog.PlayerName;
                settings.Save();
            }
        }

        Application.Run(new MainForm(settings));
    }
}

internal static class Log
{
    private static readonly object Sync = new();

    public static string LogPath => Path.Combine(Path.GetTempPath(), "Taiqiuplus.log");

    public static void Write(string message)
    {
        try
        {
            lock (Sync)
            {
                File.AppendAllText(LogPath,
                    $"{DateTime.Now:HH:mm:ss.fff} {message}{Environment.NewLine}");
            }
        }
        catch
        {
            // 写日志失败不应影响游戏
        }
    }
}