using System.Windows.Forms;
using FencesClone.Config;
using FencesClone.Native;

namespace FencesClone.UI;

/// <summary>设置窗口：外观主题、Peek 热键、隐私模式。</summary>
public sealed class SettingsForm : Form
{
    private readonly AppSettings _settings;
    private readonly Action _onHotKeyChanged;
    private readonly Action _onPrivacyChanged;
    private readonly Action _onThemeChanged;
    private uint _modifiers;
    private uint _vk;
    private TextBox _hotkeyBox = null!;
    private CheckBox _privacyCheck = null!;
    private ComboBox _themeCombo = null!;
    private TrackBar _opacityBar = null!;
    private Label _opacityLabel = null!;
    private CheckBox _lanCheck = null!;
    private TextBox _lanPortBox = null!;
    private Label _lanUrlLabel = null!;

    public SettingsForm(AppSettings settings, Action onHotKeyChanged,
        Action onPrivacyChanged, Action onThemeChanged)
    {
        _settings = settings;
        _onHotKeyChanged = onHotKeyChanged;
        _onPrivacyChanged = onPrivacyChanged;
        _onThemeChanged = onThemeChanged;
        _modifiers = (uint)settings.HotkeyModifiers;
        _vk = (uint)settings.HotkeyVirtualKey;

        Text = "FencesClone 设置";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterScreen;
        Size = new Size(430, 495);
        MinimizeBox = false;
        MaximizeBox = false;
        ShowInTaskbar = false;
        TopMost = true;
        BackColor = Color.FromArgb(32, 32, 36);
        ForeColor = Color.FromArgb(235, 235, 240);
        Font = new Font("Microsoft YaHei UI", 9f);

        BuildUi();
        UpdateHotkeyText();
    }

    private void BuildUi()
    {
        // 主题
        var lblTheme = new Label { Text = "界面主题：", Left = 18, Top = 18, Width = 380 };
        _themeCombo = new ComboBox
        {
            Left = 18, Top = 40, Width = 380,
            DropDownStyle = ComboBoxStyle.DropDownList,
            BackColor = Color.FromArgb(45, 45, 50),
            ForeColor = Color.White,
            FlatStyle = FlatStyle.Flat,
        };
        _themeCombo.Items.AddRange(Themes.Names);
        _themeCombo.SelectedIndex = (int)_settings.Theme;

        // 热键
        var lbl1 = new Label { Text = "Peek 热键（点击输入框后按下组合键）：", Left = 18, Top = 82, Width = 380 };
        _hotkeyBox = new TextBox
        {
            Left = 18, Top = 104, Width = 380,
            ReadOnly = true, TextAlign = HorizontalAlignment.Center,
            Font = new Font("Microsoft YaHei UI", 10f),
            BackColor = Color.FromArgb(45, 45, 50),
            ForeColor = Color.White,
            BorderStyle = BorderStyle.FixedSingle,
        };
        _hotkeyBox.KeyDown += HotkeyBox_KeyDown;

        _privacyCheck = new CheckBox
        {
            Text = "隐私模式（围栏内容默认遮盖，鼠标移入时显示）",
            Left = 18, Top = 146, Width = 380,
            Checked = _settings.PrivacyMode,
        };

        var lblOpacity = new Label { Text = "围栏不透明度：", Left = 18, Top = 178, Width = 120 };
        _opacityLabel = new Label
        {
            Text = _settings.Opacity + "%",
            Left = 340, Top = 178, Width = 58,
            ForeColor = Color.FromArgb(160, 200, 240),
        };
        _opacityBar = new TrackBar
        {
            Left = 18, Top = 200, Width = 380, Height = 40,
            Minimum = 10, Maximum = 100, SmallChange = 5, LargeChange = 10,
            Value = Math.Clamp(_settings.Opacity, 10, 100),
        };
        _opacityBar.ValueChanged += (_, _) =>
        {
            _opacityLabel.Text = _opacityBar.Value + "%";
            _settings.Opacity = _opacityBar.Value;
            _onThemeChanged(); // 复用即时刷新回调
        };

        // 局域网搜索
        _lanCheck = new CheckBox
        {
            Text = "开启局域网搜索服务（HTTP，局域网设备浏览器可访问）",
            Left = 18, Top = 250, Width = 390,
            Checked = _settings.LanSearchEnabled,
        };
        var lblPort = new Label { Text = "端口：", Left = 18, Top = 282, Width = 46 };
        _lanPortBox = new TextBox
        {
            Left = 64, Top = 279, Width = 80,
            Text = _settings.LanSearchPort.ToString(),
            BackColor = Color.FromArgb(45, 45, 50),
            ForeColor = Color.White,
            BorderStyle = BorderStyle.FixedSingle,
        };
        _lanUrlLabel = new Label
        {
            Left = 18, Top = 310, Width = 390, Height = 44,
            ForeColor = Color.FromArgb(150, 170, 195),
            Text = BuildLanUrlText(),
        };

        var lbl2 = new Label
        {
            Text = "提示：主题/透明度即时生效；局域网搜索仅暴露搜索接口，不提供文件下载。",
            Left = 18, Top = 358, Width = 390,
            ForeColor = Color.FromArgb(140, 140, 150),
        };

        var ok = new Button
        {
            Text = "确定", Left = 240, Top = 410, Width = 80,
            DialogResult = DialogResult.OK,
            BackColor = Color.FromArgb(0, 120, 212), ForeColor = Color.White, FlatStyle = FlatStyle.Flat,
        };
        var cancel = new Button
        {
            Text = "取消", Left = 330, Top = 410, Width = 80,
            DialogResult = DialogResult.Cancel,
            BackColor = Color.FromArgb(60, 60, 66), ForeColor = Color.White, FlatStyle = FlatStyle.Flat,
        };

        Controls.AddRange(new Control[] { lblTheme, _themeCombo, lbl1, _hotkeyBox, _privacyCheck,
            lblOpacity, _opacityLabel, _opacityBar, _lanCheck, lblPort, _lanPortBox, _lanUrlLabel,
            lbl2, ok, cancel });
        AcceptButton = ok;
        CancelButton = cancel;

        // 主题选择即时预览
        _themeCombo.SelectedIndexChanged += (_, _) =>
        {
            if (_themeCombo.SelectedIndex < 0) return;
            _settings.Theme = (ThemeKind)_themeCombo.SelectedIndex;
            _onThemeChanged();
        };

        _lanPortBox.TextChanged += (_, _) => _lanUrlLabel.Text = BuildLanUrlText();

        ok.Click += (_, _) =>
        {
            bool privacyChanged = _privacyCheck.Checked != _settings.PrivacyMode;
            _settings.HotkeyModifiers = (int)_modifiers;
            _settings.HotkeyVirtualKey = (int)_vk;
            _settings.PrivacyMode = _privacyCheck.Checked;
            _settings.Theme = (ThemeKind)_themeCombo.SelectedIndex;
            _settings.Opacity = _opacityBar.Value;
            _settings.LanSearchEnabled = _lanCheck.Checked;
            if (int.TryParse(_lanPortBox.Text.Trim(), out int port) && port >= 1024 && port <= 65535)
                _settings.LanSearchPort = port;
            _onHotKeyChanged();
            if (privacyChanged) _onPrivacyChanged();
            _onThemeChanged();
        };
    }

    private string BuildLanUrlText()
    {
        string portText = _lanPortBox?.Text ?? _settings.LanSearchPort.ToString();
        if (!int.TryParse(portText, out int port)) port = _settings.LanSearchPort;
        var ips = Core.LanSearchServer.LocalIPv4().ToList();
        if (ips.Count == 0) return "本机暂无局域网 IP（未连接网络）";
        return "局域网访问地址：\n" + string.Join("    ", ips.Select(ip => $"http://{ip}:{port}/")) +
               $"\n本机：http://localhost:{port}/";
    }

    private void HotkeyBox_KeyDown(object? sender, KeyEventArgs e)
    {
        e.SuppressKeyPress = true;
        uint mod = 0;
        if (e.Control) mod |= Win32.MOD_CONTROL;
        if (e.Alt) mod |= Win32.MOD_ALT;
        if (e.Shift) mod |= Win32.MOD_SHIFT;

        if (e.KeyCode == Keys.ControlKey || e.KeyCode == Keys.ShiftKey ||
            e.KeyCode == Keys.Alt || e.KeyCode == Keys.Menu)
            return;

        _modifiers = mod;
        _vk = (uint)e.KeyCode;
        UpdateHotkeyText();
    }

    private void UpdateHotkeyText()
    {
        string text = "";
        if ((_modifiers & Win32.MOD_CONTROL) != 0) text += "Ctrl+";
        if ((_modifiers & Win32.MOD_ALT) != 0) text += "Alt+";
        if ((_modifiers & Win32.MOD_SHIFT) != 0) text += "Shift+";
        if ((_modifiers & Win32.MOD_WIN) != 0) text += "Win+";
        text += KeyName((Keys)_vk);
        _hotkeyBox.Text = text;
    }

    private static string KeyName(Keys key) => key.ToString();
}
