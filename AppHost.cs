using System.Drawing;
using System.Windows.Forms;
using FencesClone.Config;
using FencesClone.Core;
using FencesClone.Native;
using FencesClone.UI;

namespace FencesClone;

/// <summary>应用主控制器：管理托盘、桌面层、热键、监控与生命周期。</summary>
public sealed class AppHost : ApplicationContext
{
    private readonly AppSettings _settings;
    private readonly DesktopHost _desktop;
    private readonly IconProvider _icons;
    private readonly NotifyIcon _tray;
    private readonly DesktopCanvas _canvas;
    private readonly HotKey _hotkey;
    private readonly HotKey _searchHotkey;
    private readonly DesktopWatcher _watcher;
    private readonly FileIndex _fileIndex;
    private readonly LanSearchServer _lanServer;
    private SearchForm? _searchForm;
    private ToolStripMenuItem? _lanToggle;
    private bool _peeking;
    private bool _exiting;

    public AppHost()
    {
        _settings = SettingsStore.Load();
        _desktop = new DesktopHost();
        IntPtr host = _desktop.FindDesktopHost();
        if (host == IntPtr.Zero)
            host = Win32.FindWindow("Progman", "Program Manager");

        _icons = new IconProvider();
        var bounds = DesktopHost.VirtualScreenBounds();
        _canvas = new DesktopCanvas(bounds, host, _settings, _icons);
        _canvas.StateChanged += OnStateChanged;

        // 旧版本配置（单围栏）自动升级为多围栏分类布局。
        if (_settings.Version < 2)
        {
            _canvas.ResetLayout();
            _settings.Version = 2;
        }
        _settings.Version = 3;
        SettingsStore.Save(_settings);

        // 隐藏原生图标——自绘层接管桌面呈现。
        _desktop.HideNativeIcons();
        _canvas.Invalidate();

        _watcher = new DesktopWatcher();
        _watcher.Changed += () =>
        {
            _canvas.Invalidate();
            _canvas.RefreshItems();
        };

        _hotkey = new HotKey((uint)_settings.HotkeyModifiers, (uint)_settings.HotkeyVirtualKey);
        _hotkey.Triggered += TogglePeek;

        // Everything 风格搜索：Ctrl+Alt+F 唤起，后台建内存索引
        _fileIndex = new FileIndex();
        _fileIndex.BuildAsync();
        _searchHotkey = new HotKey(Win32.MOD_CONTROL | Win32.MOD_ALT, 0x46, id: 0x0002); // Ctrl+Alt+F
        _searchHotkey.Triggered += OpenSearch;

        // 局域网搜索服务（HTTP）
        _lanServer = new LanSearchServer(_fileIndex);
        if (_settings.LanSearchEnabled)
            _lanServer.Start(_settings.LanSearchPort);

        _tray = new NotifyIcon
        {
            Icon = SystemIcons.Application,
            Text = "FencesClone - 桌面围栏",
            Visible = true,
        };
        _tray.ContextMenuStrip = BuildTrayMenu();
        _tray.DoubleClick += (_, _) => ToggleHideAll();

        _canvas.SetPrivacy(_settings.PrivacyMode);
    }

    private ContextMenuStrip BuildTrayMenu()
    {
        var menu = new ContextMenuStrip();

        menu.Items.Add("搜索文件 (Ctrl+Alt+F)", null, (_, _) => OpenSearch());
        menu.Items.Add("打开局域网搜索页面", null, (_, _) => OpenLanPage());
        _lanToggle = new ToolStripMenuItem("开启局域网搜索服务")
        {
            Checked = _settings.LanSearchEnabled,
            CheckOnClick = false,
        };
        _lanToggle.Click += (_, _) => ToggleLanSearch();
        menu.Items.Add(_lanToggle);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("新建围栏", null, (_, _) => _canvas.AddFence());
        menu.Items.Add("显示/隐藏所有围栏", null, (_, _) => ToggleHideAll());
        menu.Items.Add("刷新桌面", null, (_, _) => _canvas.RefreshItems());
        menu.Items.Add("排序所有围栏", null, (_, _) => _canvas.SortAllFences());
        menu.Items.Add("重置为分类布局", null, (_, _) => _canvas.ResetLayout());
        menu.Items.Add("设置...", null, (_, _) => OpenSettings());
        menu.Items.Add(new ToolStripSeparator());

        var startup = new ToolStripMenuItem("开机自启")
        {
            Checked = _settings.StartWithWindows,
            CheckOnClick = true,
        };
        startup.CheckedChanged += (_, _) =>
        {
            _settings.StartWithWindows = startup.Checked;
            SettingsStore.SetRunAtStartup(startup.Checked, Application.ExecutablePath);
            OnStateChanged();
        };
        menu.Items.Add(startup);

        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("退出", null, (_, _) => ExitThread());
        return menu;
    }

    private void OpenSettings()
    {
        bool lanWasEnabled = _settings.LanSearchEnabled;
        int lanOldPort = _settings.LanSearchPort;

        using var form = new SettingsForm(
            _settings,
            onHotKeyChanged: () =>
            {
                _hotkey.Change((uint)_settings.HotkeyModifiers, (uint)_settings.HotkeyVirtualKey);
                OnStateChanged();
            },
            onPrivacyChanged: () =>
            {
                _canvas.SetPrivacy(_settings.PrivacyMode);
                OnStateChanged();
            },
            onThemeChanged: () =>
            {
                _canvas.Invalidate();
                OnStateChanged();
            });
        form.ShowDialog();

        // 局域网配置变化时应用
        if (_settings.LanSearchEnabled != lanWasEnabled || _settings.LanSearchPort != lanOldPort)
        {
            ApplyLanServer();
            if (_lanToggle is not null) _lanToggle.Checked = _settings.LanSearchEnabled;
        }

        // 启动时若已开启隐私模式，应用一次
        _canvas.SetPrivacy(_settings.PrivacyMode);
    }

    private void OpenSearch()
    {
        if (_searchForm is null || _searchForm.IsDisposed)
            _searchForm = new SearchForm(_fileIndex);
        if (_searchForm.Visible)
        {
            _searchForm.BringToFront();
            _searchForm.Focus();
        }
        else
        {
            _searchForm.Show();
        }
    }

    private void ToggleLanSearch()
    {
        _settings.LanSearchEnabled = !_settings.LanSearchEnabled;
        ApplyLanServer();
        if (_lanToggle is not null) _lanToggle.Checked = _settings.LanSearchEnabled;
        OnStateChanged();
    }

    /// <summary>按当前配置启动/停止局域网搜索服务。</summary>
    private void ApplyLanServer()
    {
        if (_settings.LanSearchEnabled)
            _lanServer.Start(_settings.LanSearchPort);
        else
            _lanServer.Stop();
    }

    private void OpenLanPage()
    {
        if (!_lanServer.IsRunning)
        {
            _settings.LanSearchEnabled = true;
            ApplyLanServer();
            if (_lanToggle is not null) _lanToggle.Checked = true;
            OnStateChanged();
        }
        if (!_lanServer.IsRunning)
        {
            MessageBox.Show("局域网搜索服务启动失败，端口可能被占用或被防火墙拦截。", "FencesClone",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        string url = $"http://localhost:{_settings.LanSearchPort}/";
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true }); }
        catch { }
    }

    private void ToggleHideAll() => _canvas.ToggleHideAll();

    private void TogglePeek()
    {
        _peeking = !_peeking;
        _canvas.SetPeek(_peeking);
    }

    private void OnStateChanged()
    {
        // 把围栏顺序与内容写回配置（供下次启动恢复）。
        // 具体序列化在 DesktopCanvas.ExportState() 中完成（见下）。
        SettingsStore.Save(_settings);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !_exiting)
        {
            _exiting = true;
            SettingsStore.Save(_settings);
            _hotkey.Dispose();
            _searchHotkey.Dispose();
            _lanServer.Dispose();
            _watcher.Dispose();
            _desktop.RestoreNativeIcons();
            _canvas.CloseAndRelease();
            _icons.Dispose();
            _tray.Visible = false;
            _tray.Dispose();
        }
        base.Dispose(disposing);
    }

    protected override void OnMainFormClosed(object? sender, EventArgs e)
    {
        // 托盘程序无主窗体，关闭窗体不退出。
    }
}
