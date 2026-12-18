namespace FencesClone.Core;

/// <summary>桌面上的一个条目（文件/文件夹/快捷方式）。</summary>
public sealed class DesktopItem
{
    public string Path { get; }
    public string Name { get; set; }
    public bool IsDirectory { get; }
    public string Extension { get; }
    public DateTime Created { get; }
    public DateTime Modified { get; }

    public DesktopItem(string path)
    {
        Path = path;
        Name = System.IO.Path.GetFileNameWithoutExtension(path);
        IsDirectory = Directory.Exists(path);
        Extension = IsDirectory ? string.Empty : System.IO.Path.GetExtension(path);

        try
        {
            Created = File.GetCreationTime(path);
            Modified = File.GetLastWriteTime(path);
        }
        catch
        {
            Created = DateTime.MinValue;
            Modified = DateTime.MinValue;
        }
    }

    public override bool Equals(object? obj) =>
        obj is DesktopItem other &&
        string.Equals(Path, other.Path, StringComparison.OrdinalIgnoreCase);

    public override int GetHashCode() =>
        StringComparer.OrdinalIgnoreCase.GetHashCode(Path);
}
