using System.Drawing;

namespace FencesClone.Config;

/// <summary>围栏的分类规则。</summary>
public class ClassifyRule
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "新规则";
    /// <summary>匹配字段：extension / name / contains / prefix / suffix / directory / file / created。</summary>
    public string Field { get; set; } = "extension";
    /// <summary>匹配值，多个用英文逗号分隔，如 .png,.jpg。created 支持 &gt;2024-01-01 / &lt;2024-06-01。</summary>
    public string Value { get; set; } = "";
    public bool Enabled { get; set; } = true;
}

/// <summary>围栏内图标的排序方式。</summary>
public enum FenceSort
{
    Name = 0,
    Type = 1,
    Created = 2,
    Modified = 3,
}

/// <summary>一个围栏（分组）的持久化数据。</summary>
public class FenceData
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Title { get; set; } = "新建围栏";
    public int X { get; set; }
    public int Y { get; set; }
    public int Width { get; set; } = 260;
    public int Height { get; set; } = 180;
    public bool Collapsed { get; set; }
    /// <summary>锁定位置和大小（锁定后不可拖拽、不可拉伸）。</summary>
    public bool Locked { get; set; }
    public int ColorArgb { get; set; } = Color.FromArgb(70, 40, 120, 200).ToArgb();
    public List<string> Items { get; set; } = new();
    /// <summary>规则 Id 列表：命中这些规则的桌面项自动进入本围栏。</summary>
    public List<string> RuleIds { get; set; } = new();
    /// <summary>Folder Portal：绑定的文件夹路径，为空表示普通围栏。</summary>
    public string PortalFolder { get; set; } = "";
    public FenceSort Sort { get; set; } = FenceSort.Name;
}

/// <summary>全局设置，整体序列化为 settings.json。</summary>
public class AppSettings
{
    /// <summary>配置结构版本，用于旧配置自动升级。</summary>
    public int Version { get; set; } = 3;
    public bool HideAll { get; set; }
    public int HotkeyModifiers { get; set; } = 0x0002 | 0x0001; // Ctrl+Alt
    public int HotkeyVirtualKey { get; set; } = 0x20;           // Space
    public bool StartWithWindows { get; set; }
    /// <summary>隐私模式：围栏内容用纯色遮盖，鼠标移入时临时显示。</summary>
    public bool PrivacyMode { get; set; }
    /// <summary>界面主题。</summary>
    public ThemeKind Theme { get; set; } = ThemeKind.FluentDark;
    /// <summary>围栏不透明度 10-100，越低越透明。</summary>
    public int Opacity { get; set; } = 100;
    /// <summary>是否开启局域网搜索服务（HTTP）。</summary>
    public bool LanSearchEnabled { get; set; }
    /// <summary>局域网搜索服务端口。</summary>
    public int LanSearchPort { get; set; } = 8734;
    public List<FenceData> Fences { get; set; } = new();
    public List<ClassifyRule> Rules { get; set; } = new();
}
