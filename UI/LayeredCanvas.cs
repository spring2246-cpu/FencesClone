using System.Drawing;
using System.Drawing.Imaging;
using System.Windows.Forms;
using FencesClone.Native;

namespace FencesClone.UI;

/// <summary>
/// 覆盖整个虚拟屏幕的分层透明窗口。所有围栏与图标都绘制在这张画布上。
/// 使用 CreateDIBSection 创建真正的 32 位带 Alpha 通道位图，避免
/// Bitmap.GetHbitmap() 丢失 Alpha 通道导致整屏变白的问题。
/// </summary>
public abstract class LayeredCanvas : NativeWindow
{
    private readonly IntPtr _screenDc;
    private readonly IntPtr _memDc;
    private Bitmap? _buffer;
    private Graphics? _graphics;
    private IntPtr _hBitmap;
    private IntPtr _oldBitmap;
    private bool _firstFrameLogged;

    protected int Width { get; }
    protected int Height { get; }

    /// <summary>画布原点相对于虚拟屏幕左上角的偏移。</summary>
    protected int OriginX { get; }
    protected int OriginY { get; }

    protected LayeredCanvas(Rectangle bounds, IntPtr parent)
    {
        OriginX = bounds.X;
        OriginY = bounds.Y;
        Width = bounds.Width;
        Height = bounds.Height;

        _screenDc = Win32.GetDC(IntPtr.Zero);
        _memDc = Win32.CreateCompatibleDC(_screenDc);

        var cp = new CreateParams
        {
            Caption = "",
            ClassStyle = 0x0008, // CS_DBLCLKS
            Style = unchecked((int)(Win32.WS_POPUP | Win32.WS_VISIBLE)),
            ExStyle = (int)(Win32.WS_EX_LAYERED | Win32.WS_EX_TOOLWINDOW | Win32.WS_EX_NOACTIVATE),
            Parent = parent,
            X = bounds.X,
            Y = bounds.Y,
            Width = bounds.Width,
            Height = bounds.Height,
        };
        CreateHandle(cp);

        AllocateBuffer();
    }

    private void AllocateBuffer()
    {
        // 关键：用 DIB Section 创建 32bpp 位图，保留每像素 Alpha。
        var bmi = new BITMAPINFO
        {
            bmiHeader = new BITMAPINFOHEADER
            {
                biSize = (uint)System.Runtime.InteropServices.Marshal.SizeOf<BITMAPINFOHEADER>(),
                biWidth = Width,
                biHeight = -Height, // 负值 = 自顶向下，与 GDI+ 扫描线顺序一致
                biPlanes = 1,
                biBitCount = 32,
                biCompression = 0, // BI_RGB
            },
        };

        IntPtr pixels;
        _hBitmap = Win32.CreateDIBSection(_memDc, ref bmi, 0, out pixels, IntPtr.Zero, 0);
        if (_hBitmap == IntPtr.Zero)
            Diag.Write("CreateDIBSection 失败, err=" + Win32.GetLastError());

        _oldBitmap = Win32.SelectObject(_memDc, _hBitmap);

        int stride = Width * 4;
        _buffer?.Dispose();
        _graphics?.Dispose();
        _buffer = new Bitmap(Width, Height, stride, PixelFormat.Format32bppPArgb, pixels);
        _graphics = Graphics.FromImage(_buffer);
        _graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        // 分层透明窗口上 ClearType 的子像素渲染会产生彩边/重影，改用灰度抗锯齿。
        _graphics.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
    }

    /// <summary>把屏幕坐标转换为画布坐标。</summary>
    public Point ScreenToCanvas(Point screen) => new(screen.X - OriginX, screen.Y - OriginY);

    /// <summary>请求重绘；实际绘制在下一次 Tick 进行。</summary>
    public void Render()
    {
        if (_graphics is null || _buffer is null) return;

        // 每帧清空为全透明，避免上一帧残留。
        _graphics.Clear(Color.Transparent);

        try
        {
            OnDraw(_graphics);
        }
        catch (Exception ex)
        {
            Diag.Write("OnDraw 异常: " + ex.Message);
        }

        var blend = new BLENDFUNCTION
        {
            BlendOp = Win32.AC_SRC_OVER,
            BlendFlags = 0,
            SourceConstantAlpha = 255,
            AlphaFormat = Win32.AC_SRC_ALPHA,
        };
        var ptDst = new POINT(OriginX, OriginY);
        var ptSrc = new POINT(0, 0);
        var size = new SIZE(Width, Height);
        bool ok = Win32.UpdateLayeredWindow(Handle, _screenDc, ref ptDst, ref size,
            _memDc, ref ptSrc, 0, ref blend, Win32.ULW_ALPHA);
        if (!_firstFrameLogged)
        {
            _firstFrameLogged = true;
            Diag.Write($"首帧: ok={ok}, hwnd={Handle}, size={Width}x{Height}, pos=({OriginX},{OriginY}), hbmp={_hBitmap}, err={Win32.GetLastError()}");
        }
        if (!ok)
            Diag.Write($"UpdateLayeredWindow 失败, err={Win32.GetLastError()}");
    }

    /// <summary>子类实现具体绘制逻辑（GDI+）。</summary>
    protected abstract void OnDraw(Graphics g);

    private const int WM_DESTROY = 0x0002;

    /// <summary>销毁窗口句柄并同步释放 GDI 资源。</summary>
    public void CloseAndRelease() => Win32.DestroyWindow(Handle);

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == Win32.WM_ERASEBKGND)
        {
            m.Result = IntPtr.Zero;
            return;
        }
        if (m.Msg == WM_DESTROY)
        {
            ReleaseResources();
        }
        base.WndProc(ref m);
    }

    private void ReleaseResources()
    {
        if (_hBitmap != IntPtr.Zero)
        {
            Win32.SelectObject(_memDc, _oldBitmap);
            Win32.DeleteObject(_hBitmap);
            _hBitmap = IntPtr.Zero;
        }
        if (_memDc != IntPtr.Zero) Win32.DeleteDC(_memDc);
        if (_screenDc != IntPtr.Zero) Win32.ReleaseDC(IntPtr.Zero, _screenDc);
        _graphics?.Dispose();
        _buffer?.Dispose();
    }
}
