using System.Drawing;
using System.Drawing.Drawing2D;
using System.Text;
using System.Windows.Forms;
using FencesClone.Config;
using FencesClone.Core;
using FencesClone.Native;

namespace FencesClone.UI;

/// <summary>围栏的运行时状态（在持久化数据之上补充交互所需字段）。</summary>
internal sealed class FenceRuntime
{
    public FenceData Data { get; init; } = new();
    public List<DesktopItem> Items { get; } = new();
    public Rectangle Bounds
    {
        get => new(Data.X, Data.Y, Data.Width, Data.Height);
        set { Data.X = value.X; Data.Y = value.Y; Data.Width = value.Width; Data.Height = value.Height; }
    }
}

/// <summary>
/// 桌面主画布：负责绘制所有围栏与图标，并处理全部鼠标/键盘/拖放交互。
/// 坐标均为画布坐标（原点 = 虚拟屏幕左上角），与窗口客户区一致。
/// </summary>
public sealed class DesktopCanvas : LayeredCanvas
{
    private const int TitleHeight = 30;
    private const int CellW = 84;
    private const int CellH = 92;
    private const int IconSize = 40;
    private const int Padding = 10;

    /// <summary>按围栏宽度计算列数——所有绘制/布局/命中测试共用，避免不一致导致图标被截断。</summary>
    private static int ColsFor(int fenceWidth) => Math.Max(1, (fenceWidth - Padding * 2) / CellW);

    private readonly AppSettings _settings;
    private readonly IconProvider _icons;
    private readonly List<FenceRuntime> _fences = new();
    private readonly System.Windows.Forms.Timer _timer;

    private string? _draggingFile;
    private Point _dragStart;
    private bool _draggingFence;
    private bool _resizingFence;
    private FenceRuntime? _activeFence;
    private readonly HashSet<string> _selected = new(StringComparer.OrdinalIgnoreCase);
    private bool _peeking;
    private bool _privacy;
    private Point _cursorCanvas = new(-9999, -9999);
    private bool _needsRender = true;
    private DateTime _lastClickTime;
    private Point _lastClickPoint;

    // 框选
    private bool _marqueeSelecting;
    private Point _marqueeOrigin;
    private Point _marqueeCurrent;

    // 内联重命名
    private Form? _renameHost;
    private TextBox? _renameBox;
    private string? _renamingPath;

    // 键盘轮询（分层窗口 WS_EX_NOACTIVATE 收不到 WM_KEYDOWN）
    private readonly Dictionary<int, bool> _keyWasDown = new();

    public event Action? StateChanged;

    public DesktopCanvas(Rectangle bounds, IntPtr parent, AppSettings settings, IconProvider icons)
        : base(bounds, parent)
    {
        _settings = settings;
        _icons = icons;
        // 仅首次启动（无围栏配置）时自动布局；已有配置则保持用户调整过的位置。
        bool firstRun = _settings.Fences.Count == 0;
        BuildRuntime(relayout: firstRun);

        Win32.DragAcceptFiles(Handle, true);
        ApplyPeekZOrder();

        _timer = new System.Windows.Forms.Timer { Interval = 30 };
        _timer.Tick += (_, _) =>
        {
            PollKeyboard();
            if (_needsRender) { _needsRender = false; Render(); }
        };
        _timer.Start();
    }

    /// <summary>生成默认的多围栏分类布局。尺寸/位置由 AutoLayout 按内容计算。</summary>
    private void CreateDefaultLayout()
    {
        _settings.Fences.Clear();
        _settings.Rules.Clear();

        ClassifyRule Rule(string field, string value)
        {
            var r = new ClassifyRule { Field = field, Value = value };
            _settings.Rules.Add(r);
            return r;
        }

        var ruleDoc = Rule("extension", ".doc,.docx,.pdf,.xls,.xlsx,.ppt,.pptx,.txt,.rtf,.csv");
        var rulePic = Rule("extension", ".png,.jpg,.jpeg,.gif,.bmp,.webp,.svg");
        var ruleArchive = Rule("extension", ".zip,.rar,.7z");
        var ruleCad = Rule("extension", ".dwg,.dxf");
        var ruleLnk = Rule("extension", ".lnk,.url,.exe,.bat");
        var ruleFolder = Rule("directory", "*");

        _settings.Fences.Add(new FenceData
        {
            Title = "文档", ColorArgb = Color.FromArgb(95, 40, 120, 200).ToArgb(),
            RuleIds = new List<string> { ruleDoc.Id },
        });
        _settings.Fences.Add(new FenceData
        {
            Title = "图片截图", ColorArgb = Color.FromArgb(90, 150, 80, 180).ToArgb(),
            RuleIds = new List<string> { rulePic.Id },
        });
        _settings.Fences.Add(new FenceData
        {
            Title = "文件夹", ColorArgb = Color.FromArgb(90, 200, 150, 60).ToArgb(),
            RuleIds = new List<string> { ruleFolder.Id },
        });
        _settings.Fences.Add(new FenceData
        {
            Title = "CAD 图纸", ColorArgb = Color.FromArgb(90, 120, 80, 180).ToArgb(),
            RuleIds = new List<string> { ruleCad.Id },
        });
        _settings.Fences.Add(new FenceData
        {
            Title = "压缩包", ColorArgb = Color.FromArgb(90, 180, 120, 60).ToArgb(),
            RuleIds = new List<string> { ruleArchive.Id },
        });
        _settings.Fences.Add(new FenceData
        {
            Title = "程序与快捷方式", ColorArgb = Color.FromArgb(90, 150, 90, 170).ToArgb(),
            RuleIds = new List<string> { ruleLnk.Id },
        });
        _settings.Fences.Add(new FenceData
        {
            Title = "其他", ColorArgb = Color.FromArgb(85, 110, 110, 130).ToArgb(),
        });
    }

    /// <summary>
    /// 按图标数量计算每个围栏的自适应尺寸，并以网格流式排列，避免互相重叠。
    /// </summary>
    private void AutoLayout(bool keepPosition = false)
    {
        if (_fences.Count == 0) return;

        var screen = Screen.PrimaryScreen?.Bounds ?? new Rectangle(0, 0, 1920, 1080);
        int marginX = Math.Max(16, screen.X + 16);
        int marginY = Math.Max(16, screen.Y + 16);
        int gap = 16;

        const int fenceWidth = 268;

        // 保留用户已调整的位置/尺寸：只把装不下图标的高度补足（不缩不挪），
        // 这样旧的“矮围栏”会自动长高显示全部图标，同时不覆盖用户的拉伸结果。
        if (keepPosition)
        {
            foreach (var fence in _fences)
            {
                if (fence.Data.Locked) continue; // 锁定的围栏不动尺寸
                int w = fence.Data.Width <= 0 ? fenceWidth : fence.Data.Width;
                int c = ColsFor(w);
                int rows = Math.Max(1, (int)Math.Ceiling(fence.Items.Count / (double)c));
                int need = TitleHeight + rows * CellH + Padding + 4;
                if (fence.Data.Height < need) fence.Data.Height = need;
            }
            return;
        }

        int cols = ColsFor(fenceWidth); // 与 DrawFence 一致（宽度268 → 2列）

        // 第一步：按实际列数计算自适应高度，保证所有图标都显示得下。
        int maxHeight = Math.Max(300, screen.Height - marginY - 40);
        foreach (var fence in _fences)
        {
            int rows = Math.Max(1, (int)Math.Ceiling(fence.Items.Count / (double)cols));
            fence.Data.Width = fenceWidth;
            fence.Data.Height = Math.Min(maxHeight, TitleHeight + rows * CellH + Padding + 4);
        }

        // 第二步：固定网格排列，每行最多 4 个围栏，靠左排列不贴右边缘。
        const int maxPerRow = 4;
        int x = marginX;
        int y = marginY;
        int rowHeight = 0;
        int inRow = 0;

        foreach (var fence in _fences)
        {
            if (inRow >= maxPerRow)
            {
                inRow = 0;
                x = marginX;
                y += rowHeight + gap;
                rowHeight = 0;
            }
            fence.Data.X = x;
            fence.Data.Y = y;
            x += fence.Data.Width + gap;
            rowHeight = Math.Max(rowHeight, fence.Data.Height);
            inRow++;
        }

        Diag.Write("自动布局完成: " + string.Join(", ",
            _fences.Select(f => $"{f.Data.Title}({f.Data.X},{f.Data.Y},{f.Data.Width}x{f.Data.Height},{f.Items.Count}项)")));
    }

    /// <summary>供托盘调用：重置为默认分类布局。</summary>
    public void ResetLayout()
    {
        _settings.Fences.Clear();
        _settings.Rules.Clear();
        CreateDefaultLayout();
        BuildRuntime(relayout: true);
        Invalidate();
        SettingsStore.Save(_settings);
        StateChanged?.Invoke();
    }

    private void BuildRuntime(bool relayout = false)
    {
        _fences.Clear();
        var all = DesktopScanner.Scan();
        var assigned = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // 首次启动：没有围栏时生成默认的分类布局。
        if (_settings.Fences.Count == 0)
        {
            CreateDefaultLayout();
            SettingsStore.Save(_settings);
        }

        // 先恢复手动归类的条目（含持久化、Folder Portal），标记为已认领。
        foreach (var data in _settings.Fences)
        {
            var fence = new FenceRuntime { Data = data };

            if (!string.IsNullOrWhiteSpace(data.PortalFolder) && Directory.Exists(data.PortalFolder))
            {
                try
                {
                    foreach (var p in Directory.EnumerateFileSystemEntries(data.PortalFolder))
                        fence.Items.Add(new DesktopItem(p));
                }
                catch { }
            }

            foreach (var p in data.Items)
            {
                var item = new DesktopItem(p);
                if (!fence.Items.Contains(item)) fence.Items.Add(item);
            }

            foreach (var it in fence.Items) assigned.Add(it.Path);
            _fences.Add(fence);
        }

        // 再按规则归类：每个条目只进入第一个命中的围栏，避免重复。
        foreach (var fence in _fences)
        {
            var ruleIds = new HashSet<string>(fence.Data.RuleIds, StringComparer.OrdinalIgnoreCase);
            if (ruleIds.Count == 0) continue;

            foreach (var item in all)
            {
                if (assigned.Contains(item.Path)) continue;
                var hits = RuleEngine.Match(item, _settings.Rules.Where(r => ruleIds.Contains(r.Id)));
                if (hits.Count > 0)
                {
                    fence.Items.Add(item);
                    assigned.Add(item.Path);
                }
            }
        }

        // 仍未归类的条目放进“其他”围栏（没有则放第一个），避免图标“消失”。
        var fallback = _fences.FirstOrDefault(f => f.Data.Title == "其他") ?? _fences.FirstOrDefault();
        if (fallback is not null)
        {
            foreach (var item in all)
            {
                if (!assigned.Contains(item.Path))
                {
                    fallback.Items.Add(item);
                    assigned.Add(item.Path);
                }
            }
        }

        // 应用每个围栏的排序方式
        foreach (var fence in _fences)
            if (fence.Data.Sort != FenceSort.Name) ApplySort(fence);

        Diag.Write($"归类完成: 扫描{all.Count}项 -> " +
            string.Join(", ", _fences.Select(f => $"{f.Data.Title}={f.Items.Count}")));

        AutoLayout(keepPosition: !relayout);
    }

    /// <summary>桌面内容发生变化时重建运行时数据。</summary>
    public void RefreshItems()
    {
        BuildRuntime();
        Invalidate();
    }

    public void Invalidate() => _needsRender = true;

    public void AddFence()
    {
        var data = new FenceData
        {
            Title = $"围栏 {_fences.Count + 1}",
            X = 40 + (_fences.Count % 4) * 300,
            Y = 40 + (_fences.Count / 4) * 220,
            Width = 270,
            Height = 190,
        };
        _settings.Fences.Add(data);
        _fences.Add(new FenceRuntime { Data = data });
        Invalidate();
        StateChanged?.Invoke();
    }

    public void ToggleHideAll()
    {
        _settings.HideAll = !_settings.HideAll;
        Win32.ShowWindow(Handle, _settings.HideAll ? Win32.SW_HIDE : Win32.SW_SHOW);
        if (!_settings.HideAll) { ApplyPeekZOrder(); Invalidate(); }
        StateChanged?.Invoke();
    }

    public void SetPeek(bool on)
    {
        _peeking = on;
        ApplyPeekZOrder();
        Invalidate();
    }

    public void SetPrivacy(bool on)
    {
        _settings.PrivacyMode = on;
        _privacy = on;
        Invalidate();
    }

    private void ApplyPeekZOrder()
    {
        if (_peeking)
            Win32.SetWindowPos(Handle, new IntPtr(Win32.HWND_TOPMOST), 0, 0, 0, 0,
                Win32.SWP_NOMOVE | Win32.SWP_NOSIZE | Win32.SWP_NOACTIVATE | Win32.SWP_SHOWWINDOW);
        else
            Win32.SetWindowPos(Handle, new IntPtr(Win32.HWND_NOTOPMOST), 0, 0, 0, 0,
                Win32.SWP_NOMOVE | Win32.SWP_NOSIZE | Win32.SWP_NOACTIVATE);
    }

    protected override void OnDraw(Graphics g)
    {
        g.Clear(Color.Transparent);
        if (_settings.HideAll) return;

        foreach (var fence in _fences.AsEnumerable().Reverse())
            DrawFence(g, fence);

        // 隐私模式：鼠标未悬停的围栏，遮盖其图标内容
        if (_privacy && !_peeking)
        {
            foreach (var fence in _fences)
            {
                if (fence.Bounds.Contains(_cursorCanvas)) continue;
                var mask = new Rectangle(fence.Bounds.X, fence.Bounds.Y + TitleHeight,
                    fence.Bounds.Width, fence.Bounds.Height - TitleHeight);
                using var mb = new SolidBrush(Color.FromArgb(235, 30, 30, 34));
                g.FillRectangle(mb, mask);
            }
        }

        // 框选矩形
        if (_marqueeSelecting)
        {
            var rect = MarqueeRect();
            using var mb = new SolidBrush(Color.FromArgb(40, 120, 180, 255));
            using var mp = new Pen(Color.FromArgb(180, 160, 200, 255), 1f);
            g.FillRectangle(mb, rect);
            g.DrawRectangle(mp, rect);
        }
    }

    private Rectangle MarqueeRect()
    {
        int x = Math.Min(_marqueeOrigin.X, _marqueeCurrent.X);
        int y = Math.Min(_marqueeOrigin.Y, _marqueeCurrent.Y);
        int w = Math.Abs(_marqueeCurrent.X - _marqueeOrigin.X);
        int h = Math.Abs(_marqueeCurrent.Y - _marqueeOrigin.Y);
        return new Rectangle(x, y, w, h);
    }

    private void DrawFence(Graphics g, FenceRuntime fence)
    {
        var b = fence.Bounds;
        var theme = Themes.Get(_settings.Theme);
        int r = 12;

        // 阴影：向下偏移的深色圆角层
        if (theme.DrawShadow)
        {
            var shadowRect = new Rectangle(b.X + 2, b.Y + 5, b.Width, b.Height);
            using var sp = RoundedRect(shadowRect, r);
            using var sb = new SolidBrush(theme.Shadow);
            g.FillPath(sb, sp);
        }

        // 主体：垂直渐变磨砂玻璃，按全局不透明度缩放
        float opacity = Math.Clamp(_settings.Opacity, 10, 100) / 100f;
        var top = Color.FromArgb((int)(theme.Top.A * opacity), theme.Top);
        var bottom = Color.FromArgb((int)(theme.Bottom.A * opacity), theme.Bottom);
        using var path = RoundedRect(b, r);
        using var grad = new LinearGradientBrush(
            new Point(b.X, b.Y), new Point(b.X, b.Bottom), top, bottom);
        g.FillPath(grad, path);

        // 边框
        using var pen = new Pen(theme.Border, 1f);
        g.DrawPath(pen, path);

        // 顶部高光细线（玻璃质感）
        using var hi = new Pen(theme.Highlight, 1f);
        g.DrawLine(hi, b.X + r, b.Y + 1, b.Right - r, b.Y + 1);

        // 右下角拉伸手柄（三道斜线提示可拖拽调整大小；锁定后不显示）
        if (!fence.Data.Collapsed && !fence.Data.Locked)
        {
            using var hp = new Pen(theme.SubText, 1.2f);
            for (int i = 0; i < 3; i++)
            {
                int off = b.Right - 12 + i * 4;
                int yOff = b.Bottom - 12 + i * 4;
                g.DrawLine(hp, off, b.Bottom - 4, b.Right - 4, yOff);
            }
        }

        // 标题栏：强调色圆点 + 标题 + 折叠按钮 + 项目数
        int dotY = b.Y + TitleHeight / 2;
        using (var dot = new SolidBrush(theme.Accent))
            g.FillEllipse(dot, b.X + Padding, dotY - 4, 8, 8);

        using (var titleBrush = new SolidBrush(theme.TitleText))
        using (var font = new Font("Microsoft YaHei UI", 10.5f, FontStyle.Bold))
            g.DrawString(fence.Data.Title, font, titleBrush, b.X + Padding + 15, b.Y + 5);

        string countText = fence.Items.Count.ToString();
        using (var subBrush = new SolidBrush(theme.SubText))
        using (var subFont = new Font("Microsoft YaHei UI", 8.5f))
        {
            var sfRight = new StringFormat { Alignment = StringAlignment.Far };
            g.DrawString(countText, subFont, subBrush,
                new RectangleF(b.X, b.Y + 6, b.Width - Padding - 22, 20), sfRight);
        }

        // 折叠按钮（右上角小三角）
        using (var foldBrush = new SolidBrush(theme.SubText))
        {
            float fx = b.Right - 15, fy = b.Y + 13;
            PointF[] tri = fence.Data.Collapsed
                ? new[] { new PointF(fx - 3, fy - 3), new PointF(fx + 4, fy), new PointF(fx - 3, fy + 3) }
                : new[] { new PointF(fx - 3, fy + 1), new PointF(fx + 4, fy + 1), new PointF(fx, fy - 3) };
            g.FillPolygon(foldBrush, tri);
        }

        // 锁定标记（标题栏右侧小锁）
        if (fence.Data.Locked)
        {
            using var lockPen = new Pen(theme.SubText, 1.4f);
            using var lockFill = new SolidBrush(theme.SubText);
            float lx = b.Right - 34, ly = b.Y + 8;
            g.DrawArc(lockPen, lx + 2, ly, 8, 9, 180, 180);       // 锁梁
            g.FillRectangle(lockFill, lx, ly + 5, 12, 8);         // 锁身
        }

        // 标题分隔线
        if (theme.DrawTitleDivider && !fence.Data.Collapsed)
        {
            using var dv = new Pen(Color.FromArgb(Math.Min(255, theme.Border.A + 20),
                theme.Border.R, theme.Border.G, theme.Border.B), 1f);
            g.DrawLine(dv, b.X + r, b.Y + TitleHeight - 2, b.Right - r, b.Y + TitleHeight - 2);
        }

        // 折叠状态下不绘制图标
        if (fence.Data.Collapsed) return;

        int cols = ColsFor(b.Width);
        int startX = b.X + Padding;
        int startY = b.Y + TitleHeight;
        int index = 0;

        foreach (var item in fence.Items)
        {
            int col = index % cols;
            int row = index / cols;
            int cx = startX + col * CellW;
            int cy = startY + row * CellH;
            if (cy + CellH > b.Bottom) break;

            var cell = new Rectangle(cx, cy, CellW - 4, CellH - 4);

            // 选中态：圆角高亮 + 强调色描边
            if (_selected.Contains(item.Path))
            {
                using var selPath = RoundedRect(cell, 6);
                using var selBrush = new SolidBrush(Color.FromArgb(70, theme.Accent.R, theme.Accent.G, theme.Accent.B));
                g.FillPath(selBrush, selPath);
                using var selPen = new Pen(theme.Accent, 1.2f);
                g.DrawPath(selPen, selPath);
            }
            // 悬停态
            else if (cell.Contains(_cursorCanvas))
            {
                using var hovPath = RoundedRect(cell, 6);
                using var hovBrush = new SolidBrush(Color.FromArgb(35, 255, 255, 255));
                g.FillPath(hovBrush, hovPath);
            }

            var img = _icons.Get(item, IconSize);
            g.DrawImage(img, cx + (CellW - 4 - IconSize) / 2, cy + 4, IconSize, IconSize);

            // 图标标签：无框，文字带 1px 深色描边阴影以保证在任意壁纸上清晰
            var labelRect = new RectangleF(cx, cy + IconSize + 4, CellW - 4, 26);
            using var textBrush = new SolidBrush(theme.LabelText);
            using var labelFont = new Font("Microsoft YaHei UI", 8.5f);
            var sf = new StringFormat
            {
                Alignment = StringAlignment.Center,
                LineAlignment = StringAlignment.Center,
                Trimming = StringTrimming.EllipsisCharacter,
                FormatFlags = StringFormatFlags.NoWrap,
            };
            // 阴影描边（四个方向偏移，无背景框）
            using var shadowBrush = new SolidBrush(Color.FromArgb(200, 0, 0, 0));
            foreach (var off in new[] { new PointF(-1, 0), new PointF(1, 0), new PointF(0, -1), new PointF(0, 1) })
                g.DrawString(item.Name, labelFont, shadowBrush,
                    new RectangleF(labelRect.X + off.X, labelRect.Y + off.Y, labelRect.Width, labelRect.Height), sf);
            g.DrawString(item.Name, labelFont, textBrush, labelRect, sf);

            index++;
        }
    }

    private static GraphicsPath RoundedRect(Rectangle b, int r)
    {
        var path = new GraphicsPath();
        int d = r * 2;
        path.AddArc(b.X, b.Y, d, d, 180, 90);
        path.AddArc(b.Right - d, b.Y, d, d, 270, 90);
        path.AddArc(b.Right - d, b.Bottom - d, d, d, 0, 90);
        path.AddArc(b.X, b.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    protected override void WndProc(ref Message m)
    {
        switch (m.Msg)
        {
            case 0x0002: // WM_DESTROY
                _timer.Dispose();
                base.WndProc(ref m);
                return;
            case Win32.WM_LBUTTONDOWN:
                HandleLeftDown(new Point(Win32.LowWord(m.LParam), Win32.HighWord(m.LParam)));
                return;
            case Win32.WM_MOUSEMOVE:
                var mp = new Point(Win32.LowWord(m.LParam), Win32.HighWord(m.LParam));
                _cursorCanvas = mp;
                if (_privacy) Invalidate();
                HandleMouseMove(mp);
                return;
            case Win32.WM_LBUTTONUP:
                HandleLeftUp();
                return;
            case Win32.WM_LBUTTONDBLCLK:
                HandleDoubleClick(new Point(Win32.LowWord(m.LParam), Win32.HighWord(m.LParam)));
                return;
            case Win32.WM_RBUTTONUP:
                HandleRightClick(new Point(Win32.LowWord(m.LParam), Win32.HighWord(m.LParam)));
                return;
            case Win32.WM_DROPFILES:
                HandleDropFiles(m.WParam);
                return;
        }
        base.WndProc(ref m);
    }

    private FenceRuntime? FenceAt(Point p) =>
        _fences.FirstOrDefault(f => f.Bounds.Contains(p));

    /// <summary>检测鼠标是否命中围栏的拉伸区域（右下角/右边框/下边框）。</summary>
    private FenceRuntime? FenceAtResizeHandle(Point p)
    {
        const int edge = 6;
        const int corner = 18;
        foreach (var f in _fences.AsEnumerable().Reverse())
        {
            var b = f.Bounds;
            // 右下角
            if (new Rectangle(b.Right - corner, b.Bottom - corner, corner, corner).Contains(p))
                return f;
            // 右边框（中部）
            if (p.X >= b.Right - edge && p.X <= b.Right && p.Y > b.Y + TitleHeight && p.Y < b.Bottom)
                return f;
            // 下边框
            if (p.Y >= b.Bottom - edge && p.Y <= b.Bottom && p.X > b.X && p.X < b.Right)
                return f;
        }
        return null;
    }

    private (FenceRuntime fence, DesktopItem item)? ItemAt(Point p)
    {
        foreach (var fence in _fences.AsEnumerable().Reverse())
        {
            if (fence.Data.Collapsed || !fence.Bounds.Contains(p)) continue;
            int cols = ColsFor(fence.Bounds.Width);
            int startX = fence.Bounds.X + Padding;
            int startY = fence.Bounds.Y + TitleHeight;
            for (int i = 0; i < fence.Items.Count; i++)
            {
                int cx = startX + (i % cols) * CellW;
                int cy = startY + (i / cols) * CellH;
                var cell = new Rectangle(cx, cy, CellW - 4, CellH - 4);
                if (cell.Contains(p)) return (fence, fence.Items[i]);
            }
        }
        return null;
    }

    private static bool CtrlDown => (Win32.GetAsyncKeyState(0x11) & 0x8000) != 0;   // VK_CONTROL
    private static bool ShiftDown => (Win32.GetAsyncKeyState(0x10) & 0x8000) != 0;  // VK_SHIFT

    private void HandleLeftDown(Point p)
    {
        // 提交正在进行的重命名
        if (_renameBox is not null) CommitRename();

        // 手动双击兜底
        var now = DateTime.Now;
        if ((now - _lastClickTime).TotalMilliseconds < 450 &&
            Math.Abs(p.X - _lastClickPoint.X) < 6 && Math.Abs(p.Y - _lastClickPoint.Y) < 6)
        {
            _lastClickTime = DateTime.MinValue;
            HandleDoubleClick(p);
            return;
        }
        _lastClickTime = now;
        _lastClickPoint = p;
        _dragStart = p;

        var hit = ItemAt(p);
        if (hit is not null)
        {
            var path = hit.Value.item.Path;
            // 多选修饰键
            if (ShiftDown && _selected.Count > 0)
            {
                // 范围选择：选中同一围栏中从上次锚点到当前的图标
                SelectRange(hit.Value.fence, hit.Value.item);
            }
            else if (CtrlDown)
            {
                if (_selected.Contains(path)) _selected.Remove(path);
                else _selected.Add(path);
            }
            else
            {
                if (!_selected.Contains(path)) _selected.Clear();
                _selected.Add(path);
            }

            _draggingFile = path;
            _activeFence = hit.Value.fence;
            _draggingFence = false;
            _fences.Remove(_activeFence);
            _fences.Add(_activeFence);
        }
        else
        {
            // 优先检测拉伸手柄（右下角/右边/下边）；锁定的围栏不可拉伸
            var resizeTarget = FenceAtResizeHandle(p);
            if (resizeTarget is not null && !resizeTarget.Data.Collapsed && !resizeTarget.Data.Locked)
            {
                _resizingFence = true;
                _activeFence = resizeTarget;
                _dragStart = p;
                return;
            }

            var fence = FenceAt(p);
            if (fence is not null)
            {
                _activeFence = fence;

                // 折叠按钮：标题栏右上角小三角区域
                var fb = new Rectangle(fence.Bounds.Right - 24, fence.Bounds.Y, 24, TitleHeight);
                if (fb.Contains(p))
                {
                    fence.Data.Collapsed = !fence.Data.Collapsed;
                    Invalidate();
                    StateChanged?.Invoke();
                    return;
                }

                _draggingFence = !fence.Data.Locked && p.Y <= fence.Bounds.Y + TitleHeight;
                if (!_draggingFence)
                {
                    // 围栏内空白处按下：清空选择并开始框选
                    _selected.Clear();
                    _marqueeSelecting = true;
                    _marqueeOrigin = p;
                    _marqueeCurrent = p;
                }
                if (_draggingFence)
                {
                    _fences.Remove(fence);
                    _fences.Add(fence);
                }
            }
            else
            {
                _selected.Clear();
                _activeFence = null;
                _draggingFence = false;
                _marqueeSelecting = true;
                _marqueeOrigin = p;
                _marqueeCurrent = p;
            }
        }
        Invalidate();
    }

    private string? _selectionAnchor;

    private void SelectRange(FenceRuntime fence, DesktopItem item)
    {
        int end = fence.Items.IndexOf(item);
        int start = -1;
        if (_selectionAnchor is not null)
            start = fence.Items.FindIndex(i => string.Equals(i.Path, _selectionAnchor, StringComparison.OrdinalIgnoreCase));
        if (start < 0) start = end;

        _selected.Clear();
        for (int i = Math.Min(start, end); i <= Math.Max(start, end); i++)
            _selected.Add(fence.Items[i].Path);
    }

    private void HandleMouseMove(Point p)
    {
        if (_resizingFence && _activeFence is not null)
        {
            var b = _activeFence.Bounds;
            int newW = Math.Max(ColsFor(1) * CellW + Padding * 2, b.Width + (p.X - _dragStart.X));
            int newH = Math.Max(TitleHeight + CellH, b.Height + (p.Y - _dragStart.Y));
            _activeFence.Bounds = new Rectangle(b.X, b.Y, newW, newH);
            _dragStart = p;
            Invalidate();
        }
        else if (_draggingFence && _activeFence is not null)
        {
            var b = _activeFence.Bounds;
            var moved = new Rectangle(b.X + (p.X - _dragStart.X), b.Y + (p.Y - _dragStart.Y), b.Width, b.Height);
            _activeFence.Bounds = moved;
            _dragStart = p;
            Invalidate();
        }
        else if (_marqueeSelecting)
        {
            _marqueeCurrent = p;
            Invalidate();
        }
    }

    private void HandleLeftUp()
    {
        if (_marqueeSelecting)
        {
            // 框选完成：选中矩形内所有图标
            var rect = MarqueeRect();
            if (rect.Width > 6 || rect.Height > 6)
            {
                foreach (var fence in _fences)
                {
                    if (fence.Data.Collapsed) continue;
                    int cols = ColsFor(fence.Bounds.Width);
                    for (int i = 0; i < fence.Items.Count; i++)
                    {
                        int cx = fence.Bounds.X + Padding + (i % cols) * CellW;
                        int cy = fence.Bounds.Y + TitleHeight + (i / cols) * CellH;
                        if (rect.IntersectsWith(new Rectangle(cx, cy, CellW - 4, CellH - 4)))
                            _selected.Add(fence.Items[i].Path);
                    }
                }
            }
            _marqueeSelecting = false;
        }
        else if (_draggingFile is not null && _activeFence is not null)
        {
            // 跨围栏移动：把选中的所有条目移动到目标围栏
            var target = FenceAt(ScreenToCanvas(Cursor.Position));
            if (target is not null && target != _activeFence)
            {
                var moving = _activeFence.Items
                    .Where(i => _selected.Contains(i.Path)).ToList();
                foreach (var item in moving)
                {
                    _activeFence.Items.Remove(item);
                    if (!target.Items.Contains(item)) target.Items.Add(item);
                }
                if (moving.Count > 0) SyncItemsToData();
            }
        }
        _draggingFile = null;
        _draggingFence = false;
        _resizingFence = false;
        if (_selected.Count > 0) _selectionAnchor = _selected.Last();
        Invalidate();
        StateChanged?.Invoke();
    }

    /// <summary>对指定图标开始内联重命名。</summary>
    private void BeginRename(string path)
    {
        if (_renameBox is not null) CommitRename();

        var (fence, item) = _fences
            .SelectMany(f => f.Items.Select(i => (f, i)))
            .FirstOrDefault(x => string.Equals(x.i.Path, path, StringComparison.OrdinalIgnoreCase));
        if (item is null || fence is null) return;

        _renamingPath = path;
        int cols = ColsFor(fence.Bounds.Width);
        int idx = fence.Items.IndexOf(item);
        if (idx < 0) return;
        int cx = fence.Bounds.X + Padding + (idx % cols) * CellW;
        int cy = fence.Bounds.Y + TitleHeight + (idx / cols) * CellH + IconSize + 6;

        // 画布坐标转屏幕坐标
        int screenX = cx + OriginX;
        int screenY = cy + OriginY;

        _renameHost = new Form
        {
            FormBorderStyle = FormBorderStyle.None,
            StartPosition = FormStartPosition.Manual,
            Location = new Point(screenX, screenY),
            Size = new Size(CellW - 4, 26),
            ShowInTaskbar = false,
            BackColor = Color.FromArgb(45, 45, 48),
        };
        _renameBox = new TextBox
        {
            Text = item.Name,
            Dock = DockStyle.Fill,
            BorderStyle = BorderStyle.None,
            BackColor = Color.FromArgb(45, 45, 48),
            ForeColor = Color.White,
            Font = new Font("Microsoft YaHei UI", 9f),
        };
        _renameBox.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter) { CommitRename(); e.SuppressKeyPress = true; }
            else if (e.KeyCode == Keys.Escape) { CancelRename(); e.SuppressKeyPress = true; }
        };
        _renameBox.LostFocus += (_, _) => CommitRename();
        _renameHost.Controls.Add(_renameBox);
        _renameHost.Show();
        _renameBox.Focus();
        _renameBox.SelectAll();
    }

    private void CommitRename()
    {
        if (_renameBox is null || _renamingPath is null) return;
        string newName = _renameBox.Text.Trim();
        string path = _renamingPath;

        // 清理控件
        var host = _renameHost;
        _renameBox = null;
        _renameHost = null;
        _renamingPath = null;
        host?.Hide();
        host?.Dispose();

        if (string.IsNullOrEmpty(newName) || newName == System.IO.Path.GetFileNameWithoutExtension(path))
            return;

        try
        {
            string ext = System.IO.Path.GetExtension(path);
            string dir = System.IO.Path.GetDirectoryName(path)!;
            string newPath = System.IO.Path.Combine(dir, newName + ext);
            if (string.Equals(newPath, path, StringComparison.OrdinalIgnoreCase)) return;
            if (File.Exists(newPath) || Directory.Exists(newPath)) return;

            if (Directory.Exists(path)) Directory.Move(path, newPath);
            else File.Move(path, newPath);

            // 更新所有围栏中对该路径的引用
            foreach (var fence in _fences)
            {
                var it = fence.Items.FirstOrDefault(i => string.Equals(i.Path, path, StringComparison.OrdinalIgnoreCase));
                if (it is not null)
                {
                    var updated = new DesktopItem(newPath);
                    int idx = fence.Items.IndexOf(it);
                    fence.Items[idx] = updated;
                }
            }
            _selected.Clear();
            SyncItemsToData();
            RefreshItems();
        }
        catch (Exception ex)
        {
            Diag.Write("重命名失败: " + ex.Message);
        }
    }

    private void CancelRename()
    {
        var host = _renameHost;
        _renameBox = null;
        _renameHost = null;
        _renamingPath = null;
        host?.Hide();
        host?.Dispose();
    }

    private void HandleDoubleClick(Point p)
    {
        var hit = ItemAt(p);
        if (hit is not null)
        {
            Shell32.ShellExecute(Handle, "open", hit.Value.item.Path, null, null, 1);
            return;
        }
        var fence = FenceAt(p);
        if (fence is not null && p.Y <= fence.Bounds.Y + TitleHeight)
        {
            fence.Data.Collapsed = !fence.Data.Collapsed; // 双击标题折叠/展开
            Invalidate();
            StateChanged?.Invoke();
        }
        else if (fence is null)
        {
            ToggleHideAll(); // 双击桌面空白处隐藏/显示所有围栏
        }
    }

    private void HandleRightClick(Point p)
    {
        var hit = ItemAt(p);
        var menu = new ContextMenuStrip();

        if (hit is not null)
        {
            var path = hit.Value.item.Path;
            int selCount = _selected.Count;
            if (selCount <= 1)
            {
                _selected.Clear();
                _selected.Add(path);
            }

            if (selCount > 1)
            {
                menu.Items.Add($"已选择 {selCount} 项", null, null).Enabled = false;
                menu.Items.Add("打开全部", null, (_, _) =>
                {
                    foreach (var sp in _selected.ToList())
                        Shell32.ShellExecute(Handle, "open", sp, null, null, 1);
                });
                menu.Items.Add("删除选中", null, (_, _) => DeleteSelected());
                menu.Items.Add(new ToolStripSeparator());
                menu.Items.Add("重命名", null, (_, _) => BeginRename(path));
            }
            else
            {
                menu.Items.Add("打开", null, (_, _) => Shell32.ShellExecute(Handle, "open", path, null, null, 1));
                menu.Items.Add("在资源管理器中显示", null, (_, _) =>
                    Shell32.ShellExecute(Handle, "open", "explorer.exe", $"/select,\"{path}\"", null, 1));
                menu.Items.Add(new ToolStripSeparator());
                menu.Items.Add("重命名 (F2)", null, (_, _) => BeginRename(path));
                menu.Items.Add("删除", null, (_, _) => DeleteSelected());
                menu.Items.Add("属性", null, (_, _) =>
                    Shell32.ShellExecute(Handle, "properties", path, null, null, 1));

                // 系统原生扩展菜单（打开方式/发送到/杀毒扫描等）
                ShellContextMenu.AppendVerbs(menu, path, () => RefreshItems());
            }
        }
        else
        {
            var fence = FenceAt(p);
            if (fence is not null && p.Y <= fence.Bounds.Y + TitleHeight)
            {
                // 围栏标题右键 → 围栏管理菜单
                BuildFenceMenu(menu, fence);
            }
            else if (fence is not null)
            {
                menu.Items.Add("新建围栏", null, (_, _) => AddFence());
                menu.Items.Add("刷新", null, (_, _) => RefreshItems());
                menu.Items.Add(_settings.HideAll ? "显示所有围栏" : "隐藏所有围栏", null, (_, _) => ToggleHideAll());
                menu.Items.Add(new ToolStripSeparator());
                BuildFenceMenu(menu, fence);
            }
            else
            {
                menu.Items.Add("新建围栏", null, (_, _) => AddFence());
                menu.Items.Add("刷新", null, (_, _) => RefreshItems());
                menu.Items.Add(_settings.HideAll ? "显示所有围栏" : "隐藏所有围栏", null, (_, _) => ToggleHideAll());
            }
        }

        menu.Show(Cursor.Position);
    }

    private void DeleteSelected()
    {
        foreach (var path in _selected.ToList())
        {
            try
            {
                if (Directory.Exists(path)) Directory.Delete(path, true);
                else if (File.Exists(path)) File.Delete(path);
            }
            catch (Exception ex) { Diag.Write("删除失败: " + path + " - " + ex.Message); }
        }
        _selected.Clear();
        RefreshItems();
    }

    private void HandleDropFiles(IntPtr hDrop)
    {
        uint count = Win32.DragQueryFile(hDrop, 0xFFFFFFFF, IntPtr.Zero, 0);
        var target = FenceAt(ScreenToCanvas(Cursor.Position)) ?? _fences.FirstOrDefault();
        if (target is null) { Win32.DragFinish(hDrop); return; }

        var sb = new StringBuilder(260);
        for (uint i = 0; i < count; i++)
        {
            sb.Clear();
            Win32.DragQueryFile(hDrop, i, sb, (uint)sb.Capacity);
            var item = new DesktopItem(sb.ToString());
            if (!target.Items.Contains(item)) target.Items.Add(item);
        }
        Win32.DragFinish(hDrop);

        SyncItemsToData();
        Invalidate();
        StateChanged?.Invoke();
    }

    private void SyncItemsToData()
    {
        foreach (var fence in _fences)
            fence.Data.Items = fence.Items.Select(i => i.Path).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>围栏标题/空白处的管理菜单：重命名、颜色、排序、Folder Portal、删除。</summary>
    private void BuildFenceMenu(ContextMenuStrip menu, FenceRuntime fence)
    {
        if (menu.Items.Count > 0) menu.Items.Add(new ToolStripSeparator());

        menu.Items.Add("重命名围栏", null, (_, _) => RenameFence(fence));
        menu.Items.Add("折叠/展开", null, (_, _) =>
        {
            fence.Data.Collapsed = !fence.Data.Collapsed;
            Invalidate(); StateChanged?.Invoke();
        });

        // 锁定位置和大小
        var lockItem = new ToolStripMenuItem("锁定位置和大小")
        {
            Checked = fence.Data.Locked,
            CheckOnClick = false,
        };
        lockItem.Click += (_, _) =>
        {
            fence.Data.Locked = !fence.Data.Locked;
            Invalidate(); StateChanged?.Invoke();
        };
        menu.Items.Add(lockItem);

        // 排序子菜单
        var sort = new ToolStripMenuItem("排序方式");
        foreach (FenceSort mode in Enum.GetValues<FenceSort>())
        {
            var capture = mode;
            var item = new ToolStripMenuItem(SortName(mode))
            {
                Checked = fence.Data.Sort == mode,
            };
            item.Click += (_, _) =>
            {
                fence.Data.Sort = capture;
                ApplySort(fence);
                Invalidate(); StateChanged?.Invoke();
            };
            sort.DropDownItems.Add(item);
        }
        menu.Items.Add(sort);

        menu.Items.Add("更改颜色", null, (_, _) => ChangeFenceColor(fence));
        menu.Items.Add("绑定文件夹 (Portal)", null, (_, _) => SetPortal(fence));
        if (!string.IsNullOrWhiteSpace(fence.Data.PortalFolder))
            menu.Items.Add("取消文件夹绑定", null, (_, _) =>
            {
                fence.Data.PortalFolder = "";
                RefreshItems(); StateChanged?.Invoke();
            });

        menu.Items.Add(new ToolStripSeparator());
        var del = new ToolStripMenuItem("删除此围栏")
        {
            ForeColor = Color.FromArgb(220, 90, 90),
        };
        del.Click += (_, _) => DeleteFence(fence);
        menu.Items.Add(del);
    }

    private static string SortName(FenceSort mode) => mode switch
    {
        FenceSort.Name => "按名称",
        FenceSort.Type => "按类型",
        FenceSort.Created => "按创建时间",
        FenceSort.Modified => "按修改时间",
        _ => mode.ToString(),
    };

    private void ApplySort(FenceRuntime fence)
    {
        IEnumerable<DesktopItem> sorted = fence.Data.Sort switch
        {
            FenceSort.Name => fence.Items.OrderBy(i => i.Name, StringComparer.OrdinalIgnoreCase),
            FenceSort.Type => fence.Items.OrderBy(i => i.IsDirectory).ThenBy(i => i.Extension, StringComparer.OrdinalIgnoreCase).ThenBy(i => i.Name, StringComparer.OrdinalIgnoreCase),
            FenceSort.Created => fence.Items.OrderByDescending(i => i.Created),
            FenceSort.Modified => fence.Items.OrderByDescending(i => i.Modified),
            _ => fence.Items,
        };
        var list = sorted.ToList();
        fence.Items.Clear();
        fence.Items.AddRange(list);
        SyncItemsToData();
    }

    public void SortAllFences()
    {
        foreach (var fence in _fences) ApplySort(fence);
        Invalidate();
        StateChanged?.Invoke();
    }

    private void RenameFence(FenceRuntime fence)
    {
        string? input = PromptDialog.Show("重命名围栏", "输入围栏名称：", fence.Data.Title);
        if (!string.IsNullOrWhiteSpace(input))
        {
            fence.Data.Title = input.Trim();
            Invalidate(); StateChanged?.Invoke();
        }
    }

    private void ChangeFenceColor(FenceRuntime fence)
    {
        var current = Color.FromArgb(fence.Data.ColorArgb);
        using var dialog = new ColorDialog { Color = Color.FromArgb(255, current.R, current.G, current.B) };
        if (dialog.ShowDialog() != DialogResult.OK) return;
        // 固定 90 的透明度
        fence.Data.ColorArgb = Color.FromArgb(90, dialog.Color.R, dialog.Color.G, dialog.Color.B).ToArgb();
        Invalidate(); StateChanged?.Invoke();
    }

    private void SetPortal(FenceRuntime fence)
    {
        using var dialog = new FolderBrowserDialog
        {
            Description = "选择要映射到此围栏的文件夹",
            SelectedPath = fence.Data.PortalFolder,
        };
        if (dialog.ShowDialog() != DialogResult.OK) return;
        fence.Data.PortalFolder = dialog.SelectedPath;
        RefreshItems(); StateChanged?.Invoke();
    }

    private void DeleteFence(FenceRuntime fence)
    {
        var result = MessageBox.Show(
            $"确定删除围栏「{fence.Data.Title}」？\n（不会删除其中的文件）",
            "删除围栏", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
        if (result != DialogResult.Yes) return;

        _settings.Fences.Remove(fence.Data);
        _fences.Remove(fence);
        _selected.Clear();
        Invalidate(); StateChanged?.Invoke();
    }

    /// <summary>键盘轮询：处理 F2 重命名、Delete 删除、Ctrl+A 全选（分层窗口收不到 WM_KEYDOWN）。</summary>
    public void PollKeyboard()
    {
        if (_renameBox is not null) return; // 编辑框自己处理按键

        bool f2 = (Win32.GetAsyncKeyState(0x7B) & 0x8000) != 0;
        bool del = (Win32.GetAsyncKeyState(0x2E) & 0x8000) != 0;
        bool a = (Win32.GetAsyncKeyState(0x41) & 0x8000) != 0;

        if (f2 && _selected.Count == 1 && !_keyWasDown.GetValueOrDefault(0x7B))
            BeginRename(_selected.First());
        if (del && _selected.Count > 0 && !_keyWasDown.GetValueOrDefault(0x2E))
            DeleteSelected();
        if (a && CtrlDown && !_keyWasDown.GetValueOrDefault(0x41))
        {
            _selected.Clear();
            foreach (var fence in _fences)
                foreach (var item in fence.Items)
                    _selected.Add(item.Path);
            Invalidate();
        }

        _keyWasDown[0x7B] = f2;
        _keyWasDown[0x2E] = del;
        _keyWasDown[0x41] = a;
    }

}
