using System.Drawing;
using System.Text;
using FencesClone.Native;

namespace FencesClone.Core;

/// <summary>
/// 负责定位 Windows 桌面窗口层级，并在退出时恢复原生桌面图标。
/// 桌面层级：Progman（或 WorkerW） -> SHELLDLL_DefView -> SysListView32（图标都在这里）。
/// </summary>
public sealed class DesktopHost
{
    public IntPtr Progman { get; private set; }
    public IntPtr DefView { get; private set; }
    public IntPtr ListView { get; private set; }

    private bool _iconsHidden;

    /// <summary>找到承载 SHELLDLL_DefView 的宿主窗口（Progman 或某个 WorkerW）。</summary>
    public IntPtr FindDesktopHost()
    {
        Progman = Win32.FindWindow("Progman", "Program Manager");
        DefView = IntPtr.Zero;
        ListView = IntPtr.Zero;

        if (Progman != IntPtr.Zero)
        {
            DefView = Win32.FindWindowEx(Progman, IntPtr.Zero, "SHELLDLL_DefView", null);
            if (DefView != IntPtr.Zero)
                return Progman;
        }

        // Win10/11 上 DefView 常挂在某个 WorkerW 下，需要遍历顶层窗口查找。
        IntPtr foundWorker = IntPtr.Zero;
        Win32.EnumWindows((hWnd, _) =>
        {
            var sb = new StringBuilder(64);
            Win32.GetClassName(hWnd, sb, sb.Capacity);
            if (sb.ToString().Equals("WorkerW", StringComparison.Ordinal))
            {
                IntPtr dv = Win32.FindWindowEx(hWnd, IntPtr.Zero, "SHELLDLL_DefView", null);
                if (dv != IntPtr.Zero)
                {
                    DefView = dv;
                    foundWorker = hWnd;
                    return false; // 停止枚举
                }
            }
            return true;
        }, IntPtr.Zero);

        return foundWorker;
    }

    public void EnsureListView()
    {
        if (DefView != IntPtr.Zero && ListView == IntPtr.Zero)
            ListView = Win32.FindWindowEx(DefView, IntPtr.Zero, "SysListView32", "FolderView");
    }

    /// <summary>隐藏原生桌面图标，让我们自绘的桌面层成为唯一的图标呈现。</summary>
    public void HideNativeIcons()
    {
        EnsureListView();
        if (ListView != IntPtr.Zero)
        {
            Win32.ShowWindow(ListView, Win32.SW_HIDE);
            _iconsHidden = true;
        }
    }

    /// <summary>退出时恢复系统桌面图标，避免留下空白桌面。</summary>
    public void RestoreNativeIcons()
    {
        if (_iconsHidden && ListView != IntPtr.Zero)
            Win32.ShowWindow(ListView, Win32.SW_SHOW);
        _iconsHidden = false;
    }

    /// <summary>整个虚拟屏幕（多显示器合并）的边界。</summary>
    public static Rectangle VirtualScreenBounds()
    {
        int x = Win32.GetSystemMetrics(Win32.SM_XVIRTUALSCREEN);
        int y = Win32.GetSystemMetrics(Win32.SM_YVIRTUALSCREEN);
        int w = Win32.GetSystemMetrics(Win32.SM_CXVIRTUALSCREEN);
        int h = Win32.GetSystemMetrics(Win32.SM_CYVIRTUALSCREEN);
        if (w <= 0 || h <= 0)
            return System.Windows.Forms.Screen.PrimaryScreen?.Bounds ?? new Rectangle(0, 0, 1920, 1080);
        return new Rectangle(x, y, w, h);
    }
}
