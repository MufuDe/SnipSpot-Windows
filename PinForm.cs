using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace SnipSpot;

/// <summary>贴图窗口：置顶、可拖动、滚轮缩放、可选阴影、右键菜单</summary>
class PinForm : Form
{
    public static readonly List<PinForm> All = new List<PinForm>();

    /// <summary>贴图分两组：只显示当前组，另一组藏起来（对应 macOS 版 ⌘F3 换组）</summary>
    public static int CurrentGroup = 0;
    public int Group = 0;

    /// <summary>组状态变了（换组、移组、增删贴图）：托盘菜单要重画张数</summary>
    public static event Action GroupsChanged;
    /// <summary>给用户的一句提示（托盘负责弹气泡）</summary>
    public static Action<string> Notify;

    public static void NotifyGroupsChanged() => GroupsChanged?.Invoke();

    public static int CountIn(int group) => All.Count(x => !x.IsDisposed && x.Group == group);

    /// <summary>阴影留白：窗口比图片四周各多这么多，用来画柔和阴影</summary>
    const int ShadowPad = 26;

    Bitmap img;
    float zoom = 1f;
    Point dragFrom;
    bool dragging;
    bool hiddenAll;
    /// <summary>null = 跟随全局设置；true/false = 这张单独指定</summary>
    bool? shadowOverride;
    /// <summary>一层撤销：上一次编辑前的画面。Ctrl+Z 在两次之间来回切，不堆多层历史。</summary>
    Bitmap undoImg;
    public bool CanUndoEdit => undoImg != null;
    /// <summary>这张贴图对应截屏历史里的哪个文件；有它就把「位置+缩放」记回「最近捕获」</summary>
    public string HistoryPath;
    /// <summary>画面上被标注过没有（有就把画面写回历史文件）</summary>
    bool edited;
    /// <summary>这张图的原图备份做过了没有（从已标注的记录贴回来的直接当已备份，别再备一份标注版）</summary>
    bool originalBackedUp;

    public static PinForm Create(Bitmap bmp, Point screenPos, float zoom = 1f)
    {
        var f = new PinForm(bmp, screenPos, zoom);
        f.Show();
        f.Activate();
        return f;
    }

    PinForm(Bitmap bmp, Point pos, float zoomScale)
    {
        img = bmp;
        zoom = Math.Max(0.1f, Math.Min(8f, zoomScale));
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
        ShowInTaskbar = false;
        DoubleBuffered = false;
        // 贴图是"按像素"贴出来的，跨屏换 DPI 不该被 WinForms 自动缩放
        AutoScaleMode = AutoScaleMode.None;
        BackColor = Color.Fuchsia;   // 分层窗口下不可见，只为了不闪白
        KeyPreview = true;
        // 悬停给「手」表示这块能操作；拖动时换四向箭头（Windows 上"可拖动"的通用语言，
        // 手掌光标在 Windows 反而少见）。和 mac 的 openHand/closedHand 语义对齐、形态随平台习惯。
        Cursor = Cursors.Hand;
        Group = CurrentGroup;
        zoom = ClampZoom(zoom);
        FitToScreen();      // 比整块屏幕还大（比如多屏拼接图）时先等比缩进来，和 mac 一致
        LayoutNow();
        try
        {
            CrashLog.Note("贴图建立 · 图片 " + img.Width + "×" + img.Height
                          + " · 初始缩放 " + (int)Math.Round(zoom * 100) + "%"
                          + " · 显示 " + ImageSize.Width + "×" + ImageSize.Height
                          + " · 落在 " + pos.X + "," + pos.Y);
        }
        catch (Exception) { }
        Location = new Point(pos.X - Pad, pos.Y - Pad);
        All.Add(this);
        NotifyGroupsChanged();
    }

    // ---------- 分层窗口 ----------

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= 0x00080000;   // WS_EX_LAYERED
            return cp;
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Render();
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        Render();
        ShowFirstUseTipIfNeeded();
    }

    /// <summary>第一次贴图时提示一遍用法（对齐 mac 的 showFirstUseTipIfNeeded，只提示一次）</summary>
    void ShowFirstUseTipIfNeeded()
    {
        if (tipShown) return;
        tipShown = true;
        if (!Config.Hints || Config.PinTipShown) return;
        Config.PinTipShown = true;
        Config.Save();
        try
        {
            TipChip.Show("双击贴图可关闭 · 右键有更多操作 · 空格回编辑",
                         new Rectangle(ImageTopLeft, ImageSize), 4000);
        }
        catch (Exception) { }
    }

    bool tipShown;

    /// <summary>只在真的变了才设，避免每次 MouseMove 都触发光标重设</summary>
    void SetCursor(Cursor want)
    {
        if (!ReferenceEquals(Cursor, want)) Cursor = want;
    }

    protected override void OnPaintBackground(PaintEventArgs e) { }
    protected override void OnPaint(PaintEventArgs e) { }

    bool Shadow => shadowOverride ?? Config.PinShadow;
    int Pad => Shadow ? ShadowPad : 0;
    /// <summary>图片左上角的屏幕坐标</summary>
    Point ImageTopLeft => new Point(Location.X + Pad, Location.Y + Pad);

    Size ImageSize => new Size(Math.Max(8, (int)(img.Width * zoom)), Math.Max(8, (int)(img.Height * zoom)));

    void LayoutNow()
    {
        var size = ImageSize;
        ClientSize = new Size(size.Width + Pad * 2, size.Height + Pad * 2);
        Render();
    }

    void Render()
    {
        if (!IsHandleCreated) return;
        int w = ClientSize.Width, h = ClientSize.Height;
        if (w <= 0 || h <= 0) return;

        using var surface = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(surface))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);

            var rect = new Rectangle(Pad, Pad, w - Pad * 2, h - Pad * 2);
            if (Shadow) DrawShadow(g, rect);

            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.DrawImage(img, rect);

            // 不再画任何描边：不显示阴影时就是一张干净的图，没有多余的一圈线
            if (Config.PinMinimap) DrawMinimap(g);
        }
        Native.UpdateLayered(Handle, surface, Location);
    }

    // ---------- 缩略图：贴图比屏幕大时，标出「现在看到的是哪一块」 ----------

    Bitmap mini;
    string miniKey;
    bool hovering;      // 有鼠标在上面才画缩略图：贴图铺满屏幕时它也会盖住内容，别一直挡着

    /// <summary>
    /// 缩略图缓存。key 里必须带上原图尺寸——缓存以前只按「面板最大宽高」做 key，
    /// 贴图回写成更大的图之后 key 没变，缩略图还是旧那张，框选范围也就跟着错。
    /// </summary>
    Bitmap MiniThumb(int maxW, int maxH)
    {
        string key = maxW + "x" + maxH + "@" + img.Width + "x" + img.Height;
        if (mini != null && miniKey == key) return mini;
        mini?.Dispose();
        double k = Math.Min((double)maxW / img.Width, (double)maxH / img.Height);
        int w = Math.Max(1, (int)Math.Round(img.Width * k));
        int h = Math.Max(1, (int)Math.Round(img.Height * k));
        mini = new Bitmap(img, w, h);
        miniKey = key;
        return mini;
    }

    /// <summary>只有大得看不全的贴图才需要缩略图</summary>
    bool Oversized(out Rectangle screenVisible)
    {
        screenVisible = Rectangle.Empty;
        if (!IsHandleCreated) return false;
        var imgRect = new Rectangle(ImageTopLeft, ImageSize);
        var wa = Screen.FromPoint(ImageTopLeft).WorkingArea;
        screenVisible = Rectangle.Intersect(wa, imgRect);
        return imgRect.Width > wa.Width || imgRect.Height > wa.Height;
    }

    void DrawMinimap(Graphics g)
    {
        if (!hovering && !dragging) return;
        if (!Oversized(out var vis) || vis.Width < 2 || vis.Height < 2) return;

        var imgRect = new Rectangle(ImageTopLeft, ImageSize);
        var client = new Rectangle(imgRect.X - Location.X, imgRect.Y - Location.Y, imgRect.Width, imgRect.Height);
        // 只贴在"窗内可见的那一块"的右上角，滚出屏幕的部分不管
        var visInClient = new Rectangle(vis.X - Location.X, vis.Y - Location.Y, vis.Width, vis.Height);
        visInClient.Intersect(client);

        const int pad = 6, maxW = 110, maxH = 200;
        var thumb0 = MiniThumb(maxW - pad * 2, maxH - pad * 2);
        int pw = thumb0.Width + pad * 2, ph = thumb0.Height + pad * 2;
        int px = Math.Max(4, visInClient.Right - pw - 10);
        int py = visInClient.Top + 10;
        if (py + ph > ClientSize.Height - 4) py = Math.Max(4, ClientSize.Height - ph - 4);

        var panel = new Rectangle(px, py, pw, ph);
        using (var bg = new SolidBrush(Color.FromArgb(200, 18, 18, 20)))
            g.FillRectangle(bg, panel);
        using (var edge = new Pen(Color.FromArgb(45, 255, 255, 255), 1f))
            g.DrawRectangle(edge, panel.X, panel.Y, panel.Width - 1, panel.Height - 1);

        var thumbRect = new Rectangle(panel.X + pad, panel.Y + pad, thumb0.Width, thumb0.Height);
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.DrawImage(thumb0, thumbRect);

        // 可见范围在整图里的比例
        float fx = (vis.X - imgRect.X) / (float)imgRect.Width;
        float fy = (vis.Y - imgRect.Y) / (float)imgRect.Height;
        float fw = vis.Width / (float)imgRect.Width;
        float fh = vis.Height / (float)imgRect.Height;
        var box = new RectangleF(thumbRect.X + fx * thumbRect.Width, thumbRect.Y + fy * thumbRect.Height,
                                 Math.Max(3f, fw * thumbRect.Width), Math.Max(3f, fh * thumbRect.Height));
        using (var fill = new SolidBrush(Color.FromArgb(40, 10, 132, 255)))
            g.FillRectangle(fill, box);
        using (var pen = new Pen(Color.FromArgb(235, 10, 132, 255), 1.5f))
            g.DrawRectangle(pen, box.X, box.Y, box.Width, box.Height);
    }

    // ---------- 缩放范围：和 mac 的 zoom(by:) 用同一套限制 ----------

    Screen HostScreen
    {
        get
        {
            try
            {
                return IsHandleCreated
                    ? Screen.FromPoint(ImageTopLeft)
                    : (Screen.FromPoint(Cursor.Position) ?? Screen.PrimaryScreen);
            }
            catch (Exception) { return Screen.PrimaryScreen; }
        }
    }

    /// <summary>mac：上限 = max(屏宽 × 2.5, 图宽 × 2)，下限是缩到 60px 宽</summary>
    float ClampZoom(float z)
    {
        double maxW = Math.Max(HostScreen.WorkingArea.Width * 2.5, img.Width * 2.0);
        double lo = 60.0 / img.Width;
        double hi = Math.Max(lo, maxW / img.Width);
        return (float)Math.Max(lo, Math.Min(hi, z));
    }

    /// <summary>mac 建窗时：只有比整块屏幕还大才等比缩进屏幕，正常截图是 1:1 原样贴</summary>
    void FitToScreen()
    {
        var wa = HostScreen.WorkingArea;
        double k = Math.Min(1.0, Math.Min((double)wa.Width / img.Width, (double)wa.Height / img.Height));
        if (k < 1.0) zoom = ClampZoom((float)(zoom * k));
    }

    /// <summary>当前显示为原图像素的百分之几（mac 角标同一口径：显示宽度 / 图片像素宽）</summary>
    int PercentNow => (int)Math.Round(zoom * 100);

    /// <summary>
    /// 尺寸/位置变了之后的统一收尾：重排 → 把锚点摆回去 → 重绘（缩略图跟着重算）→ 刷角标。
    /// 以前回写、撤销、滚轮、FitToScreen 四处各写一遍，刷新时机不一样，
    /// 出现过「角标写着 100% 但图已经缩到 60%」这种对不上账的情况，现在只有这一个入口。
    /// </summary>
    /// <param name="anchor">要钉住的图片左上角屏幕坐标</param>
    /// <param name="reason">写进日志的原因，真机上用来对账</param>
    void AfterGeometryChange(Point anchor, string reason)
    {
        LayoutNow();
        Location = new Point(anchor.X - Pad, anchor.Y - Pad);
        Render();
        ZoomBadge.Show(PercentNow, new Rectangle(ImageTopLeft, ImageSize));

        var after = ImageTopLeft;
        double shownVsPx = img.Width > 0 ? ImageSize.Width / (double)img.Width : 0;
        CrashLog.Note("贴图几何变化 · " + reason
                      + " · 锚点 " + anchor.X + "," + anchor.Y + " → " + after.X + "," + after.Y
                      + "（" + (after == anchor ? "不变" : "被移动") + "）"
                      + " · 缩放 " + PercentNow + "%（实测宽度比 " + Math.Round(shownVsPx * 100)
                      + "%）· 图片 " + img.Width + "×" + img.Height
                      + " · 显示 " + ImageSize.Width + "×" + ImageSize.Height);
    }

    /// <summary>在图片外侧画一圈渐变阴影（下偏移一点，像被光照着）</summary>
    static void DrawShadow(Graphics g, Rectangle rect)
    {
        const int dy = 6;
        var baseRect = new Rectangle(rect.X, rect.Y + dy, rect.Width, rect.Height);
        for (int i = ShadowPad; i >= 1; i--)
        {
            double t = 1.0 - i / (double)ShadowPad;
            int alpha = (int)(70 * Math.Pow(t, 2.6));
            if (alpha <= 0) continue;
            using var pen = new Pen(Color.FromArgb(alpha, 0, 0, 0), 2f);
            var outer = Rectangle.Inflate(baseRect, i, i);
            g.DrawRectangle(pen, outer.X, outer.Y, outer.Width - 1, outer.Height - 1);
        }
    }

    // ---------- 跨屏 ----------

    const int WM_DPICHANGED = 0x02E0;

    /// <summary>
    /// 拖到缩放比例不同的另一块屏时，系统会发 WM_DPICHANGED 并建议一个新矩形。
    /// 贴图是按图片像素画的，跟着系统缩放会突然变大变小，所以这里无视建议矩形，
    /// 只把"图片左上角"钉住（换屏前在哪就还在哪），重新按自己的像素尺寸铺一遍。
    /// </summary>
    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_DPICHANGED)
        {
            // 换屏只钉左上角重排；不动角标（跨屏时角标会闪）
            var anchor = ImageTopLeft;
            LayoutNow();
            Location = new Point(anchor.X - Pad, anchor.Y - Pad);
            Render();
            return;
        }
        base.WndProc(ref m);
    }

    /// <summary>
    /// 整张贴图被拖到所有屏幕之外时，拽回离它最近的那块屏，避免"找不回来"。
    /// 口径与 mac 1.11.9 的 keepOnScreenIfNeeded 一致：只要和任意一块屏还有一丝相交就不动
    /// （拼屏边界上横跨两屏的贴图不会被误拽）；真要拽时只把一头拉回可见区、留 40px 露在外面，
    /// 保持"贴着边缘"的姿态而不是弹到屏幕中央。拖动途中不纠正，由 OnMouseUp 调用。
    /// </summary>
    void KeepOnScreen()
    {
        var r = new Rectangle(ImageTopLeft, ImageSize);
        var screens = Screen.AllScreens;
        if (screens.Length == 0) return;
        if (screens.Any(sc => sc.WorkingArea.IntersectsWith(r))) return;

        Screen best = screens[0];
        long bestDist = long.MaxValue;
        foreach (var sc in screens)
        {
            var wa = sc.WorkingArea;
            long dx = Math.Max(0, Math.Max(wa.Left - r.Right, r.Left - wa.Right));
            long dy = Math.Max(0, Math.Max(wa.Top - r.Bottom, r.Top - wa.Bottom));
            long d = dx * dx + dy * dy;
            if (d < bestDist) { bestDist = d; best = sc; }
        }
        const int keep = 40;
        var w = best.WorkingArea;
        // 这组 Max/Min 在「图比屏还宽/高」时也成立：右甩落在 w.Right-keep、左甩落在 w.Left-Width+keep，
        // 两种极端下都恰好留 40px 可见（离线验算 /tmp/keepcheck，8 个用例全 OK）。
        int x = Math.Max(w.Left - r.Width + keep, Math.Min(w.Right - keep, r.X));
        int y = Math.Max(w.Top - r.Height + keep, Math.Min(w.Bottom - keep, r.Y));
        if (x == r.X && y == r.Y) return;   // 已经能看见，不动也不记日志

        Location = new Point(x - Pad, y - Pad);
        Render();
        CrashLog.Note("贴图被拽回屏内 · 从 " + r.X + "," + r.Y + " 到 " + x + "," + y
                      + " · 屏 " + best.DeviceName);
    }

    // ---------- 交互 ----------

    protected override void OnMouseEnter(EventArgs e)
    {
        base.OnMouseEnter(e);
        hovering = true;
        SetCursor(dragging ? Cursors.SizeAll : Cursors.Hand);   // 进窗先纠一次，别等用户动鼠标
        Render();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (!dragging) SetCursor(Cursors.Hand);
        hovering = false;
        Render();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button == MouseButtons.Left)
        {
            dragging = true;
            dragFrom = Cursor.Position;
            SetCursor(Cursors.SizeAll);
        }
        else if (e.Button == MouseButtons.Right)
        {
            ShowMenu(e.Location);
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        // 分层窗口下系统会时不时把光标重置成箭头（尤其是鼠标刚进窗、或跨屏换了 DPI），
        // 所以每次移动都顺手纠一次，不指望一次设置能一直生效。
        SetCursor(dragging ? Cursors.SizeAll : Cursors.Hand);
        if (dragging)
        {
            var now = Cursor.Position;
            Location = new Point(Location.X + now.X - dragFrom.X, Location.Y + now.Y - dragFrom.Y);
            Render();
            ZoomBadge.HideNow();      // 拖的时候别留着缩放角标
            dragFrom = now;
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (!dragging) return;
        dragging = false;
        SetCursor(Cursors.Hand);
        KeepOnScreen();
    }

    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        base.OnMouseDoubleClick(e);
        if (e.Button == MouseButtons.Left) Close();
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        var cursor = Cursor.Position;
        var topLeft = ImageTopLeft;
        var size = ImageSize;

        var relX = (cursor.X - topLeft.X) / (float)Math.Max(1, size.Width);
        var relY = (cursor.Y - topLeft.Y) / (float)Math.Max(1, size.Height);

        zoom = ClampZoom(zoom * (e.Delta > 0 ? 1.1f : 0.9f));

        // 让鼠标下的那个点保持不动：先算出新图的左上角，再交给统一收尾
        var nextSize = new Size(Math.Max(8, (int)(img.Width * zoom)), Math.Max(8, (int)(img.Height * zoom)));
        var nextTopLeft = new Point((int)(cursor.X - relX * nextSize.Width),
                                    (int)(cursor.Y - relY * nextSize.Height));
        AfterGeometryChange(nextTopLeft, "滚轮缩放");
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode == Keys.Escape) { Close(); return; }
        if (e.KeyCode == Keys.Space) { EditThis(); return; }
        if (e.Control && e.KeyCode == Keys.Z) { UndoEdit(); return; }
        if (e.Control && e.KeyCode == Keys.C) { Native.SetClipboardImage(img); return; }
        if (e.Control && e.KeyCode == Keys.S) { SaveAs(); return; }
    }

    /// <summary>全局阴影开关变了：没单独指定过的贴图跟着变，位置不动</summary>
    public static void RefreshGlobalShadow()
    {
        foreach (var p in All)
        {
            if (p.shadowOverride != null || p.IsDisposed) continue;
            var anchor = p.ImageTopLeft;
            p.LayoutNow();
            p.Location = new Point(anchor.X - p.Pad, anchor.Y - p.Pad);
            p.Render();
        }
    }

    bool editingThis;

    /// <summary>
    /// 空格：把这张贴图放回编辑状态（重新出标注工具栏），改完**原地换图**回来。
    /// 以前是"关掉旧窗 + 新建一个"，结果位置会跳、缩放会变、分组和阴影设置也有可能丢，
    /// 用户改两笔回来发现图挪了位置，只能再拖一遍——所以改成直接把新图塞回这张窗。
    /// </summary>
    void EditThis()
    {
        if (editingThis) return;
        editingThis = true;

        var source = (Bitmap)img.Clone();
        var pos = ImageTopLeft;          // 钉住"图片左上角"，回来就回这儿
        var rect = new Rectangle(pos.X, pos.Y, source.Width, source.Height);

        Hide();   // 编辑是全屏覆盖，不先藏起来会把自己也截进去
        CaptureForm.EditImage(source, rect, result =>
        {
            editingThis = false;
            try
            {
                if (result == null)   // 取消：原样退回来，别把贴图弄丢
                {
                    if (!IsDisposed)
                    {
                        Show();
                        LayoutNow();
                        Render();
                        Activate();
                    }
                    return;
                }
                ApplyEdit(result);
            }
            catch (Exception ex) { CrashLog.Report("贴图回写", ex, true); }
        });
    }

    /// <summary>
    /// 把编辑后的图换回这张贴图：图片左上角原地不动，缩放 / 分组 / 阴影 / 缩略图开关全部保持。
    /// 尺寸变了也不重新居中、不重新 FitToScreen —— 只把左上角钉住。这是"原地替换"的语义。
    /// </summary>
    /// <param name="remember">true = 把换下来的旧图存进一层撤销槽；撤销自己换图时传 false</param>
    void ApplyEdit(Bitmap next, bool remember = true)
    {
        if (IsDisposed) { next.Dispose(); return; }
        edited = true;

        var anchor = ImageTopLeft;
        var old = img;
        img = next;

        zoom = ClampZoom(zoom);
        AfterGeometryChange(anchor, "编辑回写");
        Show();
        Activate();
        BringToFront();

        if (old != null && !ReferenceEquals(old, next))
        {
            // 旧图别 Dispose，留作撤销；撤销槽里原本那张（更早的）这时才该扔
            if (remember) { undoImg?.Dispose(); undoImg = old; }
            else old.Dispose();
        }

        NotifyGroupsChanged();
        PersistEdited();
    }

    /// <summary>
    /// 把改过的画面写回这张贴图对应的历史文件：不然关掉之后「最近捕获」贴回来是没标注的原图。
    /// 写的是 PNG，和截屏历史同一格式、同一文件名，不新增文件。
    /// </summary>
    /// <summary>
    /// 「用原图替换这条历史」之后刷新画面：从历史文件重新读图，左上角钉住，
    /// 并把 edited / 撤销槽清干净 —— 这张图现在没有标注了。
    /// </summary>
    public void ReloadFromHistory()
    {
        if (IsDisposed || string.IsNullOrEmpty(HistoryPath) || !File.Exists(HistoryPath)) return;
        try
        {
            Bitmap next;
            using (var fs = new FileStream(HistoryPath, FileMode.Open, FileAccess.Read))
                next = new Bitmap(fs);
            var anchor = ImageTopLeft;
            var old = img;
            img = next;
            zoom = ClampZoom(zoom);
            AfterGeometryChange(anchor, "用原图替换");
            if (old != null && !ReferenceEquals(old, next)) old.Dispose();
            undoImg?.Dispose();
            undoImg = null;
            edited = false;
            originalBackedUp = true;   // 已经没有备份了，别再触发备份
            Invalidate();
            NotifyGroupsChanged();
        }
        catch (Exception ex) { CrashLog.Report("用原图替换", ex, true); }
    }

    /// <summary>这张图的历史文件已经是标注版：标注时别再备份原图</summary>
    public void SkipOriginalBackup() => originalBackedUp = true;

    void PersistEdited()
    {
        if (string.IsNullOrEmpty(HistoryPath)) return;
        try
        {
            // 第一次动笔：先把没改过的文件留一份，之后想找回原图才有得找
            if (!originalBackedUp)
            {
                Config.BackupOriginal(HistoryPath);
                originalBackedUp = true;
            }
            img.Save(HistoryPath, ImageFormat.Png);
            Config.MarkRecentEdited(HistoryPath);
            CrashLog.Note("贴图回写历史 · " + Path.GetFileName(HistoryPath));
        }
        catch (Exception ex) { CrashLog.Report("贴图回写历史", ex, true); }
    }

    /// <summary>
    /// Ctrl+Z：在「这次编辑后」和「上一次编辑前」的画面之间来回切。
    /// 只留一层是有意的——贴图是看东西用的，不是绘图软件，堆历史反而难找。
    /// </summary>
    void UndoEdit()
    {
        if (undoImg == null)
        {
            try
            {
                TipChip.Show("这张贴图还没有可撤销的编辑",
                             new Rectangle(ImageTopLeft, ImageSize), 2200);
            }
            catch (Exception) { }
            return;
        }
        var swapped = undoImg;
        undoImg = img;           // 记住当前这张，再按一次就换回来
        img = swapped;
        edited = true;
        // 不 Dispose：两张图现在都在手上（img / undoImg），下次回写时才回收更早的那张

        zoom = ClampZoom(zoom);
        AfterGeometryChange(ImageTopLeft, "撤销编辑");
        Show();
        Activate();
        BringToFront();

        try
        {
            TipChip.Show("已退回上一次编辑 · 再按 Ctrl+Z 可换回来",
                         new Rectangle(ImageTopLeft, ImageSize), 2600);
        }
        catch (Exception) { }

        PersistEdited();
    }

    void SetShadow(bool? value)
    {
        var anchor = ImageTopLeft;
        shadowOverride = value;
        LayoutNow();
        Location = new Point(anchor.X - Pad, anchor.Y - Pad);
        Render();
    }

    void ShowMenu(Point at)
    {
        var menu = new ContextMenuStrip();
        menu.Items.Add("复制（Ctrl+C）", null, (s, e) => Native.SetClipboardImage(img));
        menu.Items.Add("保存为 PNG…", null, (s, e) => SaveAs());
        menu.Items.Add("编辑这张（空格）", null, (s, e) => EditThis());
        var undoItem = new ToolStripMenuItem("退回上一次编辑（Ctrl+Z）")
        {
            Enabled = undoImg != null
        };
        undoItem.Click += (s, e) => UndoEdit();
        menu.Items.Add(undoItem);
        menu.Items.Add(new ToolStripSeparator());

        var zoomItem = new ToolStripMenuItem("缩放 " + PercentNow + "%（滚轮缩放）") { Enabled = false };
        menu.Items.Add(zoomItem);
        var miniItem = new ToolStripMenuItem("显示缩略图（图比屏幕大时，悬停出现）") { Checked = Config.PinMinimap };
        miniItem.Click += (s, e) =>
        {
            Config.PinMinimap = !Config.PinMinimap;
            Config.Save();
            Render();
        };
        menu.Items.Add(miniItem);
        menu.Items.Add(new ToolStripSeparator());

        var shadow = new ToolStripMenuItem("这张贴图显示阴影") { Checked = Shadow };
        shadow.Click += (s, e) => SetShadow(!Shadow);
        menu.Items.Add(shadow);

        var follow = new ToolStripMenuItem("跟随全局设置（" + (Config.PinShadow ? "显示" : "不显示") + "）")
        {
            Checked = shadowOverride == null
        };
        follow.Click += (s, e) => SetShadow(null);
        menu.Items.Add(follow);

        int other = 1 - Group;
        var move = new ToolStripMenuItem("移到第 " + (other + 1) + " 组（当前第 " + (Group + 1) + " 组，共 "
                                         + All.Count(x => !x.IsDisposed && x.Group == Group) + " 张）");
        move.Click += (s, e) =>
        {
            MoveToOtherGroup();
            if (Group != CurrentGroup)
                Notify?.Invoke("已移到第 " + (Group + 1) + " 组，按 Ctrl+F3 切过去看");
        };
        menu.Items.Add(move);

        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("关闭这张（Esc / 双击）", null, (s, e) => Close());
        menu.Items.Add("关闭全部贴图", null, (s, e) => CloseAll());
        menu.Show(this, at);
    }

    void SaveAs()
    {
        using var dlg = new SaveFileDialog
        {
            Filter = "PNG 图片|*.png",
            FileName = "SnipSpot-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".png"
        };
        SaveDir.Apply(dlg, Environment.GetFolderPath(Environment.SpecialFolder.MyPictures));
        if (dlg.ShowDialog() == DialogResult.OK)
        {
            img.Save(dlg.FileName, ImageFormat.Png);
            SaveDir.Note(dlg.FileName);
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        // 关掉之前把「贴在哪、缩放多少」记到历史里，下次「最近捕获」原样贴回（和 mac 的 PinRecords 同一套语义）
        if (!string.IsNullOrEmpty(HistoryPath))
        {
            if (edited) PersistEdited();
            try { Config.RecordRecent(HistoryPath, Location.X + Pad, Location.Y + Pad, zoom); }
            catch (Exception) { }
        }
        mini?.Dispose();
        mini = null;
        undoImg?.Dispose();
        undoImg = null;
        All.Remove(this);
        NotifyGroupsChanged();
        base.OnClosed(e);
    }

    /// <summary>切到另一组：本组显示、另一组隐藏</summary>
    public static int SwitchGroup() => SwitchTo(1 - CurrentGroup);

    /// <summary>切到指定组（0/1）：本组显示、另一组隐藏</summary>
    public static int SwitchTo(int group)
    {
        CurrentGroup = group == 1 ? 1 : 0;
        foreach (var p in All)
        {
            if (p.IsDisposed) continue;
            p.hiddenAll = false;                  // 换组会取消「隐藏所有」，和 mac swap 时一致
            if (p.Group == CurrentGroup) p.Show();
            else p.Hide();
        }
        NotifyGroupsChanged();
        return CurrentGroup;
    }

    /// <summary>把这张贴图挪到另一组；挪完它就不在当前组里了，直接收起来</summary>
    void MoveToOtherGroup()
    {
        Group = 1 - Group;
        if (Group != CurrentGroup) Hide();
        NotifyGroupsChanged();
    }

    static void CloseAll()
    {
        foreach (var p in All.ToList())
            if (!p.IsDisposed) p.Close();
    }

    public static int ToggleAll()
    {
        if (All.Count == 0) return 0;
        bool anyVisible = All.Any(p => p.Visible && !p.hiddenAll);
        foreach (var p in All)
        {
            p.hiddenAll = anyVisible;
            if (anyVisible) p.Hide(); else p.Show();
        }
        return All.Count;
    }
}