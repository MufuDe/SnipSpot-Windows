using System.Diagnostics;

namespace SnipSpot;

/// <summary>托盘常驻 + 分区菜单 + 全局热键</summary>
class TrayContext : ApplicationContext
{
    readonly NotifyIcon tray;
    readonly HotKeyWindow hotKeys;
    SettingsForm settings;
    ToolStripMenuItem miPinToggle;
    ToolStripMenuItem miGroup;
    ToolStripMenuItem miClear;
    ToolStripMenuItem miRecents;

    // 热键 id
    const int HK_Capture = 1;
    const int HK_CaptureCopy = 2;
    const int HK_Pin = 3;
    const int HK_Perspective = 4;
    const int HK_Scroll = 5;
    const int HK_LastRegion = 6;
    const int HK_PinToggle = 7;
    const int HK_PinGroup = 8;
    const int HK_Ocr = 9;
    const int HK_Record = 10;
    const int HK_QuickSave = 11;

    static TrayContext instance;

    /// <summary>设置窗改了「禁用快捷键」后，从外面叫它重注册</summary>
    public static void ApplyHotKeys()
    {
        try { instance?.RegisterHotKeys(); } catch (Exception) { }
    }

    public TrayContext()
    {
        instance = this;
        tray = new NotifyIcon
        {
            Icon = LoadIcon(),
            Text = "SnipSpot（F1 截屏 · F3 贴图）",
            Visible = true,
            ContextMenuStrip = BuildMenu()
        };
        tray.DoubleClick += (s, e) => StartCapture();

        RecordingForm.StatusSink = msg =>
        {
            try { tray.Text = msg.Length > 63 ? msg.Substring(0, 63) : msg; } catch (Exception) { }
        };

        hotKeys = new HotKeyWindow(OnHotKey);
        RegisterHotKeys();

        if (Config.Hints)
            Balloon("SnipSpot 已启动", "F1 截屏 · Ctrl+F1 截屏并复制 · F3 贴图 · 右键托盘看全部功能");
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

    // ---------- 菜单 ----------

    ContextMenuStrip BuildMenu()
    {
        var menu = new ContextMenuStrip();
        menu.Font = new Font("Microsoft YaHei UI", 9f);

        // 1. 截屏
        menu.Items.Add(Item("截屏", "F1", (s, e) => StartCapture()));
        menu.Items.Add(Item("截屏并自动复制", "Ctrl+F1", (s, e) => StartCapture(copy: true)));
        menu.Items.Add(Item("自定义截屏（框完直接另存为）", "Shift+F1", (s, e) => StartQuickSave()));
        menu.Items.Add(Item("捕获上次区域", "Alt+F1", (s, e) => CaptureLastRegion()));
        menu.Items.Add(new ToolStripSeparator());

        // 2. 滚动与校正
        menu.Items.Add(Item("滚动截屏…", "Ctrl+Shift+S", (s, e) => StartScroll()));
        menu.Items.Add(Item("四点透视校正…", "Ctrl+Shift+P", (s, e) => StartPerspective()));
        menu.Items.Add(Item("识别文字与二维码…", "Ctrl+Shift+T", (s, e) => StartOcr()));
        menu.Items.Add(new ToolStripSeparator());

        // 2.5 录制
        menu.Items.Add(Item("录制区域…", "Ctrl+Shift+R", (s, e) =>
        {
            RecordingForm.Recorder_Toast = msg => { if (Config.Hints) Balloon("SnipSpot", msg); };
            Recorder.StartRegion();
        }));
        menu.Items.Add(Item("录制整个屏幕", "", (s, e) => StartRecordFull()));
        var micItem = new ToolStripMenuItem("录制时录麦克风声音") { Checked = Config.RecordMic };
        micItem.Click += (s, e) =>
        {
            Config.RecordMic = !Config.RecordMic;
            micItem.Checked = Config.RecordMic;
            Config.Save();
            if (Config.Hints)
                Balloon("录制声音", Config.RecordMic ? "下次录制会带上麦克风（系统声音在下面单独一项）" : "已改成静音录制");
        };
        menu.Items.Add(micItem);
        var sysItem = new ToolStripMenuItem("录制时录系统声音（电脑里放的声音）") { Checked = Config.RecordSystem };
        sysItem.Click += (s, e) =>
        {
            Config.RecordSystem = !Config.RecordSystem;
            sysItem.Checked = Config.RecordSystem;
            Config.Save();
            if (Config.Hints)
                Balloon("录制声音", Config.RecordSystem ? "下次录制会带上系统声音（和麦克风一起混进同一条音轨）" : "已关闭系统声音");
        };
        menu.Items.Add(sysItem);

        var cdItem = new ToolStripMenuItem("录制前 3 秒倒计时") { Checked = Config.RecordCountdown };
        cdItem.Click += (s, e) =>
        {
            Config.RecordCountdown = !Config.RecordCountdown;
            cdItem.Checked = Config.RecordCountdown;
            Config.Save();
        };
        menu.Items.Add(cdItem);
        menu.Items.Add(Item("打开视频文件夹", "", (s, e) =>
        {
            try { Process.Start(new ProcessStartInfo("explorer.exe", "\"" + Recorder.VideosDir + "\"") { UseShellExecute = true }); }
            catch (Exception) { }
        }));
        menu.Items.Add(new ToolStripSeparator());

        // 3. 贴图
        menu.Items.Add(Item("贴图", "F3", (s, e) => PinClipboard()));
        miPinToggle = Item("隐藏所有贴图", "Shift+F3", (s, e) =>
        {
            PinForm.ToggleAll();
            RefreshDynamic();
        });
        menu.Items.Add(miPinToggle);
        miGroup = Item("切换到另一贴图组", "Ctrl+F3", (s, e) =>
        {
            PinForm.SwitchGroup();
            RefreshDynamic();
            if (Config.Hints) Balloon("贴图组", "现在是第 " + (PinForm.CurrentGroup + 1) + " 组");
        });
        menu.Items.Add(miGroup);

        miRecents = new ToolStripMenuItem("最近捕获");
        miRecents.DropDownOpening += (s, e) => FillRecents(miRecents);
        menu.Items.Add(miRecents);

        miClear = Item("清空截屏历史", "", (s, e) =>
        {
            int n = ClearHistory();
            Balloon("截屏历史", n > 0 ? "已清空 " + n + " 张" : "历史本来就是空的");
        });
        menu.Items.Add(miClear);
        menu.Items.Add(new ToolStripSeparator());

        // 4. 开关
        var delayMenu = new ToolStripMenuItem("延时捕获");
        foreach (var sec in new[] { 0, 3, 5, 10, 30 })
        {
            var it = new ToolStripMenuItem(sec == 0 ? "无" : sec + " 秒")
            {
                Checked = Config.CaptureDelay == sec
            };
            int value = sec;
            it.Click += (s, e) =>
            {
                Config.CaptureDelay = value;
                Config.Save();
                foreach (ToolStripItem other in delayMenu.DropDownItems)
                    if (other is ToolStripMenuItem m)
                        m.Checked = (m.Text == "无" ? 0 : int.TryParse(m.Text.Split(' ')[0], out var v) ? v : -1) == value;
                if (Config.Hints)
                    Balloon("延时捕获", value == 0 ? "已关闭延时" : "截屏前会等 " + value + " 秒");
            };
            delayMenu.DropDownItems.Add(it);
        }
        menu.Items.Add(delayMenu);

        var noHotkeyItem = new ToolStripMenuItem("禁用全局快捷键") { Checked = Config.DisableHotkeys };
        noHotkeyItem.Click += (s, e) =>
        {
            Config.DisableHotkeys = !Config.DisableHotkeys;
            Config.Save();
            RegisterHotKeys();
            if (Config.Hints)
                Balloon("快捷键", Config.DisableHotkeys ? "已全部停用，只能用托盘菜单" : "已恢复全部快捷键");
        };
        menu.Items.Add(noHotkeyItem);
        menu.Items.Add(Item("设置…", "", (s, e) => OpenSettings()));
        menu.Items.Add(new ToolStripSeparator());

        // 5. 其它
        menu.Items.Add(Item("打开历史文件夹", "", (s, e) =>
        {
            try { Process.Start(new ProcessStartInfo("explorer.exe", "\"" + Config.HistoryDir + "\"") { UseShellExecute = true }); }
            catch (Exception) { }
        }));
        menu.Items.Add(Item("关于 SnipSpot", "", (s, e) => MessageBox.Show(
            "SnipSpot for Windows 0.4.5\n\n截屏 / 标注 / 贴图 / 滚动截屏 / 四点透视校正 / 录屏\n作者：MufuDe\nhttps://github.com/MufuDe/SnipSpot",
            "关于 SnipSpot", MessageBoxButtons.OK, MessageBoxIcon.Information)));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(Item("退出", "", (s, e) => Quit()));

        menu.Opening += (s, e) => RefreshDynamic();
        return menu;
    }

    void RefreshDynamic()
    {
        if (miPinToggle != null)
            miPinToggle.Text = PinForm.All.Any(p => p.Visible) ? "隐藏所有贴图" : "显示所有贴图";
        if (miGroup != null)
            miGroup.Text = "切换到另一贴图组（现在第 " + (PinForm.CurrentGroup + 1) + " 组）";
        if (miClear != null)
        {
            var n = Config.HistoryCount();
            miClear.Text = n > 0 ? "清空截屏历史（" + n + " 张）" : "清空截屏历史";
        }
    }

    static ToolStripMenuItem Item(string text, string shortcut, EventHandler onClick)
    {
        var item = new ToolStripMenuItem(text);
        if (!string.IsNullOrEmpty(shortcut))
            item.ShortcutKeyDisplayString = shortcut;
        item.Click += onClick;
        return item;
    }

    // ---------- 最近捕获 ----------

    void FillRecents(ToolStripMenuItem parent)
    {
        parent.DropDownItems.Clear();

        var list = Config.RecentList(Math.Min(Config.HistoryMax, 12));
        if (list.Count == 0)
        {
            parent.DropDownItems.Add(new ToolStripMenuItem("（还没有捕获记录）") { Enabled = false });
        }
        else
        {
            foreach (var r in list)
            {
                var item = new ToolStripMenuItem();
                try
                {
                    using var src = new Bitmap(r.Path);
                    item.Text = "  " + src.Width + " × " + src.Height + "   " +
                                File.GetLastWriteTime(r.Path).ToString("MM-dd HH:mm");
                    item.Image = new Bitmap(src, 96, 64);
                }
                catch (Exception)
                {
                    item.Text = "  " + Path.GetFileName(r.Path);
                }
                var record = r;
                item.Click += (s, e) => Repin(record);
                parent.DropDownItems.Add(item);
            }
            parent.DropDownItems.Add(new ToolStripSeparator());
            parent.DropDownItems.Add(new ToolStripMenuItem("点条目 = 按原来的位置贴回屏幕") { Enabled = false });
        }
        parent.DropDownItems.Add(new ToolStripSeparator());
        parent.DropDownItems.Add(Item("打开历史文件夹", "", (s, e) =>
        {
            try { Process.Start(new ProcessStartInfo("explorer.exe", "\"" + Config.HistoryDir + "\"") { UseShellExecute = true }); }
            catch (Exception) { }
        }));
    }

    void Repin(RecentItem r)
    {
        try
        {
            var img = new Bitmap(r.Path);
            PinForm.Create(img, new Point(r.X, r.Y), r.Zoom);
        }
        catch (Exception ex)
        {
            Balloon("贴回失败", ex.Message);
        }
    }

    int ClearHistory()
    {
        int n = 0;
        try
        {
            foreach (var f in new DirectoryInfo(Config.HistoryDir).GetFiles("*.png"))
            {
                try { f.Delete(); n++; } catch (Exception) { }
            }
        }
        catch (Exception) { }
        Config.Recents.Clear();
        Config.Save();
        return n;
    }

    // ---------- 热键 ----------

    static readonly int[] AllHotKeys =
    {
        HK_Capture, HK_CaptureCopy, HK_LastRegion, HK_QuickSave, HK_Pin, HK_PinToggle,
        HK_PinGroup, HK_Perspective, HK_Scroll, HK_Ocr, HK_Record
    };

    /// <summary>自定义截屏：框完直接弹「另存为」，不进工具栏</summary>
    void StartQuickSave()
    {
        if (CaptureForm.Open.Count > 0) return;
        CaptureForm.PresetAbsolute = Rectangle.Empty;
        CaptureForm.OneShotCopy = false;
        CaptureForm.OneShotSave = true;
        CaptureForm.OnCommit = null;
        CaptureForm.BeginOnAllScreens();
    }

    void RegisterHotKeys()
    {
        // 先全部注销，再按当前开关重新注册（切换「禁用快捷键」用）
        foreach (var id in AllHotKeys)
        {
            try { hotKeys.Unregister(id); } catch (Exception) { }
        }
        if (Config.DisableHotkeys) return;

        var fails = new List<string>();
        if (!hotKeys.Register(HK_QuickSave, Native.MOD_SHIFT, Keys.F1)) fails.Add("Shift+F1");
        if (!hotKeys.Register(HK_Capture, 0, Keys.F1)) fails.Add("F1");
        if (!hotKeys.Register(HK_CaptureCopy, Native.MOD_CONTROL, Keys.F1)) fails.Add("Ctrl+F1");
        if (!hotKeys.Register(HK_LastRegion, Native.MOD_ALT, Keys.F1)) fails.Add("Alt+F1");
        if (!hotKeys.Register(HK_Pin, 0, Keys.F3)) fails.Add("F3");
        if (!hotKeys.Register(HK_PinToggle, Native.MOD_SHIFT, Keys.F3)) fails.Add("Shift+F3");
        if (!hotKeys.Register(HK_PinGroup, Native.MOD_CONTROL, Keys.F3)) fails.Add("Ctrl+F3");
        if (!hotKeys.Register(HK_Perspective, Native.MOD_CONTROL | Native.MOD_SHIFT, Keys.P)) fails.Add("Ctrl+Shift+P");
        if (!hotKeys.Register(HK_Scroll, Native.MOD_CONTROL | Native.MOD_SHIFT, Keys.S)) fails.Add("Ctrl+Shift+S");
        if (!hotKeys.Register(HK_Ocr, Native.MOD_CONTROL | Native.MOD_SHIFT, Keys.T)) fails.Add("Ctrl+Shift+T");
        if (!hotKeys.Register(HK_Record, Native.MOD_CONTROL | Native.MOD_SHIFT, Keys.R)) fails.Add("Ctrl+Shift+R");
        if (fails.Count > 0)
            Balloon("部分快捷键被占用", "注册失败：" + string.Join(" / ", fails) + "，可以继续用托盘菜单");
    }

    void OnHotKey(int id)
    {
        switch (id)
        {
            case HK_Capture: StartCapture(); break;
            case HK_CaptureCopy: StartCapture(copy: true); break;
            case HK_LastRegion: CaptureLastRegion(); break;
            case HK_QuickSave: StartQuickSave(); break;
            case HK_Pin: PinClipboard(); break;
            case HK_PinToggle: PinForm.ToggleAll(); RefreshDynamic(); break;
            case HK_PinGroup: PinForm.SwitchGroup(); RefreshDynamic(); break;
            case HK_Perspective: StartPerspective(); break;
            case HK_Scroll: StartScroll(); break;
            case HK_Ocr: StartOcr(); break;
            case HK_Record: ToggleRecord(); break;
        }
    }

    // ---------- 动作 ----------

    void StartCapture(bool copy = false)
    {
        if (CaptureForm.Open.Count > 0) return;
        CaptureForm.PresetAbsolute = Rectangle.Empty;
        CaptureForm.OnCommit = null;
        CaptureForm.OneShotCopy = copy;
        CaptureForm.Toast = msg => { if (Config.Hints) Balloon("SnipSpot", msg); };

        if (Config.CaptureDelay > 0 && !copy)
            new CountdownForm(Config.CaptureDelay, BeginCapture).Show();
        else
            BeginCapture();
    }

    void BeginCapture()
    {
        var f = new CaptureForm();
        f.Show();
        f.Activate();
        f.Focus();
    }

    void CaptureLastRegion()
    {
        if (CaptureForm.Open.Count > 0) return;
        if (Config.LastRegion.Width <= 0 || Config.LastRegion.Height <= 0)
        {
            Balloon("还没有上次区域", "先正常截一次（F1），下次就能用 Alt+F1 复用同样的框");
            return;
        }
        CaptureForm.PresetAbsolute = Config.LastRegion;
        CaptureForm.OnCommit = null;
        CaptureForm.OneShotCopy = false;
        CaptureForm.Toast = msg => { if (Config.Hints) Balloon("SnipSpot", msg); };

        if (Config.CaptureDelay > 0) new CountdownForm(Config.CaptureDelay, BeginCapture).Show();
        else BeginCapture();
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

    void ToggleRecord()
    {
        if (Recorder.IsRecording) { Recorder.Stop(); return; }
        RecordingForm.Recorder_Toast = msg => { if (Config.Hints) Balloon("SnipSpot", msg); };
        Recorder.StartRegion();
    }

    void StartRecordFull()
    {
        if (Recorder.IsRecording) { Recorder.Stop(); return; }
        RecordingForm.Recorder_Toast = msg => { if (Config.Hints) Balloon("SnipSpot", msg); };
        Recorder.StartFullScreen();
    }

    void StartOcr()
    {
        if (CaptureForm.Open.Count > 0) return;
        try { OcrTool.Start(); }
        catch (Exception ex) { Balloon("识别失败", ex.Message); }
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
        if (Config.Hints) Balloon("贴图", "第 " + (PinForm.CurrentGroup + 1) + " 组 · 右键可以关闭或保存");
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

    void Quit()
    {
        tray.Visible = false;
        for (int i = 1; i <= 8; i++) hotKeys.Unregister(i);
        ExitThread();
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