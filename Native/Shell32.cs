using System.Runtime.InteropServices;
using System.Text;

namespace FencesClone.Native;

/// <summary>shell32 / comctl32 相关 API：图标提取、Shell 菜单、文件操作。</summary>
public static class Shell32
{
    public const uint SHGFI_ICON = 0x000000100;
    public const uint SHGFI_DISPLAYNAME = 0x000000200;
    public const uint SHGFI_TYPENAME = 0x000000400;
    public const uint SHGFI_LARGEICON = 0x000000000;
    public const uint SHGFI_SMALLICON = 0x000000001;
    public const uint SHGFI_USEFILEATTRIBUTES = 0x000000010;
    public const uint SHGFI_LINKOVERLAY = 0x000008000;

    public const uint FILE_ATTRIBUTE_NORMAL = 0x00000080;

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    public static extern IntPtr SHGetFileInfo(string pszPath, uint dwFileAttributes,
        ref SHFILEINFO psfi, uint cbFileInfo, uint uFlags);

    [DllImport("user32.dll")]
    public static extern bool DestroyIcon(IntPtr hIcon);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    public static extern IntPtr ShellExecute(IntPtr hwnd, string lpOperation, string lpFile,
        string? lpParameters, string? lpDirectory, int nShowCmd);

    /// <summary>获取路径的图标（调用方负责 DestroyIcon）。</summary>
    public static IntPtr GetIconHandle(string path, bool large = true)
    {
        var info = new SHFILEINFO();
        uint flags = SHGFI_ICON | (large ? SHGFI_LARGEICON : SHGFI_SMALLICON);
        IntPtr result = SHGetFileInfo(path, 0, ref info, (uint)Marshal.SizeOf(info), flags);
        return result != IntPtr.Zero ? info.hIcon : IntPtr.Zero;
    }
}
