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
    ToolStripMenuItem miPruneInfo;
    System.Windows.Forms.Timer autoPruneTimer;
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

        // 定时自动清理：启动先按规则跑一次（间隔没到会跳过），之后每 10 分钟醒一次
        try { Config.AutoPruneTick(); } catch (Exception) { }
        autoPruneTimer = new System.Windows.Forms.Timer { Interval = 600000 };
        autoPruneTimer.Tick += (s, e) =>
        {
            try { Config.AutoPruneTick(); RefreshDynamic(); } catch (Exception) { }
        };
        autoPruneTimer.Start();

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

    /// <summary>菜单条目清单：设置窗按这个渲染勾选列表。
    /// hasHotkey = true 的条目带全局快捷键，永远显示、不可关（关掉用户会以为是 bug）。</summary>
    public static readonly (string section, string id, string title, bool hasHotkey)[] Catalog =
    {
        ("截屏", "shot", "截屏", true),
        ("截屏", "autocopy", "截屏并自动复制", true),
        ("截屏", "quicksave", "自定义截屏（框完直接另存为）", true),
        ("截屏", "lastregion", "捕获上次区域", true),

        ("滚动与校正", "scroll", "滚动截屏…", true),
        ("滚动与校正", "quad", "四点透视校正…", true),
        ("滚动与校正", "ocr", "识别文字与二维码…", true),

        ("录制", "recordregion", "录制区域…", true),
        ("录制", "recordscreen", "录制整个屏幕", false),
        ("录制", "recordmic", "录制时录麦克风声音", false),
        ("录制", "recordsystem", "录制时录系统声音（电脑里放的声音）", false),
        ("录制", "recordcountdown", "录制前 3 秒倒计时", false),
        ("录制", "openvideo", "打开视频文件夹", false),

        ("贴图", "pin", "贴图", true),
        ("贴图", "pintoggle", "隐藏 / 显示所有贴图", true),
        ("贴图", "pingroup", "切换到另一贴图组", true),
        ("贴图", "recents", "最近捕获", false),
        ("贴图", "clearhistory", "清空截屏历史", false),

        ("开关", "delay", "延时捕获", false),
        ("开关", "nohotkeys", "禁用全局快捷键", false),
        ("开关", "settings", "设置…", true),
        ("开关", "menucfg", "菜单显示…", false),

        ("其它", "histpanel", "截屏历史面板…", false),
        ("其它", "histfolder", "打开历史文件夹", false),
        ("其它", "about", "关于 SnipSpot", false)
    };

    static bool IsFixed(string id)
    {
        foreach (var c in Catalog) if (c.id == id) return c.hasHotkey;
        return false;
    }

    ContextMenuStrip BuildMenu()
    {
        var menu = new ContextMenuStrip();
        menu.Font = new Font("Microsoft YaHei UI", 9f);
        // 每次弹出前按当前配置重建：改了「菜单显示」马上生效
        menu.Opening += (s, e) =>
        {
            while (menu.Items.Count > 0)
            {
                var old = menu.Items[0];
                menu.Items.RemoveAt(0);
                old.Dispose();
            }
            FillMenu(menu);
            RefreshDynamic();
        };
        return menu;
    }

    void FillMenu(ContextMenuStrip menu)
    {
        string lastSection = null;

        void Add(string id, string section, ToolStripItem item, bool forceShow = false)
        {
            if (!forceShow && !IsFixed(id) && Config.IsMenuHidden(id)) return;
            if (lastSection != null && lastSection != section) menu.Items.Add(new ToolStripSeparator());
            lastSection = section;
            menu.Items.Add(item);
        }

        // 1. 截屏
        Add("shot", "截屏", Item("截屏", "F1", (s, e) => StartCapture()));
        Add("autocopy", "截屏", Item("截屏并自动复制", "Ctrl+F1", (s, e) => StartCapture(copy: true)));
        Add("quicksave", "截屏", Item("自定义截屏（框完直接另存为）", "Shift+F1", (s, e) => StartQuickSave()));
        Add("lastregion", "截屏", Item("捕获上次区域", "Alt+F1", (s, e) => CaptureLastRegion()));

        // 2. 截屏增强：OCR 单独拎出来，别藏在「滚动与校正」里找不到
        Add("ocr", "截屏", Item("识别文字 / 二维码（OCR）…", "Ctrl+Shift+T", (s, e) => StartOcr()));
        Add("scroll", "滚动与校正", Item("滚动截屏…", "Ctrl+Shift+S", (s, e) => StartScroll()));
        Add("quad", "滚动与校正", Item("四点透视校正…", "Ctrl+Shift+P", (s, e) => StartPerspective()));

        // 3. 录制
        Add("recordregion", "录制", Item("录制区域…", "Ctrl+Shift+R", (s, e) =>
        {
            RecordingForm.Recorder_Toast = msg => { if (Config.Hints) Balloon("SnipSpot", msg); };
            Recorder.StartRegion();
        }));
        Add("recordscreen", "录制", Item("录制整个屏幕", "", (s, e) => StartRecordFull()));

        var micItem = new ToolStripMenuItem("录制时录麦克风声音") { Checked = Config.RecordMic };
        micItem.Click += (s, e) =>
        {
            Config.RecordMic = !Config.RecordMic;
            micItem.Checked = Config.RecordMic;
            Config.Save();
            if (Config.Hints)
                Balloon("录制声音", Config.RecordMic ? "下次录制会带上麦克风（系统声音在下面单独一项）" : "已改成静音录制");
        };
        Add("recordmic", "录制", micItem);

        var sysItem = new ToolStripMenuItem("录制时录系统声音（电脑里放的声音）") { Checked = Config.RecordSystem };
        sysItem.Click += (s, e) =>
        {
            Config.RecordSystem = !Config.RecordSystem;
            sysItem.Checked = Config.RecordSystem;
            Config.Save();
            if (Config.Hints)
                Balloon("录制声音", Config.RecordSystem ? "下次录制会带上系统声音（和麦克风一起混进同一条音轨）" : "已关闭系统声音");
        };
        Add("recordsystem", "录制", sysItem);

        var cdItem = new ToolStripMenuItem("录制前 3 秒倒计时") { Checked = Config.RecordCountdown };
        cdItem.Click += (s, e) =>
        {
            Config.RecordCountdown = !Config.RecordCountdown;
            cdItem.Checked = Config.RecordCountdown;
            Config.Save();
        };
        Add("recordcountdown", "录制", cdItem);

        Add("openvideo", "录制", Item("打开视频文件夹", "", (s, e) =>
        {
            try { Process.Start(new ProcessStartInfo("explorer.exe", "\"" + Recorder.VideosDir + "\"") { UseShellExecute = true }); }
            catch (Exception) { }
        }));

        // 4. 贴图
        Add("pin", "贴图", Item("贴图", "F3", (s, e) => PinClipboard()));
        miPinToggle = Item("隐藏所有贴图", "Shift+F3", (s, e) =>
        {
            PinForm.ToggleAll();
            RefreshDynamic();
        });
        Add("pintoggle", "贴图", miPinToggle);
        miGroup = new ToolStripMenuItem("贴图组");
        miGroup.DropDownOpening += (s, e) => FillPinGroups(miGroup);
        Add("pingroup", "贴图", miGroup);

        PinForm.GroupsChanged += () => { try { RefreshDynamic(); } catch (Exception) { } };
        PinForm.Notify = msg => { if (Config.Hints) Balloon("贴图", msg); };

        miRecents = new ToolStripMenuItem("最近捕获");
        miRecents.DropDownOpening += (s, e) => FillRecents(miRecents);
        Add("recents", "贴图", miRecents);

        miClear = Item("清空截屏历史", "", (s, e) =>
        {
            int n = ClearHistory();
            Balloon("截屏历史", n > 0 ? "已清空 " + n + " 张" : "历史本来就是空的");
        });
        Add("clearhistory", "贴图", miClear);
        Add("historybysize", "贴图", Item("按大小排，看看谁最占地方", "", (s, e) =>
        {
            ShowHistoryPanel();
            historyForm?.SetSort(2);
        }));
        Add("prunenow", "贴图", Item("现在清理一次…", "", (s, e) =>
        {
            var plan = Config.PrunePlan(out var bytes);
            if (plan.Count == 0)
            {
                Balloon("截屏历史", Config.PruneSummary() + "（现在没有要清理的）");
                return;
            }
            var msg = "按当前清理规则会删 " + plan.Count + " 张 · " + KBText(bytes) + "。\n\n" +
                      (Config.ProtectTagged ? "带标签的图已跳过。" : "注意：没开带标签保护，带标签的也可能被删。") +
                      "\n删掉不可恢复，要执行吗？";
            if (MessageBox.Show(msg, "历史清理规则", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) != DialogResult.OK) return;
            int n = Config.RunAutoPrune();
            Balloon("截屏历史", "删了 " + n + " 张 · " + KBText(bytes));
            RefreshDynamic();
        }));
        miPruneInfo = new ToolStripMenuItem("") { Enabled = false };
        Add("pruneinfo", "贴图", miPruneInfo);

        // 5. 开关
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
        Add("delay", "开关", delayMenu);

        var noHotkeyItem = new ToolStripMenuItem("禁用全局快捷键") { Checked = Config.DisableHotkeys };
        noHotkeyItem.Click += (s, e) =>
        {
            Config.DisableHotkeys = !Config.DisableHotkeys;
            Config.Save();
            RegisterHotKeys();
            if (Config.Hints)
                Balloon("快捷键", Config.DisableHotkeys ? "已全部停用，只能用托盘菜单" : "已恢复全部快捷键");
        };
        Add("nohotkeys", "开关", noHotkeyItem);

        Add("settings", "开关", Item("设置…", "", (s, e) => OpenSettings()), true);
        Add("menucfg", "开关", Item("菜单显示…", "", (s, e) => OpenMenuSettings()));

        // 6. 其它
        Add("histpanel", "其它", Item("截屏历史面板…", "", (s, e) => ShowHistoryPanel()));
        Add("histfolder", "其它", Item("打开历史文件夹", "", (s, e) =>
        {
            try { Process.Start(new ProcessStartInfo("explorer.exe", "\"" + Config.HistoryDir + "\"") { UseShellExecute = true }); }
            catch (Exception) { }
        }));
        Add("diag", "其它", Item("自检 / 诊断…", "", (s, e) =>
        {
            try { Diagnostic.Run(); }
            catch (Exception ex) { CrashLog.Report("打开自检", ex, true); }
        }));
        Add("about", "其它", Item("关于 SnipSpot", "", (s, e) => MessageBox.Show(
            "SnipSpot for Windows 0.13.56\n\n截屏 / 标注 / 贴图 / 滚动截屏 / 四点透视校正 / 录屏 / 视频编辑\n作者：MufuDe\nhttps://github.com/MufuDe/SnipSpot",
            "关于 SnipSpot", MessageBoxButtons.OK, MessageBoxIcon.Information)));
        Add("quit", "其它", Item("退出", "", (s, e) => Quit()), true);
    }

    void RefreshDynamic()
    {
        if (miPinToggle != null)
            miPinToggle.Text = PinForm.All.Any(p => p.Visible) ? "隐藏所有贴图" : "显示所有贴图";
        if (miGroup != null)
            miGroup.Text = "贴图组（第 " + (PinForm.CurrentGroup + 1) + " 组 · "
                           + PinForm.CountIn(PinForm.CurrentGroup) + " 张）";
        if (miClear != null)
        {
            var n = Config.HistoryCount();
            miClear.Text = n > 0 ? "清空截屏历史（" + n + " 张）" : "清空截屏历史";
        }
        if (miPruneInfo != null) miPruneInfo.Text = Config.PruneSummary();
    }

    static string KBText(long bytes)
    {
        if (bytes < 1024) return bytes + " B";
        if (bytes < 1024 * 1024) return (bytes / 1024.0).ToString("0.#") + " KB";
        return (bytes / 1024.0 / 1024.0).ToString("0.#") + " MB";
    }

    static ToolStripMenuItem Item(string text, string shortcut, EventHandler onClick)
    {
        var item = new ToolStripMenuItem(text);
        if (!string.IsNullOrEmpty(shortcut))
            item.ShortcutKeyDisplayString = shortcut;
        item.Click += onClick;
        return item;
    }

    /// <summary>贴图组子菜单：两组各多少张、当前是哪组（勾选），点一条直接切过去</summary>
    void FillPinGroups(ToolStripMenuItem parent)
    {
        parent.DropDownItems.Clear();
        for (int g = 0; g < 2; g++)
        {
            int group = g;
            int n = PinForm.CountIn(g);
            var item = new ToolStripMenuItem("第 " + (g + 1) + " 组 · " + n + " 张" + (g == PinForm.CurrentGroup ? "（当前）" : ""))
            {
                Checked = g == PinForm.CurrentGroup,
                CheckOnClick = false,
                Enabled = n > 0 || g == PinForm.CurrentGroup
            };
            item.Click += (s, e) =>
            {
                PinForm.SwitchTo(group);
                RefreshDynamic();
            };
            parent.DropDownItems.Add(item);
        }
        parent.DropDownItems.Add(new ToolStripSeparator());
        parent.DropDownItems.Add(Item("切换到另一组", "Ctrl+F3", (s, e) =>
        {
            PinForm.SwitchGroup();
            RefreshDynamic();
            if (Config.Hints) Balloon("贴图组", "现在是第 " + (PinForm.CurrentGroup + 1) + " 组 · "
                                               + PinForm.CountIn(PinForm.CurrentGroup) + " 张");
        }));
        parent.DropDownItems.Add(new ToolStripMenuItem("在贴图上右键 → 移到另一组") { Enabled = false });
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
                    // 标注过的加个记号：缩略图小，改没改过看不出来
                    item.Text = "  " + (r.Edited ? "✎ " : "") + src.Width + " × " + src.Height + "   " +
                                File.GetLastWriteTime(r.Path).ToString("MM-dd HH:mm");
                    item.Image = new Bitmap(src, 96, 64);
                }
                catch (Exception)
                {
                    item.Text = "  " + Path.GetFileName(r.Path);
                }
                var record = r;
                item.Click += (s, e) => Repin(record);
                // 标注过的图右键：可以贴回没标注的原图
                if (r.Edited && File.Exists(BackupPathOf(r.Path)))
                    item.MouseUp += (s, e) =>
                    {
                        if (e.Button == MouseButtons.Right) ShowRecentMenu(record);
                    };
                parent.DropDownItems.Add(item);
            }
            parent.DropDownItems.Add(new ToolStripSeparator());
            var anyEdited = list.Exists(x => x.Edited);
            parent.DropDownItems.Add(new ToolStripMenuItem(
                anyEdited ? "点条目 = 按原位置贴回 · ✎ 条目右键可贴回原图" : "点条目 = 按原来的位置贴回屏幕")
            { Enabled = false });
        }
        parent.DropDownItems.Add(new ToolStripSeparator());
        parent.DropDownItems.Add(Item("在历史面板里查看全部…", "", (s, e) => ShowHistoryPanel()));
        parent.DropDownItems.Add(Item("打开历史文件夹", "", (s, e) =>
        {
            try { Process.Start(new ProcessStartInfo("explorer.exe", "\"" + Config.HistoryDir + "\"") { UseShellExecute = true }); }
            catch (Exception) { }
        }));
        parent.DropDownItems.Add(Item("打开原图备份文件夹", "originalsfolder", (s, e) =>
        {
            try
            {
                Directory.CreateDirectory(Config.OriginalsDir);
                Process.Start(new ProcessStartInfo("explorer.exe", "\"" + Config.OriginalsDir + "\"") { UseShellExecute = true });
            }
            catch (Exception) { }
        }));
    }

    HistoryForm historyForm;

    RecentItem RecentOf(string path) =>
        Config.Recents.LastOrDefault(r => string.Equals(r.Path, path, StringComparison.OrdinalIgnoreCase))
        ?? new RecentItem { Path = path };

    /// 截屏历史面板：整面墙的缩略图，双击贴回，右键有全套动作
    void ShowHistoryPanel()
    {
        if (historyForm == null || historyForm.IsDisposed)
        {
            historyForm = new HistoryForm(
                p => Repin(RecentOf(p)),
                p => RepinOriginal(RecentOf(p)),
                p => ReplaceWithOriginal(RecentOf(p)),
                () => RefreshDynamic());   // 面板删/换之后，托盘里的计数立刻跟上
        }
        historyForm.Reload();
        historyForm.Show();
        historyForm.Activate();
    }

    static string BackupPathOf(string path) =>
        Path.Combine(Config.OriginalsDir, Path.GetFileName(path));

    /// 最近捕获条目的右键菜单：贴回原图 / 在资源管理器中显示
    void ShowRecentMenu(RecentItem r)
    {
        var m = new ContextMenuStrip();
        var orig = new ToolStripMenuItem("贴回原图（未标注）");
        orig.Click += (s, e) => RepinOriginal(r);
        m.Items.Add(orig);
        var replace = new ToolStripMenuItem("用原图替换这条历史（去掉标注）");
        replace.Click += (s, e) => ReplaceWithOriginal(r);
        m.Items.Add(replace);
        var reveal = new ToolStripMenuItem("在资源管理器中显示");
        reveal.Click += (s, e) =>
        {
            try
            {
                Process.Start(new ProcessStartInfo("explorer.exe", "/select,\"" + r.Path + "\"")
                { UseShellExecute = true });
            }
            catch (Exception) { }
        };
        m.Items.Add(reveal);
        m.Show(Cursor.Position);
    }

    /// 用原图盖回去：这条历史变回没标注的样子（文件名不变，位置记忆仍对得上）
    void ReplaceWithOriginal(RecentItem r)
    {
        try
        {
            var backup = BackupPathOf(r.Path);
            if (!File.Exists(backup))
            {
                Balloon("原图覆盖失败", "这张图的原图备份已经不在了。");
                return;
            }
            File.Copy(backup, r.Path, true);
            File.Delete(backup);
            Config.MarkRecentUnedited(r.Path);
            // 屏幕上的这张贴图也跟着换，不然看到的还是旧标注
            foreach (var p in PinForm.All)
                if (string.Equals(p.HistoryPath, r.Path, StringComparison.OrdinalIgnoreCase))
                    p.ReloadFromHistory();
            CrashLog.Note("用原图替换历史 · " + Path.GetFileName(r.Path));
            Balloon("已用原图替换", "标注没了，这张图回到刚截下来的样子。");
        }
        catch (Exception ex)
        {
            Balloon("原图覆盖失败", ex.Message);
        }
    }

    /// 把标注前的原图贴回屏幕：落成一条新历史，原来那条（标注版）不动
    void RepinOriginal(RecentItem r)
    {
        try
        {
            var backup = BackupPathOf(r.Path);
            if (!File.Exists(backup))
            {
                Balloon("没有原图备份", "这张图在标注之前没有留下原图。");
                return;
            }
            var img = new Bitmap(backup);
            var newPath = Config.SaveToHistory((Bitmap)img.Clone());
            var pin = PinForm.Create(img, new Point(r.X, r.Y), r.Zoom);
            pin.HistoryPath = newPath;
            pin.SkipOriginalBackup();   // 这张本身就是原图，别再备份一份
            CrashLog.Note("贴回原图 · " + Path.GetFileName(r.Path) + " → " + Path.GetFileName(newPath ?? ""));
        }
        catch (Exception ex)
        {
            Balloon("贴回原图失败", ex.Message);
        }
    }

    void Repin(RecentItem r)
    {
        try
        {
            var img = new Bitmap(r.Path);
            var pin = PinForm.Create(img, new Point(r.X, r.Y), r.Zoom);
            pin.HistoryPath = r.Path;
            // 记录里已经是标注版了：别再拿它当「原图」备份一份
            if (r.Edited) pin.SkipOriginalBackup();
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
        Config.ClearOriginals();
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

    MenuSettingsForm menuSettings;

    void OpenMenuSettings()
    {
        if (menuSettings == null || menuSettings.IsDisposed) menuSettings = new MenuSettingsForm();
        menuSettings.Show();
        menuSettings.Activate();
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