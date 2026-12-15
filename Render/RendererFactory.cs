using System;
using System.Text;

namespace Taiqiuplus;

public static class RendererFactory
{
    /// <summary>
    /// 按设置创建渲染器，失败逐级降级：
    /// 硬件 DX11（FL 11_1→9_1） → WARP 软件 DX11（同级别列表） → GDI+ 自绘。
    /// </summary>
    public static IRenderer Create(IntPtr hwnd, int width, int height, GameSettings settings, out string log)
    {
        var sb = new StringBuilder();
        log = string.Empty;

        if (settings.Backend == RenderBackend.Gdi)
        {
            sb.AppendLine("按设置强制使用 GDI+ 自绘后端。");
            log = sb.ToString();
            return new GdiPlusRenderer(hwnd, width, height);
        }

        D3D11Renderer? hw = null;
        // 调试用：设置环境变量 TAIQIU_FORCE_WARP=1 可跳过硬件路径，直接验证 WARP 软件光栅化
        bool forceWarp = Environment.GetEnvironmentVariable("TAIQIU_FORCE_WARP") == "1";

        if (!forceWarp)
        {
            hw = D3D11Renderer.TryCreate(hwnd, width, height, settings.Quality, true, 0, out string hwLog);
            sb.Append(hwLog);
            if (hw != null)
            {
                log = sb.ToString();
                return hw;
            }

            sb.AppendLine("硬件 D3D11 不可用。");
        }

        if (settings.AllowSoftwareFallback)
        {
            D3D11Renderer? warp = D3D11Renderer.TryCreate(hwnd, width, height, settings.Quality, false, 1, out string warpLog);
            sb.Append(warpLog);
            if (warp != null)
            {
                log = sb.ToString();
                return warp;
            }
            sb.AppendLine("WARP 软件光栅化也不可用。");
        }

        sb.AppendLine("降级到 GDI+ 自绘后端。");
        log = sb.ToString();
        return new GdiPlusRenderer(hwnd, width, height);
    }
}