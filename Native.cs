using System.Runtime.InteropServices;
using System.Text;

namespace SnipSpot;

/// <summary>Win32 互操作：全局热键、剪贴板、窗口样式</summary>
static class Native
{
    public const int WM_HOTKEY = 0x0312;
    public const int MOD_ALT = 0x0001;
    public const int MOD_CONTROL = 0x0002;
    public const int MOD_SHIFT = 0x0004;
    public const int MOD_WIN = 0x0008;

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool RegisterHotKey(IntPtr hWnd, int id, int fsModifiers, int vk);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    [DllImport("user32.dll")]
    public static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    public static extern int GetSystemMetrics(int index);

    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
    static extern int SetWindowTheme(IntPtr hWnd, string subApp, string subIdList);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, string lParam);

    public const int EM_SETCUEBANNER = 0x1501;

    /// <summary>给输入框挂灰色占位提示（就是资源管理器搜索框那种）</summary>
    public static void SetCue(IntPtr h, string text)
    {
        if (h == IntPtr.Zero) return;
        try { SendMessage(h, EM_SETCUEBANNER, (IntPtr)1, text); } catch (Exception) { }
    }

    /// <summary>让列表的滚动条/组头走系统深色主题（Win10 1809+ 有效；老系统设了也只是没效果）</summary>
    public static void DarkenWindow(IntPtr h)
    {
        if (h == IntPtr.Zero) return;
        try { SetWindowTheme(h, "DarkMode_Explorer", null); } catch (Exception) { }
    }

    public const int SM_XVIRTUALSCREEN = 76;
    public const int SM_YVIRTUALSCREEN = 77;
    public const int SM_CXVIRTUALSCREEN = 78;
    public const int SM_CYVIRTUALSCREEN = 79;

    public static Rectangle VirtualScreen => new Rectangle(
        GetSystemMetrics(SM_XVIRTUALSCREEN), GetSystemMetrics(SM_YVIRTUALSCREEN),
        GetSystemMetrics(SM_CXVIRTUALSCREEN), GetSystemMetrics(SM_CYVIRTUALSCREEN));


    // ---------- 分层窗口（贴图阴影要用真正的逐像素透明） ----------

    const int ULW_ALPHA = 0x00000002;
    const byte AC_SRC_OVER = 0x00;
    const byte AC_SRC_ALPHA = 0x01;

    [StructLayout(LayoutKind.Sequential)]
    struct POINT { public int X, Y; public POINT(int x, int y) { X = x; Y = y; } }

    [StructLayout(LayoutKind.Sequential)]
    struct SIZE { public int CX, CY; public SIZE(int w, int h) { CX = w; CY = h; } }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    struct BLENDFUNCTION { public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat; }

    [DllImport("user32.dll", SetLastError = true)]
    static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst, ref POINT pptDst, ref SIZE psize,
                                           IntPtr hdcSrc, ref POINT pptSrc, int crKey,
                                           ref BLENDFUNCTION pblend, int dwFlags);

    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr hWnd);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr hDC);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr hdc);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr hdc, IntPtr hObj);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr hObj);

    /// <summary>用带 alpha 的位图刷新分层窗口（窗口左上角落在 at）</summary>
    public static void UpdateLayered(IntPtr hwnd, Bitmap bmp, Point at)
    {
        if (hwnd == IntPtr.Zero || bmp == null) return;
        IntPtr screenDc = GetDC(IntPtr.Zero);
        IntPtr memDc = CreateCompatibleDC(screenDc);
        IntPtr hBitmap = IntPtr.Zero;
        IntPtr oldBitmap = IntPtr.Zero;
        try
        {
            hBitmap = bmp.GetHbitmap(Color.FromArgb(0));
            oldBitmap = SelectObject(memDc, hBitmap);

            var size = new SIZE(bmp.Width, bmp.Height);
            var src = new POINT(0, 0);
            var dst = new POINT(at.X, at.Y);
            var blend = new BLENDFUNCTION
            {
                BlendOp = AC_SRC_OVER,
                BlendFlags = 0,
                SourceConstantAlpha = 255,
                AlphaFormat = AC_SRC_ALPHA
            };
            UpdateLayeredWindow(hwnd, screenDc, ref dst, ref size, memDc, ref src, 0, ref blend, ULW_ALPHA);
        }
        catch (Exception) { }
        finally
        {
            if (hBitmap != IntPtr.Zero)
            {
                SelectObject(memDc, oldBitmap);
                DeleteObject(hBitmap);
            }
            DeleteDC(memDc);
            ReleaseDC(IntPtr.Zero, screenDc);
        }
    }


    // ---------- 找鼠标下面的那个窗口 ----------

    [StructLayout(LayoutKind.Sequential)]
    struct RECT { public int Left, Top, Right, Bottom; }

    delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll")] static extern bool EnumWindows(EnumWindowsProc cb, IntPtr lParam);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hWnd);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr hWnd);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hWnd, out RECT r);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr hWnd, int attr, out RECT r, int size);

    const int DWMWA_EXTENDED_FRAME_BOUNDS = 9;
    const int DWMWA_CLOAKED = 14;

    static Rectangle RealRect(IntPtr hWnd)
    {
        var r = new RECT();
        // 优先用 DWM 的可见边框，避开 Win10 那圈看不见的 7px 阴影
        if (DwmGetWindowAttribute(hWnd, DWMWA_EXTENDED_FRAME_BOUNDS, out r, Marshal.SizeOf<RECT>()) != 0)
        {
            if (!GetWindowRect(hWnd, out r)) return Rectangle.Empty;
        }
        return Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom);
    }

    /// <summary>鼠标位置下最上层的普通窗口矩形（屏幕坐标）；找不到返回 Empty</summary>
    public static Rectangle WindowRectAt(Point pt)
    {
        var found = Rectangle.Empty;
        long myPid = Environment.ProcessId;
        try
        {
            EnumWindows((h, l) =>
            {
                if (!IsWindowVisible(h) || IsIconic(h)) return true;
                GetWindowThreadProcessId(h, out var pid);
                if (pid == (uint)myPid) return true;

                int cloaked = 0;
                if (DwmGetWindowAttribute(h, DWMWA_CLOAKED, out var c, sizeof(int)) == 0)
                {
                    cloaked = c.Left;
                    if (cloaked != 0) return true;
                }

                var r = RealRect(h);
                if (r.Width < 40 || r.Height < 40) return true;
                if (!r.Contains(pt)) return true;

                found = r;
                return false;   // EnumWindows 按 z 序从上到下，第一个命中就是最上层
            }, IntPtr.Zero);
        }
        catch (Exception) { }
        return found;
    }

    /// <summary>剪贴板偶尔被别的程序占着，重试几次</summary>
    public static bool SetClipboardImage(Bitmap bmp)
    {
        for (int i = 0; i < 6; i++)
        {
            try
            {
                Clipboard.SetImage(bmp);
                return true;
            }
            catch (Exception)
            {
                Thread.Sleep(60);
            }
        }
        return false;
    }

    public static Bitmap GetClipboardImage()
    {
        try
        {
            if (Clipboard.ContainsImage())
            {
                var img = Clipboard.GetImage();
                if (img != null) return new Bitmap(img);
            }
        }
        catch (Exception) { }
        return null;
    }
}

/// <summary>只用来收 WM_HOTKEY 的隐藏窗口</summary>
class HotKeyWindow : NativeWindow
{
    readonly Action<int> _onHotKey;

    public HotKeyWindow(Action<int> onHotKey)
    {
        _onHotKey = onHotKey;
        CreateHandle(new CreateParams());
    }

    public bool Register(int id, int modifiers, Keys key)
    {
        return Native.RegisterHotKey(Handle, id, modifiers, (int)key);
    }

    public void Unregister(int id) => Native.UnregisterHotKey(Handle, id);

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == Native.WM_HOTKEY)
        {
            _onHotKey(m.WParam.ToInt32());
            return;
        }
        base.WndProc(ref m);
    }
}