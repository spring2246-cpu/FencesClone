using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using FencesClone.Native;

namespace FencesClone.Core;

/// <summary>提取并缓存文件/文件夹图标。直接从 HICON 复制像素，避免句柄复用导致的图标串位。</summary>
public sealed class IconProvider : IDisposable
{
    private readonly Dictionary<string, Image> _cache = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _sync = new();

    public Image Get(DesktopItem item, int size)
    {
        string key = $"{item.Path}|{size}";
        lock (_sync)
        {
            if (_cache.TryGetValue(key, out var cached)) return cached;
            Image image = Extract(item, size);
            _cache[key] = image;
            return image;
        }
    }

    private static Image Extract(DesktopItem item, int size)
    {
        var result = new Bitmap(size, size, PixelFormat.Format32bppArgb);

        IntPtr hIcon = Shell32.GetIconHandle(item.Path, large: true);
        if (hIcon == IntPtr.Zero) return result;

        try
        {
            using var icon = Icon.FromHandle(hIcon);
            using var source = icon.ToBitmap();
            using var g = Graphics.FromImage(result);
            g.Clear(Color.Transparent);
            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
            g.DrawImage(source, new Rectangle(0, 0, size, size),
                new Rectangle(0, 0, source.Width, source.Height), GraphicsUnit.Pixel);
        }
        catch
        {
            // 保留透明占位图
        }
        finally
        {
            Shell32.DestroyIcon(hIcon);
        }
        return result;
    }

    public void Invalidate(string path)
    {
        lock (_sync)
        {
            var keys = _cache.Keys.Where(k => k.StartsWith(path + "|", StringComparison.OrdinalIgnoreCase)).ToList();
            foreach (var k in keys)
            {
                _cache[k].Dispose();
                _cache.Remove(k);
            }
        }
    }

    public void Dispose()
    {
        lock (_sync)
        {
            foreach (var img in _cache.Values) img.Dispose();
            _cache.Clear();
        }
    }
}
