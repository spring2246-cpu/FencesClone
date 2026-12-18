using System.Windows.Forms;
using FencesClone.Core;
using FencesClone.Native;

namespace FencesClone.UI;

/// <summary>
/// Everything 风格的即时搜索窗口：输入即出结果，支持内存索引与搜索语法。
/// </summary>
public sealed class SearchForm : Form
{
    private readonly FileIndex _index;
    private readonly TextBox _searchBox;
    private readonly ListView _results;
    private readonly Label _status;
    private readonly System.Windows.Forms.Timer? _debounce;
    private List<IndexEntry> _current = new();

    public SearchForm(FileIndex index)
    {
        _index = index;
        Text = "FencesClone 搜索";
        Size = new Size(820, 560);
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = new Size(600, 400);
        BackColor = Color.FromArgb(32, 32, 36);
        ForeColor = Color.FromArgb(235, 235, 240);
        Font = new Font("Microsoft YaHei UI", 9f);
        ShowInTaskbar = true;

        // 搜索框
        _searchBox = new TextBox
        {
            Dock = DockStyle.Top,
            Height = 38,
            Font = new Font("Microsoft YaHei UI", 14f),
            BackColor = Color.FromArgb(45, 45, 50),
            ForeColor = Color.White,
            BorderStyle = BorderStyle.FixedSingle,
            Padding = new Padding(8, 6, 8, 6),
        };
        _searchBox.TextChanged += (_, _) => { _debounce?.Stop(); _debounce?.Start(); };

        // 结果列表
        _results = new ListView
        {
            Dock = DockStyle.Fill,
            View = View.Details,
            FullRowSelect = true,
            BackColor = Color.FromArgb(38, 38, 42),
            ForeColor = Color.FromArgb(230, 230, 236),
            BorderStyle = BorderStyle.None,
        };
        _results.Columns.Add("名称", 320);
        _results.Columns.Add("路径", 380);
        _results.Columns.Add("大小", 90);
        _results.DoubleClick += (_, _) => OpenSelected();
        _results.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter) OpenSelected();
            if (e.KeyCode == Keys.Escape) Close();
        };
        _results.ContextMenuStrip = BuildResultMenu();

        // 状态栏
        _status = new Label
        {
            Dock = DockStyle.Bottom,
            Height = 26,
            TextAlign = ContentAlignment.MiddleLeft,
            Padding = new Padding(10, 0, 0, 0),
            ForeColor = Color.FromArgb(150, 170, 195),
        };

        var debounce = new System.Windows.Forms.Timer { Interval = 120 };
        debounce.Tick += (_, _) => { debounce.Stop(); DoSearch(); };
        _debounce = debounce;

        Controls.Add(_results);
        Controls.Add(_searchBox);
        Controls.Add(_status);

        _searchBox.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Escape) Close();
            if (e.KeyCode == Keys.Down && _results.Items.Count > 0) _results.Items[0].Selected = true;
        };

        UpdateStatus();
        _index.BuildCompleted += () => BeginInvoke(new Action(UpdateStatus));
        Shown += (_, _) => _searchBox.Focus();
    }

    private ContextMenuStrip BuildResultMenu()
    {
        var menu = new ContextMenuStrip();
        menu.Items.Add("打开", null, (_, _) => OpenSelected());
        menu.Items.Add("在资源管理器中显示", null, (_, _) =>
        {
            if (_results.SelectedIndices.Count == 0) return;
            var e = _current[_results.SelectedIndices[0]];
            Shell32.ShellExecute(Handle, "open", "explorer.exe", $"/select,\"{e.Path}\"", null, 1);
        });
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("复制路径", null, (_, _) =>
        {
            if (_results.SelectedIndices.Count == 0) return;
            Clipboard.SetText(_current[_results.SelectedIndices[0]].Path);
        });
        return menu;
    }

    private void OpenSelected()
    {
        if (_results.SelectedIndices.Count == 0) return;
        var e = _current[_results.SelectedIndices[0]];
        Shell32.ShellExecute(Handle, "open", e.Path, null, null, 1);
    }

    private void DoSearch()
    {
        string q = _searchBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(q)) { _results.Items.Clear(); _current.Clear(); UpdateStatus(); return; }

        _current = _index.Search(q, maxResults: 1000);
        _results.BeginUpdate();
        _results.Items.Clear();
        foreach (var e in _current)
        {
            var item = new ListViewItem(e.Name);
            item.SubItems.Add(e.Path);
            item.SubItems.Add(e.IsDirectory ? "" : FormatSize(e.Size));
            _results.Items.Add(item);
        }
        _results.EndUpdate();
        UpdateStatus();
    }

    private void UpdateStatus()
    {
        _status.Text = _index.IsReady
            ? $"已索引 {_index.Count:N0} 个文件/文件夹    支持: 空格AND  |OR  !排除  *.ext  ext:  path:  size:>10mb  file:  folder:"
            : "正在后台建立文件索引，请稍候…（索引完成后搜索将瞬时返回）";
    }

    private static string FormatSize(long bytes)
    {
        if (bytes < 1024) return bytes + " B";
        if (bytes < 1024 * 1024) return (bytes / 1024.0).ToString("0.0") + " KB";
        if (bytes < 1024 * 1024 * 1024) return (bytes / 1024.0 / 1024.0).ToString("0.0") + " MB";
        return (bytes / 1024.0 / 1024.0 / 1024.0).ToString("0.0") + " GB";
    }
}
