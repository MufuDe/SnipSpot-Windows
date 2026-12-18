using System.Text;

namespace SnipSpot;

class RecentItem
{
    public string Path;
    public int X;
    public int Y;
    public float Zoom = 1f;
    /// <summary>这张图在贴图上被标注过（「最近捕获」里标 ✎，也用来判断要不要备份原图）</summary>
    public bool Edited;
    /// <summary>轻量标签（面板可按标签筛），逗号分隔存进 ini</summary>
    public string Tags = "";
}

/// <summary>设置与历史目录（%APPDATA%\SnipSpot）</summary>
static class Config
{
    public static readonly string Dir =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SnipSpot");

    public static string HistoryDir => Path.Combine(Dir, "history");
    static string FilePath => Path.Combine(Dir, "settings.ini");

    public static bool PinShadow { get; set; } = false;      // Win 版先不画阴影，留开关
    /// <summary>贴图比屏幕还大时，在角落画个小缩略图指示当前看到的是哪一块</summary>
    public static bool PinMinimap { get; set; } = true;
    public static bool DirectCopy { get; set; } = false;     // 框完直接复制，不弹工具栏
    /// <summary>历史条数上限（0 = 不限）</summary>
    public static int HistoryMax { get; set; } = 100;
    /// <summary>历史总大小上限 MB（0 = 不限）</summary>
    public static int HistoryMaxMB { get; set; } = 300;
    /// <summary>历史保留天数（0 = 不限）</summary>
    public static int HistoryKeepDays { get; set; } = 0;
    /// <summary>带标签的图不参与条数/大小自动清理</summary>
    public static bool ProtectTagged { get; set; } = true;
    /// <summary>是否按规则定时自动清理</summary>
    public static bool AutoPrune { get; set; } = true;
    /// <summary>自动清理间隔（小时，0 = 不跑）</summary>
    public static int PruneHours { get; set; } = 6;
    /// <summary>上次自动清理的时间（MinValue = 从没跑过）</summary>
    public static DateTime LastPruneAt { get; set; } = DateTime.MinValue;
    /// <summary>上次自动清理删了几张</summary>
    public static int LastPruneCount { get; set; }
    public static bool Hints { get; set; } = true;
    public static bool PinTipShown { get; set; } = false;   // 首次贴图的用法提示只弹一次
    /// <summary>临时把所有全局快捷键停掉（别的软件冲突时用）</summary>
    public static bool DisableHotkeys { get; set; } = false;

    /// <summary>托盘菜单里被用户关掉的条目 id（有快捷键的条目不在这个集合里，永远显示）</summary>
    public static readonly HashSet<string> MenuHidden = new HashSet<string>();

    public static bool IsMenuHidden(string id) => MenuHidden.Contains(id);
    /// <summary>录制时是否录麦克风声音</summary>
    public static bool RecordMic { get; set; } = false;
    /// <summary>录制时是否录系统声音（WASAPI 回环）</summary>
    public static bool RecordSystem { get; set; } = false;
    /// <summary>录制前是否来 3 秒倒计时</summary>
    public static bool RecordCountdown { get; set; } = true;
    /// <summary>截屏工具栏的缩放（1.0 = 原始大小，0.75–1.5）</summary>
    public static float ToolbarScale { get; set; } = 1f;
    /// <summary>录屏保存目录（空 = 默认 视频\SnipSpot）</summary>
    public static string RecordDir { get; set; } = "";
    /// <summary>保存对话框是否沿用上次存到的目录（关掉则每次从默认目录开始）</summary>
    public static bool RememberSaveDir { get; set; } = true;
    /// <summary>上一次存文件所在的目录</summary>
    public static string LastSaveDir { get; set; } = "";
    /// <summary>OCR 结果窗上次的位置和大小（空 = 居中）</summary>
    public static Rectangle OcrPanelRect { get; set; } = Rectangle.Empty;
    /// <summary>OCR 识别完是否自动写进剪贴板（默认开）</summary>
    public static bool OcrAutoCopy { get; set; } = true;
    /// <summary>OCR 结果是否保留原来的换行（false = 按行接成段落）</summary>
    public static bool OcrKeepLineBreaks { get; set; } = true;
    /// <summary>标签配色：名字|色号,名字|色号（色号 0–7，见 TagColors）</summary>
    public static string TagColorsRaw { get; set; } = "";
    /// <summary>截屏前等待秒数（0 = 立即）</summary>
    public static int CaptureDelay { get; set; } = 0;
    /// <summary>上次框选的区域（屏幕绝对坐标），用于「捕获上次区域」</summary>
    public static Rectangle LastRegion { get; set; } = Rectangle.Empty;

    /// <summary>最近捕获：文件路径 → 贴回去时的位置与缩放</summary>
    public static readonly List<RecentItem> Recents = new List<RecentItem>();

    static Config()
    {
        try { Directory.CreateDirectory(HistoryDir); } catch (Exception) { }
        Load();
    }

    public static void Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return;
            foreach (var raw in File.ReadAllLines(FilePath, Encoding.UTF8))
            {
                var line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("#")) continue;
                var kv = line.Split('=', 2);
                if (kv.Length != 2) continue;
                switch (kv[0].Trim())
                {
                    case "pinShadow": PinShadow = kv[1].Trim() == "1"; break;
                    case "pinMinimap": PinMinimap = kv[1].Trim() == "1"; break;
                    case "directCopy": DirectCopy = kv[1].Trim() == "1"; break;
                    case "hints": Hints = kv[1].Trim() == "1"; break;
                    case "pinTipShown": PinTipShown = kv[1].Trim() == "1"; break;
                    case "disableHotkeys": DisableHotkeys = kv[1].Trim() == "1"; break;
                    case "menuHidden":
                        MenuHidden.Clear();
                        foreach (var id in kv[1].Split(',', StringSplitOptions.RemoveEmptyEntries))
                        {
                            var t = id.Trim();
                            if (t.Length > 0) MenuHidden.Add(t);
                        }
                        break;
                    case "ocrKeepLineBreaks": OcrKeepLineBreaks = kv[1].Trim() == "1"; break;
                    case "ocrAutoCopy": OcrAutoCopy = kv[1].Trim() == "1"; break;
                    case "rememberSaveDir": RememberSaveDir = kv[1].Trim() == "1"; break;
                    case "keepOriginals": KeepOriginals = kv[1].Trim() == "1"; break;
                    case "historyFilter": HistoryFilter = Math.Max(0, Math.Min(2, int.TryParse(kv[1].Trim(), out var hf) ? hf : 0)); break;
                    case "historySearch": HistorySearch = kv[1]; break;
                    case "historySort": HistorySort = Math.Max(0, Math.Min(4, int.TryParse(kv[1].Trim(), out var hs) ? hs : 0)); break;
                    case "historyTags":
                        HistoryTags = kv[1].Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)
                                           .Select(t => t.Trim()).Where(t => t.Length > 0).Distinct().ToList();
                        break;
                    case "historyScrollTop": HistoryScrollTop = kv[1].Trim(); break;
                    case "recentSearches":
                        RecentSearches = kv[1].Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries)
                                             .Select(t => t.Trim()).Where(t => t.Length > 0).Distinct().Take(5).ToList();
                        break;
                    case "tagColors": TagColorsRaw = kv[1].Trim(); break;
                    case "lastSaveDir": LastSaveDir = kv[1].Trim(); break;
                    case "ocrPanelRect":
                    {
                        var p4 = kv[1].Trim().Split(',');
                        if (p4.Length == 4 && int.TryParse(p4[0], out var px) && int.TryParse(p4[1], out var py)
                            && int.TryParse(p4[2], out var pw) && int.TryParse(p4[3], out var ph)
                            && pw >= 360 && ph >= 260)
                            OcrPanelRect = new Rectangle(px, py, pw, ph);
                        break;
                    }
                    case "recordMic": RecordMic = kv[1].Trim() == "1"; break;
                    case "recordSystem": RecordSystem = kv[1].Trim() == "1"; break;
                    case "recordCountdown": RecordCountdown = kv[1].Trim() == "1"; break;
                    case "recordDir": RecordDir = kv[1].Trim(); break;
                    case "captureDelay":
                        if (int.TryParse(kv[1].Trim(), out var dd) && dd >= 0) CaptureDelay = dd;
                        break;
                    case "lastRegion":
                    {
                        var p = kv[1].Trim().Split(',');
                        if (p.Length == 4 && int.TryParse(p[0], out var x) && int.TryParse(p[1], out var y)
                            && int.TryParse(p[2], out var w) && int.TryParse(p[3], out var h) && w > 0 && h > 0)
                            LastRegion = new Rectangle(x, y, w, h);
                        break;
                    }
                    case "recent":
                    {
                        var p = kv[1].Trim().Split('|');
                        if (p.Length >= 4 && int.TryParse(p[1], out var x) && int.TryParse(p[2], out var y)
                            && float.TryParse(p[3], System.Globalization.NumberStyles.Float,
                                              System.Globalization.CultureInfo.InvariantCulture, out var z))
                            Recents.Add(new RecentItem
                            {
                                Path = p[0], X = x, Y = y, Zoom = z,
                                Edited = p.Length >= 5 && p[4].Trim() == "1",
                                Tags = p.Length >= 6 ? p[5].Trim() : ""
                            });
                        break;
                    }
                    case "toolbarScale":
                        if (int.TryParse(kv[1].Trim(), out var sc) && sc >= 60 && sc <= 200)
                            ToolbarScale = sc / 100f;
                        break;
                    case "historyMax":
                        if (int.TryParse(kv[1].Trim(), out var n) && n >= 0) HistoryMax = n;
                        break;
                    case "historyMaxMB":
                        if (int.TryParse(kv[1].Trim(), out var mb) && mb >= 0) HistoryMaxMB = mb;
                        break;
                    case "historyKeepDays":
                        if (int.TryParse(kv[1].Trim(), out var kd) && kd >= 0) HistoryKeepDays = kd;
                        break;
                    case "protectTagged":
                        ProtectTagged = kv[1].Trim() == "1";
                        break;
                    case "autoPrune":
                        AutoPrune = kv[1].Trim() == "1";
                        break;
                    case "pruneHours":
                        if (int.TryParse(kv[1].Trim(), out var hours) && hours >= 0) PruneHours = hours;
                        break;
                    case "lastPruneCount":
                        if (int.TryParse(kv[1].Trim(), out var lpc)) LastPruneCount = lpc;
                        break;
                    case "lastPruneAt":
                        if (DateTime.TryParse(kv[1].Trim(), out var lpa)) LastPruneAt = lpa;
                        break;
                }
            }
        }
        catch (Exception) { }
    }

    public static void Save()
    {
        try
        {
            Directory.CreateDirectory(Dir);
            var lines = new List<string>
            {
                "# SnipSpot for Windows",
                "pinShadow=" + (PinShadow ? "1" : "0"),
                "pinMinimap=" + (PinMinimap ? "1" : "0"),
                "directCopy=" + (DirectCopy ? "1" : "0"),
                "hints=" + (Hints ? "1" : "0"),
                "pinTipShown=" + (PinTipShown ? "1" : "0"),
                "disableHotkeys=" + (DisableHotkeys ? "1" : "0"),
                "menuHidden=" + string.Join(",", MenuHidden),
                "historyMax=" + HistoryMax,
                "historyMaxMB=" + HistoryMaxMB,
                "historyKeepDays=" + HistoryKeepDays,
                "protectTagged=" + (ProtectTagged ? "1" : "0"),
                "autoPrune=" + (AutoPrune ? "1" : "0"),
                "pruneHours=" + PruneHours,
                "lastPruneAt=" + (LastPruneAt == DateTime.MinValue ? "" : LastPruneAt.ToString("yyyy-MM-dd HH:mm:ss")),
                "lastPruneCount=" + LastPruneCount,
                "toolbarScale=" + (int)Math.Round(ToolbarScale * 100),
                "captureDelay=" + CaptureDelay,
                "ocrKeepLineBreaks=" + (OcrKeepLineBreaks ? "1" : "0"),
                "ocrAutoCopy=" + (OcrAutoCopy ? "1" : "0"),
                "rememberSaveDir=" + (RememberSaveDir ? "1" : "0"),
                "keepOriginals=" + (KeepOriginals ? "1" : "0"),
                "historyFilter=" + HistoryFilter,
                "historySearch=" + HistorySearch,
                "historySort=" + HistorySort,
                "historyTags=" + string.Join(",", HistoryTags),
                "historyScrollTop=" + HistoryScrollTop,
                "recentSearches=" + string.Join("|", RecentSearches),
                "tagColors=" + TagColorsRaw,
                "lastSaveDir=" + LastSaveDir,
                OcrPanelRect.Width > 0
                    ? "ocrPanelRect=" + OcrPanelRect.X + "," + OcrPanelRect.Y + "," + OcrPanelRect.Width + "," + OcrPanelRect.Height
                    : "ocrPanelRect=",
                "recordMic=" + (RecordMic ? "1" : "0"),
                "recordSystem=" + (RecordSystem ? "1" : "0"),
                "recordCountdown=" + (RecordCountdown ? "1" : "0"),
                "recordDir=" + RecordDir
            };
            if (LastRegion.Width > 0 && LastRegion.Height > 0)
                lines.Add("lastRegion=" + LastRegion.X + "," + LastRegion.Y + "," + LastRegion.Width + "," + LastRegion.Height);
            foreach (var r in Recents.TakeLast(40))
                lines.Add("recent=" + r.Path + "|" + r.X + "|" + r.Y + "|" +
                          r.Zoom.ToString(System.Globalization.CultureInfo.InvariantCulture) + "|" +
                          (r.Edited ? "1" : "0") + "|" + (r.Tags ?? ""));
            File.WriteAllLines(FilePath, lines, Encoding.UTF8);
        }
        catch (Exception) { }
    }

    /// <summary>存一张到历史目录，顺手按数量裁剪，返回路径</summary>
    public static string SaveToHistory(Bitmap bmp)
    {
        try
        {
            Directory.CreateDirectory(HistoryDir);
            var name = "SnipSpot-" + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff") + ".png";
            var path = Path.Combine(HistoryDir, name);
            bmp.Save(path, System.Drawing.Imaging.ImageFormat.Png);
            Prune();
            return path;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>某张历史图带的标签（来自 recent 记录）</summary>
    public static string[] TagsForPath(string path)
    {
        var rec = Recents.FirstOrDefault(r => string.Equals(r.Path, path, StringComparison.OrdinalIgnoreCase));
        return (rec?.Tags ?? "").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)
                                .Select(t => t.Trim()).Where(t => t.Length > 0).ToArray();
    }

    /// <summary>按当前清理规则算出「该删哪些」，不做任何删除（给预览用）</summary>
    public static List<FileInfo> PrunePlan(out long bytes)
    {
        bytes = 0;
        var plan = new List<FileInfo>();
        try
        {
            var dir = new DirectoryInfo(HistoryDir);
            if (!dir.Exists) return plan;
            var all = dir.GetFiles("*.png").OrderByDescending(f => f.LastWriteTime).ToList();
            var doomed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            bool Locked(FileInfo f) => ProtectTagged && TagsForPath(f.FullName).Length > 0;

            // 闸一：保留天数（先清过期的）
            if (HistoryKeepDays > 0)
            {
                var cut = DateTime.Now.AddDays(-HistoryKeepDays);
                foreach (var f in all)
                    if (f.LastWriteTime < cut && !Locked(f)) doomed.Add(f.FullName);
            }
            // 闸二：条数（留下最新的 N 张，超出的从旧往新删；带标签的跳过）
            if (HistoryMax > 0)
            {
                int kept = 0;
                foreach (var f in all)
                {
                    if (doomed.Contains(f.FullName)) continue;
                    if (kept < HistoryMax) { kept++; continue; }
                    if (!Locked(f)) doomed.Add(f.FullName);
                }
            }
            // 闸三：总大小（还超就继续从旧往新删，带标签的跳过）
            if (HistoryMaxMB > 0)
            {
                long limit = HistoryMaxMB * 1024L * 1024L;
                long total = all.Where(f => !doomed.Contains(f.FullName)).Sum(f => f.Length);
                foreach (var f in all.OrderBy(f => f.LastWriteTime))
                {
                    if (total <= limit) break;
                    if (doomed.Contains(f.FullName) || Locked(f)) continue;
                    doomed.Add(f.FullName);
                    total -= f.Length;
                }
            }
            foreach (var f in all.Where(f => doomed.Contains(f.FullName)))
            {
                plan.Add(f);
                bytes += f.Length;
            }
        }
        catch (Exception) { }
        return plan;
    }

    /// <summary>按规则真删，返回删掉的张数</summary>
    public static int Prune()
    {
        int n = 0;
        try
        {
            foreach (var f in PrunePlan(out _))
            {
                try { f.Delete(); n++; } catch (Exception) { }
            }
        }
        catch (Exception) { }
        PruneOriginals();
        return n;
    }

    /// <summary>现在该不该自动清（间隔没到就不跑）</summary>
    public static bool PruneDue(DateTime now)
    {
        if (!AutoPrune || PruneHours <= 0) return false;
        if (LastPruneAt == DateTime.MinValue) return true;
        return (now - LastPruneAt).TotalHours >= PruneHours;
    }

    /// <summary>自动清一次：把「时间 + 删了几张」记下来</summary>
    public static int RunAutoPrune()
    {
        int n = Prune();
        LastPruneAt = DateTime.Now;
        LastPruneCount = n;
        Save();
        return n;
    }

    /// <summary>到点才跑（启动时和每 10 分钟心跳各调一次）</summary>
    public static void AutoPruneTick()
    {
        if (!PruneDue(DateTime.Now)) return;
        int n = RunAutoPrune();
        if (n > 0) CrashLog.Note("自动清理：删了 " + n + " 张");
    }

    /// <summary>托盘/设置里显示的一行</summary>
    public static string PruneSummary()
    {
        if (!AutoPrune) return "自动清理：已关闭";
        if (LastPruneAt == DateTime.MinValue) return "上次清理：还没跑过";
        return "上次清理：删了 " + LastPruneCount + " 张 · " + LastPruneAt.ToString("MM-dd HH:mm");
    }

    /// <summary>记一条「最近捕获」，同一路径只留最新一条</summary>
    public static void RecordRecent(string path, int x, int y, float zoom)
    {
        if (string.IsNullOrEmpty(path)) return;
        var wasEdited = Recents.FirstOrDefault(
            r => string.Equals(r.Path, path, StringComparison.OrdinalIgnoreCase))?.Edited ?? false;
        Recents.RemoveAll(r => string.Equals(r.Path, path, StringComparison.OrdinalIgnoreCase));
        Recents.Add(new RecentItem { Path = path, X = x, Y = y, Zoom = zoom, Edited = wasEdited });
        while (Recents.Count > 40) Recents.RemoveAt(0);
        Save();
    }

    /// <summary>把某张图标成「已标注」（找不到就不管）</summary>
    public static void MarkRecentEdited(string path)
    {
        if (string.IsNullOrEmpty(path)) return;
        var hit = Recents.FirstOrDefault(r => string.Equals(r.Path, path, StringComparison.OrdinalIgnoreCase));
        if (hit == null || hit.Edited) return;
        hit.Edited = true;
        Save();
    }

    /// <summary>清掉「已标注」标记（用原图替换回去之后这张图算干净的）</summary>
    public static void MarkRecentUnedited(string path)
    {
        if (string.IsNullOrEmpty(path)) return;
        var hit = Recents.FirstOrDefault(r => string.Equals(r.Path, path, StringComparison.OrdinalIgnoreCase));
        if (hit == null || !hit.Edited) return;
        hit.Edited = false;
        Save();
    }

    /// <summary>历史面板上次停在哪个筛选（0 全部 / 1 原图 / 2 已标注）</summary>
    public static int HistoryFilter { get; set; } = 0;
    /// <summary>历史面板排序：0 时间新→旧 / 1 时间旧→新 / 2 大小大→小 / 3 大小小→大 / 4 名称</summary>
    public static int HistorySort { get; set; } = 0;

    /// <summary>历史面板的标签筛选（多个取交集），关面板再开还在</summary>
    public static List<string> HistoryTags { get; set; } = new List<string>();
    /// <summary>历史面板上次停在最上面的那条（重新打开时还原）</summary>
    public static string HistoryScrollTop { get; set; } = "";

    /// <summary>历史面板上次的搜索词（空 = 不过滤）</summary>
    public static string HistorySearch { get; set; } = "";

    /// <summary>最近搜索过的词（最新在前，最多 5 条）</summary>
    public static List<string> RecentSearches { get; set; } = new List<string>();

    /// <summary>记一条搜索词：空的丢掉、重复的提到最前面</summary>
    public static void NoteSearch(string text)
    {
        var t = (text ?? "").Trim();
        if (t.Length == 0) return;
        RecentSearches.RemoveAll(x => x == t);
        RecentSearches.Insert(0, t);
        if (RecentSearches.Count > 5) RecentSearches = RecentSearches.Take(5).ToList();
    }

    /// <summary>原图备份是否永久保留（默认 false：跟着历史裁剪一起清）</summary>
    public static bool KeepOriginals { get; set; } = false;

    /// <summary>贴图标注前的原图备份目录（不进截屏历史，也不参与裁剪）</summary>
    public static string OriginalsDir =>
        Path.Combine(HistoryDir, "原始");

    /// <summary>第一次标注时把没改过的文件留一份；已有备份或原图不存在就跳过</summary>
    public static bool BackupOriginal(string path)
    {
        try
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return false;
            Directory.CreateDirectory(OriginalsDir);
            var dst = Path.Combine(OriginalsDir, Path.GetFileName(path));
            if (File.Exists(dst)) return true;
            File.Copy(path, dst);
            CrashLog.Note("原图已备份 · " + Path.GetFileName(path));
            return true;
        }
        catch (Exception ex) { CrashLog.Report("原图备份", ex, true); return false; }
    }

    /// <summary>清空原图备份（历史被清空时一起清）</summary>
    public static int ClearOriginals()
    {
        int n = 0;
        try
        {
            if (!Directory.Exists(OriginalsDir)) return 0;
            foreach (var f in new DirectoryInfo(OriginalsDir).GetFiles("*.png"))
            {
                try { f.Delete(); n++; } catch (Exception) { }
            }
        }
        catch (Exception) { }
        return n;
    }

    /// <summary>清掉没有对应历史文件的原图备份</summary>
    public static void PruneOriginals()
    {
        if (KeepOriginals) return;   // 勾了「永久保留」就不动
        try
        {
            if (!Directory.Exists(OriginalsDir)) return;
            foreach (var f in new DirectoryInfo(OriginalsDir).GetFiles("*.png"))
            {
                if (!File.Exists(Path.Combine(HistoryDir, f.Name)))
                {
                    try { f.Delete(); } catch (Exception) { }
                }
            }
        }
        catch (Exception) { }
    }

    /// <summary>最近 N 条（新的在前），只保留文件还在的</summary>
    public static List<RecentItem> RecentList(int count)
    {
        var list = new List<RecentItem>();
        foreach (var r in Enumerable.Reverse(Recents))
        {
            if (list.Count >= count) break;
            if (File.Exists(r.Path)) list.Add(r);
        }
        return list;
    }

    public static int HistoryCount()
    {
        try { return new DirectoryInfo(HistoryDir).GetFiles("*.png").Length; }
        catch (Exception) { return 0; }
    }
}
/// <summary>
/// 保存对话框的「上次存哪」：开了记住就用上次的目录，否则用调用方给的默认目录。
/// 目录被删/盘符没了会自动回落，不会让对话框停在一个不存在的地方。
/// </summary>
static class SaveDir
{
    public static string LastValid
    {
        get
        {
            if (!Config.RememberSaveDir) return null;
            var d = Config.LastSaveDir;
            if (string.IsNullOrEmpty(d)) return null;
            try { return Directory.Exists(d) ? d : null; } catch (Exception) { return null; }
        }
    }

    public static void Apply(SaveFileDialog dlg, string fallback)
    {
        var dir = LastValid ?? fallback;
        if (string.IsNullOrEmpty(dir)) return;
        try { if (Directory.Exists(dir)) dlg.InitialDirectory = dir; }
        catch (Exception) { }
    }

    /// <summary>直接记一个目录（选完文件夹的场合用）</summary>
    public static void NoteDir(string dir)
    {
        if (!Config.RememberSaveDir || string.IsNullOrEmpty(dir)) return;
        try
        {
            if (!Directory.Exists(dir)) return;
            Config.LastSaveDir = dir;
            Config.Save();
        }
        catch (Exception) { }
    }

    public static void Note(string fileName)
    {
        if (!Config.RememberSaveDir || string.IsNullOrEmpty(fileName)) return;
        try
        {
            var d = Path.GetDirectoryName(fileName);
            if (string.IsNullOrEmpty(d)) return;
            Config.LastSaveDir = d;
            Config.Save();
        }
        catch (Exception) { }
    }
}
