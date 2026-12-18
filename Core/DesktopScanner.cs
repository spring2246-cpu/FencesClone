namespace FencesClone.Core;

/// <summary>枚举当前用户桌面与公共桌面的所有条目。</summary>
public static class DesktopScanner
{
    public static List<DesktopItem> Scan()
    {
        var paths = new List<string>();

        string userDesktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        string publicDesktop = Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory);

        Collect(userDesktop, paths);
        if (!string.Equals(userDesktop, publicDesktop, StringComparison.OrdinalIgnoreCase))
            Collect(publicDesktop, paths);

        return paths.Where(p => !string.IsNullOrEmpty(p))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .Select(p => new DesktopItem(p))
                    .OrderBy(i => i.Name, StringComparer.OrdinalIgnoreCase)
                    .ToList();
    }

    private static void Collect(string folder, List<string> sink)
    {
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder)) return;
        try
        {
            // 隐藏/系统属性的桌面项默认不在原生桌面显示，这里保持一致。
            var files = Directory.EnumerateFiles(folder)
                .Where(p => !IsHiddenOrSystem(p));
            var dirs = Directory.EnumerateDirectories(folder)
                .Where(p => !IsHiddenOrSystem(p));
            sink.AddRange(files);
            sink.AddRange(dirs);
        }
        catch { }
    }

    private static bool IsHiddenOrSystem(string path)
    {
        try
        {
            var attrs = File.GetAttributes(path);
            return (attrs & FileAttributes.Hidden) != 0 || (attrs & FileAttributes.System) != 0;
        }
        catch { return false; }
    }
}
