using System.Diagnostics;

namespace SnipSpot;

/// <summary>托盘常驻 + 菜单 + 全局热键</summary>
class TrayContext : ApplicationContext
{
    readonly NotifyIcon tray;
    readonly HotKeyWindow hotKeys;
    SettingsForm settings;
    ToolStripMenuItem miPinToggle;

    // 热键 id
    const int HK_Capture = 1;
    const int HK_CaptureCopy = 2;
    const int HK_Pin = 3;
    const int HK_Perspective = 4;
    const int HK_Scroll = 5;

    public TrayContext()
    {
        tray = new NotifyIcon
        {
            Icon = LoadIcon(),
            Text = "SnipSpot（F1 截屏 · F3 贴图）",
            Visible = true,
            ContextMenuStrip = BuildMenu()
        };
        tray.DoubleClick += (s, e) => StartCapture();

        hotKeys = new HotKeyWindow(OnHotKey);
        RegisterHotKeys();

        if (Config.Hints)
            Balloon("SnipSpot 已启动", "F1 截屏 · Ctrl+F1 截屏并复制 · F3 贴图 · 右键托盘菜单");
    }

    static Icon LoadIcon()
    {
        try
        {
            var exe = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(exe))
            {
                var ico = Icon.ExtractAssociatedIcon(exe);
                if (ico != null) return ico;
            }
        }
        catch (Exception) { }
        return SystemIcons.Application;
    }

    ContextMenuStrip BuildMenu()
    {
        var menu = new ContextMenuStrip();
        menu.Font = new Font("Microsoft YaHei UI", 9f);

        menu.Items.Add(Item("截屏", "F1", (s, e) => StartCapture()));
        menu.Items.Add(Item("截屏并自动复制", "Ctrl+F1", (s, e) => StartCapture(copy: true)));
        menu.Items.Add(Item("滚动截屏…", "Ctrl+Shift+S", (s, e) => StartScroll()));
        menu.Items.Add(Item("四点透视校正…", "Ctrl+Shift+P", (s, e) => StartPerspective()));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(Item("贴图", "F3", (s, e) => PinClipboard()));
        miPinToggle = Item("隐藏所有贴图", "", (s, e) =>
        {
            PinForm.ToggleAll();
            miPinToggle.Text = PinForm.All.Any(p => p.Visible) ? "隐藏所有贴图" : "显示所有贴图";
        });
        menu.Items.Add(miPinToggle);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(Item("设置…", "", (s, e) => OpenSettings()));
        menu.Items.Add(Item("打开历史文件夹", "", (s, e) =>
        {
            try { Process.Start(new ProcessStartInfo("explorer.exe", "\"" + Config.HistoryDir + "\"") { UseShellExecute = true }); }
            catch (Exception) { }
        }));
        menu.Items.Add(Item("关于 SnipSpot", "", (s, e) => MessageBox.Show(
            "SnipSpot for Windows 0.2.0\n\n截图 / 标注 / 贴图 / 四点透视校正\n作者：MufuDe\nhttps://github.com/MufuDe/SnipSpot",
            "关于 SnipSpot", MessageBoxButtons.OK, MessageBoxIcon.Information)));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(Item("退出", "", (s, e) =>
        {
            tray.Visible = false;
            hotKeys.Unregister(HK_Capture);
            hotKeys.Unregister(HK_CaptureCopy);
            hotKeys.Unregister(HK_Pin);
            hotKeys.Unregister(HK_Perspective);
            hotKeys.Unregister(HK_Scroll);
            ExitThread();
        }));
        return menu;
    }

    static ToolStripMenuItem Item(string text, string shortcut, EventHandler onClick)
    {
        var item = new ToolStripMenuItem(text);
        if (!string.IsNullOrEmpty(shortcut))
            item.ShortcutKeyDisplayString = shortcut;
        item.Click += onClick;
        return item;
    }

    void RegisterHotKeys()
    {
        var fails = new List<string>();
        if (!hotKeys.Register(HK_Capture, 0, Keys.F1)) fails.Add("F1");
        if (!hotKeys.Register(HK_CaptureCopy, Native.MOD_CONTROL, Keys.F1)) fails.Add("Ctrl+F1");
        if (!hotKeys.Register(HK_Pin, 0, Keys.F3)) fails.Add("F3");
        if (!hotKeys.Register(HK_Perspective, Native.MOD_CONTROL | Native.MOD_SHIFT, Keys.P)) fails.Add("Ctrl+Shift+P");
        if (!hotKeys.Register(HK_Scroll, Native.MOD_CONTROL | Native.MOD_SHIFT, Keys.S)) fails.Add("Ctrl+Shift+S");
        if (fails.Count > 0)
            Balloon("部分快捷键被占用", "注册失败：" + string.Join(" / ", fails) + "，可以继续用托盘菜单");
    }

    void OnHotKey(int id)
    {
        switch (id)
        {
            case HK_Capture: StartCapture(); break;
            case HK_CaptureCopy: StartCapture(copy: true); break;
            case HK_Pin: PinClipboard(); break;
            case HK_Perspective: StartPerspective(); break;
            case HK_Scroll: StartScroll(); break;
        }
    }

    // ---------- 动作 ----------

    void StartCapture(bool copy = false)
    {
        if (CaptureForm.Open.Count > 0) return;
        CaptureForm.OneShotCopy = copy;
        CaptureForm.Toast = (msg) => { if (Config.Hints) Balloon("SnipSpot", msg); };
        var forms = new List<CaptureForm>();
        foreach (var sc in Screen.AllScreens)
        {
            var f = new CaptureForm(sc);
            f.Show();
            forms.Add(f);
        }
        var cursor = Cursor.Position;
        var target = forms.FirstOrDefault(f => f.Bounds.Contains(cursor)) ?? forms.FirstOrDefault();
        target?.Activate();
        target?.Focus();
    }

    void StartScroll()
    {
        if (ScrollForm.Open.Count > 0) return;
        ScrollForm.Toast = msg => { if (Config.Hints) Balloon("滚动截屏", msg); };
        var f = new ScrollForm();
        f.Show();
        f.Activate();
        f.Focus();
    }

    void StartPerspective()
    {
        if (PerspectiveForm.Open.Count > 0) return;
        var f = new PerspectiveForm();
        f.Show();
        f.Activate();
        f.Focus();
    }

    void PinClipboard()
    {
        var bmp = Native.GetClipboardImage();
        if (bmp == null)
        {
            Balloon("剪贴板里没有图片", "先截一张（F1）或复制一张图，再按 F3");
            return;
        }
        var cursor = Cursor.Position;
        PinForm.Create(bmp, new Point(cursor.X - bmp.Width / 2, cursor.Y - bmp.Height / 2));
    }

    void OpenSettings()
    {
        if (settings == null || settings.IsDisposed) settings = new SettingsForm();
        settings.Show();
        settings.Activate();
    }

    void Balloon(string title, string text)
    {
        try
        {
            tray.BalloonTipTitle = title;
            tray.BalloonTipText = text;
            tray.ShowBalloonTip(2500);
        }
        catch (Exception) { }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            tray.Visible = false;
            tray.Dispose();
        }
        base.Dispose(disposing);
    }
}