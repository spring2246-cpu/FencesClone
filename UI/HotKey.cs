using System.Windows.Forms;
using FencesClone.Native;

namespace FencesClone.UI;

/// <summary>注册全局热键（Peek 用），把 WM_HOTKEY 转发为回调，支持运行时改键。</summary>
public sealed class HotKey : NativeWindow, IDisposable
{
    private readonly int _hotKeyId;
    private uint _modifiers;
    private uint _vk;
    public event Action? Triggered;

    public HotKey(uint modifiers, uint virtualKey, int id = 0x0001)
    {
        _hotKeyId = id;
        var cp = new CreateParams
        {
            Caption = "",
            Style = 0,
            ExStyle = (int)(Win32.WS_EX_TOOLWINDOW | Win32.WS_EX_NOACTIVATE),
        };
        CreateHandle(cp);
        _modifiers = modifiers;
        _vk = virtualKey;
        Register();
    }

    private void Register()
    {
        Win32.UnregisterHotKey(Handle, _hotKeyId);
        Win32.RegisterHotKey(Handle, _hotKeyId, _modifiers | Win32.MOD_NOREPEAT, _vk);
    }

    /// <summary>运行时更换热键组合。</summary>
    public void Change(uint modifiers, uint virtualKey)
    {
        _modifiers = modifiers;
        _vk = virtualKey;
        Register();
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == Win32.WM_HOTKEY && m.WParam.ToInt32() == _hotKeyId)
            Triggered?.Invoke();
        base.WndProc(ref m);
    }

    public void Dispose()
    {
        Win32.UnregisterHotKey(Handle, _hotKeyId);
        DestroyHandle();
    }
}
