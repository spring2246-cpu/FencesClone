using System.Drawing;

namespace FencesClone.Config;

public enum ThemeKind
{
    FluentDark = 0,
    FluentLight = 1,
    FrostedBlue = 2,
    ClassicGlass = 3,
    Stealth = 4,
}

/// <summary>一套围栏配色方案。所有颜色均为带 Alpha 的 ARGB。</summary>
public sealed class ThemePalette
{
    public string Name { get; init; } = "";
    public Color Top { get; init; }
    public Color Bottom { get; init; }
    public Color TitleText { get; init; }
    public Color SubText { get; init; }
    public Color Border { get; init; }
    public Color Highlight { get; init; }   // 顶部高光线、强调色
    public Color Accent { get; init; }      // 选中/折叠按钮/圆点
    public Color LabelBg { get; init; }     // 图标标签背景
    public Color LabelText { get; init; }
    public Color Shadow { get; init; }
    public bool DrawShadow { get; init; } = true;
    public bool DrawTitleDivider { get; init; } = true;
}

public static class Themes
{
    public static ThemePalette Get(ThemeKind kind) => kind switch
    {
        ThemeKind.FluentLight => new ThemePalette
        {
            Name = "Fluent 浅色",
            Top = Color.FromArgb(175, 250, 250, 252),
            Bottom = Color.FromArgb(170, 232, 236, 242),
            TitleText = Color.FromArgb(255, 32, 36, 44),
            SubText = Color.FromArgb(180, 90, 96, 108),
            Border = Color.FromArgb(120, 255, 255, 255),
            Highlight = Color.FromArgb(180, 255, 255, 255),
            Accent = Color.FromArgb(255, 0, 120, 212),
            LabelBg = Color.FromArgb(200, 255, 255, 255),
            LabelText = Color.FromArgb(255, 40, 44, 52),
            Shadow = Color.FromArgb(45, 0, 0, 0),
        },
        ThemeKind.FrostedBlue => new ThemePalette
        {
            Name = "磨砂蓝",
            Top = Color.FromArgb(140, 30, 92, 168),
            Bottom = Color.FromArgb(150, 16, 62, 124),
            TitleText = Color.FromArgb(255, 255, 255, 255),
            SubText = Color.FromArgb(190, 220, 236, 255),
            Border = Color.FromArgb(150, 140, 200, 255),
            Highlight = Color.FromArgb(120, 220, 240, 255),
            Accent = Color.FromArgb(255, 120, 210, 255),
            LabelBg = Color.FromArgb(70, 8, 40, 90),
            LabelText = Color.FromArgb(255, 255, 255, 255),
            Shadow = Color.FromArgb(60, 0, 20, 60),
        },
        ThemeKind.ClassicGlass => new ThemePalette
        {
            Name = "经典玻璃",
            Top = Color.FromArgb(110, 70, 140, 210),
            Bottom = Color.FromArgb(120, 45, 100, 180),
            TitleText = Color.FromArgb(255, 255, 255, 255),
            SubText = Color.FromArgb(200, 235, 240, 255),
            Border = Color.FromArgb(140, 180, 210, 255),
            Highlight = Color.FromArgb(90, 255, 255, 255),
            Accent = Color.FromArgb(255, 180, 230, 255),
            LabelBg = Color.FromArgb(80, 20, 40, 80),
            LabelText = Color.FromArgb(255, 255, 255, 255),
            Shadow = Color.FromArgb(50, 0, 0, 0),
        },
        ThemeKind.Stealth => new ThemePalette
        {
            Name = "隐匿",
            Top = Color.FromArgb(150, 18, 18, 20),
            Bottom = Color.FromArgb(160, 12, 12, 14),
            TitleText = Color.FromArgb(220, 200, 204, 212),
            SubText = Color.FromArgb(150, 140, 146, 156),
            Border = Color.FromArgb(60, 120, 124, 132),
            Highlight = Color.FromArgb(40, 200, 204, 212),
            Accent = Color.FromArgb(255, 110, 118, 128),
            LabelBg = Color.FromArgb(120, 0, 0, 0),
            LabelText = Color.FromArgb(235, 225, 228, 234),
            Shadow = Color.FromArgb(70, 0, 0, 0),
        },
        _ => new ThemePalette
        {
            Name = "Fluent 深色",
            Top = Color.FromArgb(150, 48, 50, 56),
            Bottom = Color.FromArgb(160, 30, 32, 38),
            TitleText = Color.FromArgb(255, 245, 246, 250),
            SubText = Color.FromArgb(170, 170, 176, 190),
            Border = Color.FromArgb(90, 255, 255, 255),
            Highlight = Color.FromArgb(60, 255, 255, 255),
            Accent = Color.FromArgb(255, 96, 165, 250),
            LabelBg = Color.FromArgb(110, 12, 12, 16),
            LabelText = Color.FromArgb(255, 236, 238, 244),
            Shadow = Color.FromArgb(70, 0, 0, 0),
        },
    };

    public static string[] Names => Enum.GetNames<ThemeKind>()
        .Select(n => n switch
        {
            "FluentDark" => "Fluent 深色",
            "FluentLight" => "Fluent 浅色",
            "FrostedBlue" => "磨砂蓝",
            "ClassicGlass" => "经典玻璃",
            "Stealth" => "隐匿",
            _ => n,
        })
        .ToArray();
}
