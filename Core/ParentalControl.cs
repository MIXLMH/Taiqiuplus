using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Taiqiuplus;

/// <summary>
/// 家长控制：密码保护 + 每日游玩时长上限 + 允许游玩时段。
/// 数据单独存到 %APPDATA%\Taiqiuplus\parental.json，和普通设置分开，
/// 这样“恢复默认设置”不会把家长设定清掉。
/// </summary>
public sealed class ParentalControl
{
    public bool Enabled { get; set; }
    /// <summary>每日允许的分钟数，0 表示不限制。</summary>
    public int DailyMinutes { get; set; } = 40;
    /// <summary>是否限定时段。</summary>
    public bool UseTimeWindow { get; set; }
    /// <summary>允许时段的起止小时（0-24），例如 18 点到 21 点。</summary>
    public int WindowStartHour { get; set; } = 18;
    public int WindowEndHour { get; set; } = 21;

    public string PasswordSalt { get; set; } = string.Empty;
    public string PasswordHash { get; set; } = string.Empty;

    /// <summary>当天日期（yyyy-MM-dd），用于跨天清零。</summary>
    public string DayStamp { get; set; } = string.Empty;

    /// <summary>当天已玩秒数（持久化，重启程序也不会清零）。</summary>
    public double UsedSeconds { get; set; }

    [System.Text.Json.Serialization.JsonIgnore]
    private DateTime _lastSave = DateTime.MinValue;

    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public static string FilePath
    {
        get
        {
            string dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "Taiqiuplus");
            return Path.Combine(dir, "parental.json");
        }
    }

    public bool HasPassword => PasswordHash.Length > 0;

    public static ParentalControl Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                string json = File.ReadAllText(FilePath);
                ParentalControl? p = JsonSerializer.Deserialize<ParentalControl>(json, Options);
                if (p != null)
                {
                    p.Normalize();
                    return p;
                }
            }
        }
        catch (Exception ex)
        {
            Log.Write("读取家长控制失败：" + ex.Message);
        }

        return new ParentalControl();
    }

    public void Save()
    {
        try
        {
            Normalize();
            string? dir = Path.GetDirectoryName(FilePath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, Options));
        }
        catch (Exception ex)
        {
            Log.Write("保存家长控制失败：" + ex.Message);
        }
    }

    private void Normalize()
    {
        DailyMinutes = Math.Clamp(DailyMinutes, 0, 1440);
        WindowStartHour = Math.Clamp(WindowStartHour, 0, 23);
        WindowEndHour = Math.Clamp(WindowEndHour, 1, 24);
        if (WindowEndHour <= WindowStartHour) WindowEndHour = Math.Min(24, WindowStartHour + 1);
    }

    // ————————————————————————— 密码 —————————————————————————

    public void SetPassword(string password)
    {
        string salt = Convert.ToBase64String(RandomNumberGenerator.GetBytes(16));
        PasswordSalt = salt;
        PasswordHash = Hash(password, salt);
    }

    public bool VerifyPassword(string password)
    {
        if (!HasPassword) return true;
        byte[] a = Convert.FromHexString(Hash(password, PasswordSalt));
        byte[] b = Convert.FromHexString(PasswordHash);
        return a.Length == b.Length && CryptographicOperations.FixedTimeEquals(a, b);
    }

    private static string Hash(string password, string salt)
    {
        byte[] data = SHA256.HashData(Encoding.UTF8.GetBytes(salt + "\u0001" + password));
        return Convert.ToHexString(data).ToLowerInvariant();
    }

    // ————————————————————————— 计时与判定 —————————————————————————

    public double LimitSeconds => DailyMinutes * 60.0;

    public double RemainingSeconds
    {
        get
        {
            RollDay();
            if (!Enabled || DailyMinutes <= 0) return double.MaxValue;
            return Math.Max(0, LimitSeconds - UsedSeconds);
        }
    }

    public bool IsTimeLocked
    {
        get
        {
            if (!Enabled) return false;
            RollDay();
            return DailyMinutes > 0 && UsedSeconds >= LimitSeconds;
        }
    }

    public bool IsOutOfWindow
    {
        get
        {
            if (!Enabled || !UseTimeWindow) return false;
            int hour = DateTime.Now.Hour;
            return hour < WindowStartHour || hour >= WindowEndHour;
        }
    }

    public bool IsLocked => IsTimeLocked || IsOutOfWindow;

    public string LockReason
    {
        get
        {
            if (IsTimeLocked) return $"今日游戏时间已用完（限额 {DailyMinutes} 分钟），明天再来吧。";
            if (IsOutOfWindow) return $"当前不在允许的游玩时段（{WindowStartHour}:00 - {WindowEndHour}:00），请先去做点别的。";
            return string.Empty;
        }
    }

    /// <summary>累计今天的游玩时间；跨天自动归零，并定期落盘防止重启白刷。</summary>
    public void Tick(double seconds)
    {
        RollDay();
        if (!Enabled || DailyMinutes <= 0) return;
        if (seconds <= 0) return;

        UsedSeconds = Math.Min(LimitSeconds, UsedSeconds + seconds);

        if (_lastSave == DateTime.MinValue) _lastSave = DateTime.Now;
        if ((DateTime.Now - _lastSave).TotalSeconds >= 20)
        {
            Save();
            _lastSave = DateTime.Now;
        }
    }

    public void ResetToday()
    {
        DayStamp = DateTime.Now.ToString("yyyy-MM-dd");
        UsedSeconds = 0;
    }

    private void RollDay()
    {
        string today = DateTime.Now.ToString("yyyy-MM-dd");
        if (DayStamp != today)
        {
            DayStamp = today;
            UsedSeconds = 0;
            _lastSave = DateTime.Now;
        }
    }

    public string DescribeState()
    {
        if (!Enabled) return "未启用";
        string limit = DailyMinutes <= 0 ? "时长不限" : $"每天 {DailyMinutes} 分钟";
        string window = UseTimeWindow ? $"，{WindowStartHour}:00-{WindowEndHour}:00 可用" : "，全天可用";
        RollDay();
        string used = DailyMinutes <= 0
            ? $"今日已玩 {UsedSeconds / 60:0} 分钟"
            : $"今日剩余 {RemainingSeconds / 60:0} 分钟";
        return limit + window + "，" + used;
    }
}