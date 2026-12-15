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

    public const int SM_XVIRTUALSCREEN = 76;
    public const int SM_YVIRTUALSCREEN = 77;
    public const int SM_CXVIRTUALSCREEN = 78;
    public const int SM_CYVIRTUALSCREEN = 79;

    public static Rectangle VirtualScreen => new Rectangle(
        GetSystemMetrics(SM_XVIRTUALSCREEN), GetSystemMetrics(SM_YVIRTUALSCREEN),
        GetSystemMetrics(SM_CXVIRTUALSCREEN), GetSystemMetrics(SM_CYVIRTUALSCREEN));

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