using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Taiqiuplus;

public enum RenderBackend
{
    /// <summary>优先 DX11，失败自动降级到软件渲染或 GDI+。</summary>
    Auto = 0,
    /// <summary>强制 Direct3D 11。</summary>
    D3D11 = 1,
    /// <summary>强制 GDI+ 自绘。</summary>
    Gdi = 2,
}

public enum QualityLevel
{
    High = 0,
    Medium = 1,
    Low = 2,
}

public sealed class GameSettings
{
    public string PlayerName { get; set; } = string.Empty;
    public RenderBackend Backend { get; set; } = RenderBackend.Auto;
    public QualityLevel Quality { get; set; } = QualityLevel.High;
    public bool ShowAimGuide { get; set; } = true;
    public bool ShowPredict { get; set; } = true;
    public bool AllowSoftwareFallback { get; set; } = true;
    /// <summary>力度倍率（1.0 = 标准，1.3 = 大力，1.6 = 超大力）。</summary>
    public float PowerScale { get; set; } = 1.0f;
    public bool ShowFps { get; set; }
    /// <summary>拖动方式：true = 手指代表球杆位置（拉杆），球朝反方向走；false = 手指方向就是出球方向。</summary>
    public bool DragPullsCue { get; set; } = true;

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public static string FilePath
    {
        get
        {
            string dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "Taiqiuplus");
            return Path.Combine(dir, "settings.json");
        }
    }

    public static GameSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                string json = File.ReadAllText(FilePath);
                GameSettings? s = JsonSerializer.Deserialize<GameSettings>(json, Options);
                if (s != null)
                {
                    s.Normalize();
                    return s;
                }
            }
        }
        catch (Exception ex)
        {
            Log.Write("读取设置失败：" + ex.Message);
        }

        return new GameSettings();
    }

    public void Normalize()
    {
        PlayerName = (PlayerName ?? string.Empty).Trim();
        if (PlayerName.Length > 24) PlayerName = PlayerName[..24];
        PowerScale = Math.Clamp(PowerScale, 0.5f, 2.0f);
        if (!Enum.IsDefined(Backend)) Backend = RenderBackend.Auto;
        if (!Enum.IsDefined(Quality)) Quality = QualityLevel.High;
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
            Log.Write("保存设置失败：" + ex.Message);
        }
    }

    public GameSettings Clone() => (GameSettings)MemberwiseClone();
}