using System.Drawing.Drawing2D;

namespace SnipSpot;

/// <summary>框选 + 标注覆盖层（每块屏幕一个）</summary>
class CaptureForm : Form
{
    public static readonly List<CaptureForm> Open = new List<CaptureForm>();
    public static Action<string> Toast;
    /// <summary>「截屏并自动复制」用的单次开关，用完复位</summary>
    public static bool OneShotCopy;
    /// <summary>框完直接弹「另存为」，不进工具栏（Shift+F1）</summary>
    public static bool OneShotSave;
    /// <summary>「把贴图放回编辑状态」用的三个状态：源图、它在屏幕上的位置、结束回调</summary>
    public static Bitmap EditSource;
    public static Rectangle EditRect = Rectangle.Empty;
    public static Action<Bitmap> EditDone;

    /// <summary>设置后：框完不进编辑，直接把图交出去（OCR 用）</summary>
    public static Action<Bitmap, Rectangle> OnCommit;

    /// <summary>框完就交出去的场景（OCR / 录制）想换掉底部的提示文案，就写这里</summary>
    public static string HandoffHint;
    /// <summary>「捕获上次区域」用：预先框好这块（屏幕绝对坐标），跳过框选</summary>
    public static Rectangle PresetAbsolute = Rectangle.Empty;

    readonly Rectangle virtualRect;   // 整个虚拟桌面（物理像素）
    readonly Bitmap shot;

    bool selecting = true;
    Rectangle sel;
    Point dragStart;
    bool draggingSel;

    readonly List<Annotation> anns = new List<Annotation>();
    Tool tool = Tool.Rect;
    int colorIndex = 0;
    int lineWidth = 3;               // 矩形 / 椭圆 / 箭头 / 画笔的线宽
    int mosaicGrain = 14;            // 马赛克颗粒（每个块的边长）
    int hlWidth = 18;                // 高亮（马克笔）粗细
    int fontSize = 18;               // 文字字号
    string fontName = "";            // 文字字体，空串 = 默认（微软雅黑）
    Annotation drafting;
    bool annotating;

    int handle = -1;
    Rectangle handleBase;
    Point handleGrab;               // 按下点到把手中心的偏移，拖动时保证不跳
    bool movingSel;
    Point moveFrom;
    Rectangle moveBase;

    Rectangle toolbarRect;
    readonly List<(Rectangle rect, int action)> toolbarItems = new List<(Rectangle, int)>();

    // 参数条（粗细 / 字号 / 字体）
    Rectangle paramRect, paramTrack, paramValueRect, paramFontRect, paramStyleRect, paramHeadRect;
    Rectangle flashRect = Rectangle.Empty;
    int flashTicks;
    System.Windows.Forms.Timer flashTimer;
    LineStyle lineStyle = LineStyle.Solid;
    ArrowHead arrowHead = ArrowHead.End;
    bool draggingParam;
    bool toolbarHidden;
    /// <summary>工具栏 / 参数条的缩放（设置里可调，高分屏看着太小就调大）</summary>
    static float UI => Math.Max(0.75f, Math.Min(1.5f, Config.ToolbarScale));
    /// <summary>工具栏绘制用的是放大后的坐标系，命中测试要把鼠标点换算回去</summary>
    static Point ToUI(Point p) => new Point((int)Math.Round(p.X / UI), (int)Math.Round(p.Y / UI));
    int BaseW => (int)Math.Round(Width / UI);
    int BaseH => (int)Math.Round(Height / UI);
    Bitmap frozen;                 // 冻结底图：第一条标注落下时锁住，之后屏幕新内容不再进来
    int hovered = -1;

    TextBox textBox;
    Point textAnchor;

    // 尺寸角标：点数字可改精确尺寸，右边小锁锁定宽高比
    TextBox sizeBox;
    bool editingWidth = true;
    Rectangle sizeChipRect, sizeWidthRect, sizeHeightRect, sizeLockRect;
    bool lockAspect;
    float lockedAspect = 1f;

    // 放大镜 + 取色
    const int LoupeCells = 17;      // 取样 17×17 像素
    const int LoupeCellPx = 11;     // 每个像素放大到 11
    const int LoupeSize = LoupeCells * LoupeCellPx;
    Point cursorPos;
    bool cursorValid;
    bool loupeOn = true;            // 按住 Alt 临时关掉

    // 悬停识别：窗口 / 整屏 / 自由框选 三种模式（Tab 切换）
    public enum HoverMode { Window, Display, Free }
    HoverMode hoverMode = HoverMode.Window;
    Rectangle hoverRect = Rectangle.Empty;
    bool pendingPick;

    // 图层面板（标注列表）
    bool layersOpen;
    Rectangle layersPanelRect;
    readonly List<(Rectangle rect, int action, int index)> layersHit = new List<(Rectangle, int, int)>();

    // 标注选中 / 拖动
    int selectedAnn = -1;
    bool movingAnn;
    Point annFrom;

    public CaptureForm()
    {
        // 一个窗口盖住所有屏幕，坐标始终在同一个物理像素空间里，混合缩放也不会错位
        virtualRect = Native.VirtualScreen;
        shot = new Bitmap(Math.Max(1, virtualRect.Width), Math.Max(1, virtualRect.Height));
        using (var g = Graphics.FromImage(shot))
        {
            // 逐屏拷贝：混合 DPI 时比一次性拷整个虚拟桌面稳
            foreach (var sc in Screen.AllScreens)
            {
                var dest = new Point(sc.Bounds.X - virtualRect.X, sc.Bounds.Y - virtualRect.Y);
                try { g.CopyFromScreen(sc.Bounds.Location, dest, sc.Bounds.Size, CopyPixelOperation.SourceCopy); }
                catch (Exception) { }
            }
        }

        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        Bounds = virtualRect;
        TopMost = true;
        ShowInTaskbar = false;
        DoubleBuffered = true;
        KeyPreview = true;
        Cursor = Cursors.Cross;
        BackColor = Color.Black;

        if (EditSource != null)
        {
            var local = new Rectangle(EditRect.X - virtualRect.X, EditRect.Y - virtualRect.Y,
                                      EditSource.Width, EditSource.Height);
            local.Intersect(ClientRectangle);
            if (local.Width > 8 && local.Height > 8)
            {
                using (var g = Graphics.FromImage(shot))
                    g.DrawImage(EditSource, local);
                sel = local;
                selecting = false;
                modeEditing = true;
            }
        }

        if (!PresetAbsolute.IsEmpty)
        {
            var local = new Rectangle(PresetAbsolute.X - virtualRect.X, PresetAbsolute.Y - virtualRect.Y,
                                      PresetAbsolute.Width, PresetAbsolute.Height);
            local.Intersect(ClientRectangle);
            if (local.Width > 20 && local.Height > 20)
            {
                sel = local;
                selecting = false;
            }
        }

        Open.Add(this);
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        if (selecting) UpdateHover(PointToClient(Cursor.Position));
        if (!selecting && sel.Width > 1)
        {
            LayoutToolbar();
            Focus();
            Invalidate();
        }
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        // 跨屏拖动时系统会想改窗口大小，这里按物理像素恢复，保证 1:1
        Bounds = virtualRect;
        Invalidate();
    }

    protected override void OnClosed(EventArgs e)
    {
        Open.Remove(this);
        if (Open.Count == 0)
        {
            OnCommit = null;
            HandoffHint = null;
            // 编辑贴图时中途关掉（Esc）：按原样贴回去，不能把贴图弄丢
            if (EditDone != null)
            {
                var restore = EditDone;
                EditDone = null;
                try { restore(EditSource); } catch (Exception) { }
            }
            EditSource = null;
            EditRect = Rectangle.Empty;
        }
        base.OnClosed(e);
    }

    // ---------- 绘制 ----------

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.InterpolationMode = InterpolationMode.NearestNeighbor;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        g.DrawImage(shot, ClientRectangle);

        if (selecting)
        {
            var preview = hoverRect.IsEmpty ? sel : hoverRect;
            using (var dim = new SolidBrush(Color.FromArgb(95, 0, 0, 0)))
                g.FillRectangle(dim, ClientRectangle);
            if (preview.Width > 1 && preview.Height > 1)
            {
                g.DrawImage(shot, preview, preview, GraphicsUnit.Pixel);
                using var pen = new Pen(Color.FromArgb(0, 150, 255), 1.5f);
                g.DrawRectangle(pen, preview);
                DrawSizeChip(g, preview);
            }
            DrawHint(g);
            DrawLoupe(g);
            return;
        }

        using (var dim = new SolidBrush(Color.FromArgb(115, 0, 0, 0)))
        {
            g.FillRectangle(dim, new Rectangle(0, 0, Width, sel.Top));
            g.FillRectangle(dim, new Rectangle(0, sel.Bottom, Width, Height - sel.Bottom));
            g.FillRectangle(dim, new Rectangle(0, sel.Top, sel.Left, sel.Height));
            g.FillRectangle(dim, new Rectangle(sel.Right, sel.Top, Width - sel.Right, sel.Height));
        }

        var clip = g.Clip;
        g.SetClip(sel, CombineMode.Intersect);
        {
            var list = new List<Annotation>(anns);
            if (drafting != null) list.Add(drafting);
            if (frozen != null)
            {
                // 有标注后底图就是这张冻结图：拖动时是"这张图"在动，屏幕新内容不再进来。
                // 马赛克取样也换到冻结图上，所以把坐标系平移到选区原点再画。
                g.DrawImage(frozen, sel);
                var st = g.Save();
                g.TranslateTransform(sel.X, sel.Y);
                var shifted = Renderer.Shifted(list, -sel.X, -sel.Y);
                Renderer.Draw(g, shifted, frozen, new Rectangle(0, 0, frozen.Width, frozen.Height));
                g.Restore(st);
            }
            else
            {
                Renderer.Draw(g, list, shot, sel);
            }
        }
        g.Clip = clip;

        using (var pen = new Pen(Color.FromArgb(0, 150, 255), 1.5f))
            g.DrawRectangle(pen, sel);
        DrawSelectedAnn(g);
        DrawFlash(g);
        DrawHandles(g);
        DrawSizeChip(g, sel);
        DrawMovePill(g);
        if (!toolbarHidden)
        {
            var st = g.Save();
            g.ScaleTransform(UI, UI);
            DrawToolbar(g);
            DrawParamBar(g);
            g.Restore(st);
        }
        if (!toolbarHidden && layersOpen) DrawLayers(g);
        else DrawHiddenHint(g);
    }

    void DrawHint(Graphics g)
    {
        var text = HandoffHint ?? (hoverMode == HoverMode.Window
            ? "悬停选中窗口，单击即截 · 按住拖动可自由框选 · Tab 切换模式 · Esc 取消"
            : hoverMode == HoverMode.Display
                ? "单击截整个屏幕 · 按住拖动可自由框选 · Tab 切换模式 · Esc 取消"
                : "拖动框选区域 · Tab 切到窗口识别 · Esc 取消 · 松开后进入标注");
        using var font = new Font("Microsoft YaHei UI", 12f, GraphicsUnit.Pixel);
        var size = g.MeasureString(text, font);
        var r = new RectangleF((Width - size.Width) / 2f - 12, 28, size.Width + 24, size.Height + 10);
        using var bg = new SolidBrush(Color.FromArgb(190, 0, 0, 0));
        g.FillRectangle(bg, r);
        using var fg = new SolidBrush(Color.White);
        g.DrawString(text, font, fg, r.X + 12, r.Y + 5);
    }

    void DrawHiddenHint(Graphics g)
    {
        var text = "空格 显示工具栏";
        using var font = new Font("Microsoft YaHei UI", 11f, GraphicsUnit.Pixel);
        var size = g.MeasureString(text, font);
        var r = new RectangleF(sel.Left, sel.Bottom + 8, size.Width + 20, size.Height + 8);
        using var bg = new SolidBrush(Color.FromArgb(170, 0, 0, 0));
        g.FillRectangle(bg, r);
        using var fg = new SolidBrush(Color.FromArgb(220, 255, 255, 255));
        g.DrawString(text, font, fg, r.X + 10, r.Y + 4);
    }

    void DrawSelectedAnn(Graphics g)
    {
        if (selectedAnn < 0 || selectedAnn >= anns.Count) return;
        var b = Renderer.Bounds(anns[selectedAnn]);
        if (b.Width <= 0 || b.Height <= 0) return;
        var r = Rectangle.Inflate(b, 4, 4);
        using var pen = new Pen(Color.FromArgb(220, 0, 150, 255), 1.4f) { DashStyle = DashStyle.Dash };
        g.DrawRectangle(pen, r);
    }

    // ---------- 撤销 / 重做：整张标注列表的快照栈 ----------

    const int UndoLimit = 60;
    readonly List<List<Annotation>> undoStack = new List<List<Annotation>>();
    readonly List<List<Annotation>> redoStack = new List<List<Annotation>>();

    bool CanUndo => undoStack.Count > 0;
    bool CanRedo => redoStack.Count > 0;

    List<Annotation> Snapshot() => anns.ConvertAll(a => a.Clone());

    /// <summary>动手之前先记一张快照。连续调同一项（拖滑杆那种）由调用方自己合并成一次。</summary>
    void PushUndo()
    {
        undoStack.Add(Snapshot());
        if (undoStack.Count > UndoLimit) undoStack.RemoveAt(0);
        redoStack.Clear();
    }

    void Undo()
    {
        if (!CanUndo) return;
        redoStack.Add(Snapshot());
        var snap = undoStack[undoStack.Count - 1];
        undoStack.RemoveAt(undoStack.Count - 1);
        RestoreSnapshot(snap);
    }

    void Redo()
    {
        if (!CanRedo) return;
        undoStack.Add(Snapshot());
        if (undoStack.Count > UndoLimit) undoStack.RemoveAt(0);
        var snap = redoStack[redoStack.Count - 1];
        redoStack.RemoveAt(redoStack.Count - 1);
        RestoreSnapshot(snap);
    }

    void RestoreSnapshot(List<Annotation> snap)
    {
        if (textBox != null) CancelText();
        drafting = null;
        annotating = false;
        anns.Clear();
        foreach (var a in snap) anns.Add(a.Clone());
        selectedAnn = -1;
        if (anns.Count > 0) LockFrozen(); else ReleaseFrozen();
        LayoutParamBar();
        Invalidate();
    }

    /// <summary>鼠标旁的 8×（实际 11×）放大镜：像素坐标 + 色值，按 C 复制</summary>
    void DrawLoupe(Graphics g)
    {
        if (!loupeOn || !cursorValid) return;
        if (cursorPos.X < 0 || cursorPos.Y < 0 || cursorPos.X >= Width || cursorPos.Y >= Height) return;

        int cx = Math.Min(Math.Max(cursorPos.X, LoupeCells / 2), Math.Max(LoupeCells / 2, shot.Width - LoupeCells / 2 - 1));
        int cy = Math.Min(Math.Max(cursorPos.Y, LoupeCells / 2), Math.Max(LoupeCells / 2, shot.Height - LoupeCells / 2 - 1));
        var src = new Rectangle(cx - LoupeCells / 2, cy - LoupeCells / 2, LoupeCells, LoupeCells);
        if (src.Right > shot.Width || src.Bottom > shot.Height || src.X < 0 || src.Y < 0) return;

        const int textH = 40;
        int boxW = LoupeSize + 2;
        int boxH = LoupeSize + textH + 2;
        int bx = cursorPos.X + 26;
        int by = cursorPos.Y + 26;
        if (bx + boxW > Width - 4) bx = cursorPos.X - boxW - 26;
        if (by + boxH > Height - 4) by = cursorPos.Y - boxH - 26;
        bx = Math.Max(4, Math.Min(bx, Width - boxW - 4));
        by = Math.Max(4, Math.Min(by, Height - boxH - 4));

        Color sampled;
        try { sampled = shot.GetPixel(cursorPos.X, cursorPos.Y); }
        catch (Exception) { return; }

        var outer = new Rectangle(bx, by, boxW, boxH);
        using (var bg = new SolidBrush(Color.FromArgb(235, 26, 26, 28)))
            g.FillRectangle(bg, outer);

        var oldInterp = g.InterpolationMode;
        var oldOffset = g.PixelOffsetMode;
        g.InterpolationMode = InterpolationMode.NearestNeighbor;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        var dst = new Rectangle(bx + 1, by + 1, LoupeSize, LoupeSize);
        g.DrawImage(shot, dst, src, GraphicsUnit.Pixel);
        g.InterpolationMode = oldInterp;
        g.PixelOffsetMode = oldOffset;

        // 网格
        using (var grid = new Pen(Color.FromArgb(38, 255, 255, 255), 1f))
        {
            for (int i = 1; i < LoupeCells; i++)
            {
                int gx = dst.X + i * LoupeCellPx;
                int gy = dst.Y + i * LoupeCellPx;
                g.DrawLine(grid, gx, dst.Top, gx, dst.Bottom);
                g.DrawLine(grid, dst.Left, gy, dst.Right, gy);
            }
        }
        // 中心像素高亮
        var center = new Rectangle(dst.X + (LoupeCells / 2) * LoupeCellPx, dst.Y + (LoupeCells / 2) * LoupeCellPx,
                                   LoupeCellPx, LoupeCellPx);
        using (var mark = new Pen(Color.FromArgb(255, 255, 255), 2f))
            g.DrawRectangle(mark, center);
        using (var cross = new Pen(Color.FromArgb(220, 0, 150, 255), 1f))
        {
            g.DrawLine(cross, dst.Left, dst.Top + LoupeSize / 2, dst.Right, dst.Top + LoupeSize / 2);
            g.DrawLine(cross, dst.Left + LoupeSize / 2, dst.Top, dst.Left + LoupeSize / 2, dst.Bottom);
        }

        // 底部：色块 + 色值 + 坐标
        var swatch = new Rectangle(bx + 8, by + LoupeSize + 9, 22, 22);
        using (var sb = new SolidBrush(sampled))
            g.FillRectangle(sb, swatch);
        using (var sp = new Pen(Color.FromArgb(120, 255, 255, 255), 1f))
            g.DrawRectangle(sp, swatch);

        var hex = "#" + sampled.R.ToString("X2") + sampled.G.ToString("X2") + sampled.B.ToString("X2");
        using var mono = new Font("Consolas", 13f, GraphicsUnit.Pixel);
        using var small = new Font("Consolas", 11f, GraphicsUnit.Pixel);
        using var white = new SolidBrush(Color.White);
        using var gray = new SolidBrush(Color.FromArgb(160, 255, 255, 255));
        g.DrawString(hex, mono, white, swatch.Right + 8, by + LoupeSize + 8);
        g.DrawString(cursorPos.X + ", " + cursorPos.Y + "   C 复制色值", small, gray,
                     swatch.Right + 8, by + LoupeSize + 24);
    }

    void DrawSizeChip(Graphics g, Rectangle r)
    {
        var wText = r.Width.ToString();
        var hText = r.Height.ToString();
        using var font = new Font("Consolas", 12f, GraphicsUnit.Pixel);
        using var fg = new SolidBrush(Color.White);
        using var dim = new SolidBrush(Color.FromArgb(150, 255, 255, 255));

        var wSize = g.MeasureString(wText, font);
        var sepSize = g.MeasureString(" × ", font);
        var hSize = g.MeasureString(hText, font);

        const int padX = 7, lockW = 24;
        int chipH = (int)Math.Max(wSize.Height, hSize.Height) + 8;
        int chipW = padX * 2 + (int)wSize.Width + (int)sepSize.Width + (int)hSize.Width + lockW;
        int x = Math.Max(2, Math.Min(r.Left, Width - chipW - 2));
        int y = Math.Max(2, r.Top - chipH - 10);
        sizeChipRect = new Rectangle(x, y, chipW, chipH);

        using (var bg = new SolidBrush(Color.FromArgb(212, 0, 0, 0)))
            g.FillRectangle(bg, sizeChipRect);

        int cx = x + padX;
        int ty = y + 4;
        sizeWidthRect = new Rectangle(cx - 3, y, (int)wSize.Width + 6, chipH);
        g.DrawString(wText, font, fg, cx, ty);
        cx += (int)wSize.Width;

        g.DrawString(" × ", font, dim, cx, ty);
        cx += (int)sepSize.Width;

        sizeHeightRect = new Rectangle(cx - 3, y, (int)hSize.Width + 6, chipH);
        g.DrawString(hText, font, fg, cx, ty);

        // 右边的小锁
        sizeLockRect = new Rectangle(sizeChipRect.Right - lockW, y, lockW, chipH);
        DrawLock(g, new Rectangle(sizeLockRect.X + lockW / 2 - 6, sizeLockRect.Y + chipH / 2 - 7, 12, 14),
                 lockAspect);
    }

    static void DrawLock(Graphics g, Rectangle box, bool locked)
    {
        var color = locked ? Color.FromArgb(255, 186, 66) : Color.FromArgb(150, 255, 255, 255);
        using var pen = new Pen(color, 1.4f);
        using var brush = new SolidBrush(color);
        var body = new Rectangle(box.X + 1, box.Y + 6, box.Width - 3, box.Height - 7);
        g.FillRectangle(brush, body);
        // 锁梁
        var shackle = new Rectangle(box.X + 3, box.Y + 1, box.Width - 7, 9);
        g.DrawArc(pen, shackle, 180, 180);
        if (!locked)
        {
            using var bgBrush = new SolidBrush(Color.FromArgb(212, 0, 0, 0));
            g.FillRectangle(bgBrush, new Rectangle(shackle.X, shackle.Y + 5, shackle.Width, 4));
        }
    }

    static readonly int[] HandleDirs = { -1, -1, 0, -1, 1, -1, -1, 0, 1, 0, -1, 1, 0, 1, 1, 1 };

    void DrawHandles(Graphics g)
    {
        if (frozen != null) return;   // 底图锁住后不给把手（拉了会和标注错位）
        using var brush = new SolidBrush(Color.White);
        using var pen = new Pen(Color.FromArgb(0, 150, 255), 1.2f);
        for (int i = 0; i < 8; i++)
        {
            var c = HandleCenter(i);
            var rect = new Rectangle(c.X - 4, c.Y - 4, 8, 8);
            g.FillRectangle(brush, rect);
            g.DrawRectangle(pen, rect);
        }
    }

    Point HandleCenter(int i)
    {
        int x = HandleDirs[i * 2], y = HandleDirs[i * 2 + 1];
        return new Point(
            x < 0 ? sel.Left : x > 0 ? sel.Right : sel.Left + sel.Width / 2,
            y < 0 ? sel.Top : y > 0 ? sel.Bottom : sel.Top + sel.Height / 2);
    }

    int HitHandle(Point p)
    {
        // 底图锁住后框就是一整张图，拉伸会把图和标注拉错位，不再给边角手柄
        if (frozen != null) return -1;
        for (int i = 0; i < 8; i++)
        {
            var c = HandleCenter(i);
            if (Math.Abs(p.X - c.X) <= 7 && Math.Abs(p.Y - c.Y) <= 7) return i;
        }
        return -1;
    }

    Rectangle MovePillRect()
    {
        int w = 46, h = 20;
        int cx = sel.Left + sel.Width / 2;
        return new Rectangle(cx - w / 2, Math.Max(2, sel.Top - h - 34), w, h);
    }

    void DrawMovePill(Graphics g)
    {
        var r = MovePillRect();
        using (var bg = new SolidBrush(Color.FromArgb(170, 0, 0, 0)))
            g.FillRectangle(bg, r);
        using var font = new Font("Microsoft YaHei UI", 12f, GraphicsUnit.Pixel);
        using var fg = new SolidBrush(Color.White);
        var size = g.MeasureString("拖动", font);
        g.DrawString("拖动", font, fg, r.X + (r.Width - size.Width) / 2, r.Y + (r.Height - size.Height) / 2);
    }

    // ---------- 工具栏 ----------

    /// <summary>空格：收起/展开操作栏。底图一旦锁住（有标注）就不再换回屏幕内容；
    /// 没标注时拖动就是重新框一块（和按空格之前一致）。</summary>
    void ToggleToolbar()
    {
        if (textBox != null) CommitText();
        if (drafting != null) { drafting = null; annotating = false; }
        bool willHide = !toolbarHidden;
        if (toolbarHidden) LayoutToolbar();          // 展开：底图照旧锁着
        else LockFrozen();                            // 收起时补一次（标注可能是在工具栏可见时画的）
        toolbarHidden = !toolbarHidden;
        Invalidate();

        // 收起时给一句反馈：按空格是想「先看看图」，得知道标注没丢、底图已经定住。
        // 文案与 mac 1.11.11 逐字一致（CollapseHint 里写着）。
        if (willHide)
        {
            try { TipChip.Show(CollapseHint(), sel, 2600); } catch (Exception) { }
        }
    }

    /// <summary>空格收起操作栏时那句话。抽出来与 mac 的 collapseMessage() 对齐，也便于核对。</summary>
    string CollapseHint()
    {
        if (anns.Count == 0) return "已收起操作栏 · 拖动可重新框选";
        return "已保留 " + anns.Count + " 笔标注 · 底图已定住 · 空格继续编辑";
    }

    /// <summary>把当前选区画面（不含标注）锁成底图</summary>
    void LockFrozen()
    {
        if (frozen != null || selecting || sel.Width < 5 || sel.Height < 5) return;
        if (anns.Count == 0) return;
        var bmp = new Bitmap(sel.Width, sel.Height);
        using (var g = Graphics.FromImage(bmp))
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.DrawImage(shot, new Rectangle(0, 0, bmp.Width, bmp.Height), sel, GraphicsUnit.Pixel);
        }
        frozen = bmp;
    }

    /// <summary>标注全撤掉就放掉底图，回到"拖动即重新框选"</summary>
    void ReleaseFrozen()
    {
        if (anns.Count > 0) return;
        frozen?.Dispose();
        frozen = null;
    }

    void LayoutToolbar()
    {
        toolbarItems.Clear();
        const int h = 44, btn = 32, gap = 4, dot = 18, colorCount = 8;
        int width = 12 + 8 * (btn + gap) + 8 + colorCount * 20 + 6 + 7 * (btn + gap) + 12;
        int physW = (int)Math.Round(width * UI), physH = (int)Math.Round(h * UI);
        int physY;
        if (sel.Bottom + physH + 12 < Height - 10) physY = sel.Bottom + 12;
        else physY = Math.Max(10, sel.Top - physH - 12);
        int physX = Math.Max(8, Math.Min(sel.Left + (sel.Width - physW) / 2, Width - physW - 8));
        // 绘制时整体乘了 UI，所以这里换算成基准坐标
        int y = (int)Math.Round(physY / UI);
        int x = (int)Math.Round(physX / UI);
        toolbarRect = new Rectangle(x, y, width, h);

        int cursor = x + 12;
        int by = y + (h - btn) / 2;
        for (int i = 0; i < 8; i++)
        {
            toolbarItems.Add((new Rectangle(cursor, by, btn, btn), i));
            cursor += btn + gap;
        }
        cursor += 8;
        int dy = y + (h - dot) / 2;
        for (int i = 0; i < colorCount; i++)
        {
            toolbarItems.Add((new Rectangle(cursor, dy, dot, dot), 10 + i));
            cursor += 20;
        }
        cursor += 6;
        for (int i = 0; i < 7; i++)
        {
            toolbarItems.Add((new Rectangle(cursor, by, btn, btn), 20 + i));
            cursor += btn + gap;
        }
        LayoutParamBar();
    }

    // ---------- 参数条：粗细 / 颗粒 / 字号 + 字体 ----------

    static readonly (string name, string family)[] FontChoices =
    {
        ("默认", ""),
        ("雅黑", "Microsoft YaHei UI"),
        ("黑体", "SimHei"),
        ("宋体", "SimSun"),
        ("楷体", "KaiTi"),
        ("等宽", "Consolas")
    };

    bool ParamVisible => !toolbarHidden && !selecting && tool != Tool.Number && toolbarRect.Width > 0;

    int ParamMin => tool switch { Tool.Mosaic => 4, Tool.Text => 10, Tool.Highlight => 4, _ => 1 };
    int ParamMax => tool switch { Tool.Mosaic => 48, Tool.Text => 72, Tool.Highlight => 60, _ => 20 };
    int ParamValue => tool switch
    {
        Tool.Mosaic => mosaicGrain,
        Tool.Text => Math.Max(10, fontSize),
        Tool.Highlight => hlWidth,
        _ => lineWidth
    };

    void LayoutParamBar()
    {
        paramRect = Rectangle.Empty;
        paramTrack = Rectangle.Empty;
        paramValueRect = Rectangle.Empty;
        paramFontRect = Rectangle.Empty;
        paramStyleRect = Rectangle.Empty;
        paramHeadRect = Rectangle.Empty;
        if (!ParamVisible) return;

        const int h = 38, pad = 12;
        bool isText = tool == Tool.Text;
        bool showStyle = tool == Tool.Rect || tool == Tool.Ellipse || tool == Tool.Arrow
                         || tool == Tool.Pen || tool == Tool.Highlight;
        bool showHead = tool == Tool.Arrow;
        int w = pad + 30 + 112 + 34 + (isText ? 108 : 0)
                + (showStyle ? 86 : 0) + (showHead ? 130 : 0) + pad;
        int y = toolbarRect.Bottom + 6;
        if (y + h > BaseH - 6) y = Math.Max(6, toolbarRect.Top - h - 6);
        int x = Math.Max(8, Math.Min(toolbarRect.X + (toolbarRect.Width - w) / 2, BaseW - w - 8));
        paramRect = new Rectangle(x, y, w, h);

        int cx = x + pad + 30;
        paramTrack = new Rectangle(cx, y + h / 2 - 9, 112, 18);
        cx += 116;
        paramValueRect = new Rectangle(cx, y + h / 2 - 9, 30, 18);
        cx += 34;
        if (isText) paramFontRect = new Rectangle(cx, y + h / 2 - 11, 100, 22);
        if (showStyle) { paramStyleRect = new Rectangle(cx, y + h / 2 - 11, 80, 22); cx += 86; }
        if (showHead) paramHeadRect = new Rectangle(cx, y + h / 2 - 11, 124, 22);
    }

    string ParamLabel => tool == Tool.Mosaic ? "颗粒" : tool == Tool.Highlight ? "粗细" : "粗细";

    /// <summary>当前这一笔该改哪个标注：优先选中的那一层，其次最后一个同类标注</summary>
    int ParamTarget()
    {
        if (selectedAnn >= 0 && selectedAnn < anns.Count && anns[selectedAnn].Kind == tool) return selectedAnn;
        for (int i = anns.Count - 1; i >= 0; i--)
            if (anns[i].Kind == tool) return i;
        return -1;
    }

    /// <summary>切到某个工具时，参数回显该工具上一笔的设置</summary>
    void SyncParamsFromTarget()
    {
        int idx = ParamTarget();
        if (idx < 0) return;
        var a = anns[idx];
        if (a.Kind == Tool.Arrow) arrowHead = a.ArrowHead;
        if (a.Kind == Tool.Rect || a.Kind == Tool.Ellipse || a.Kind == Tool.Arrow
            || a.Kind == Tool.Pen || a.Kind == Tool.Highlight)
            lineStyle = a.LineStyle;
        switch (tool)
        {
            case Tool.Mosaic: mosaicGrain = Math.Max(4, a.Width); break;
            case Tool.Highlight: hlWidth = Math.Max(4, a.Width); break;
            case Tool.Text: fontSize = Math.Max(10, a.FontSize > 0 ? a.FontSize : (int)(a.Width * 5.5f)); fontName = a.FontName ?? ""; break;
            default: lineWidth = Math.Max(1, a.Width); break;
        }
    }

    /// <summary>改粗细：当前这一笔存在就直接改它，否则只作为下一笔的默认值</summary>
    void ApplyWidth(int v)
    {
        switch (tool)
        {
            case Tool.Mosaic: mosaicGrain = v; break;
            case Tool.Text: fontSize = v; break;
            case Tool.Highlight: hlWidth = v; break;
            default: lineWidth = v; break;
        }
        int idx = ParamTarget();
        if (idx >= 0)
        {
            int old = tool == Tool.Text ? anns[idx].FontSize : anns[idx].Width;
            if (old == v) { Invalidate(); return; }
            PushUndo();
            if (tool == Tool.Text) anns[idx].FontSize = v;
            else anns[idx].Width = v;
            FlashAnn(idx);
        }
        Invalidate();
    }

    /// <summary>选中某一条之后，工具与参数条都切到它的类型，避免「选中了矩形却在调箭头」</summary>
    void SelectForEdit(int idx)
    {
        if (idx < 0 || idx >= anns.Count) return;
        var kind = anns[idx].Kind;
        if (kind != Tool.Number) tool = kind;
        SyncParamsFromTarget();
        LayoutParamBar();
        FlashAnn(idx);
    }

    /// <summary>改完之后让那一条闪一下，让用户看见改的是哪一笔</summary>
    void FlashAnn(int idx)
    {
        if (idx < 0 || idx >= anns.Count) return;
        flashRect = Rectangle.Inflate(Renderer.Bounds(anns[idx]), 4, 4);
        flashTicks = 7;
        if (flashTimer == null)
        {
            flashTimer = new System.Windows.Forms.Timer { Interval = 45 };
            flashTimer.Tick += (s2, e2) =>
            {
                flashTicks--;
                if (flashTicks <= 0)
                {
                    flashTicks = 0;
                    flashRect = Rectangle.Empty;
                    flashTimer.Stop();
                }
                if (!IsDisposed) Invalidate();
            };
        }
        flashTimer.Stop();
        flashTimer.Start();
        Invalidate();
    }

    void DrawFlash(Graphics g)
    {
        if (flashRect.IsEmpty || flashTicks <= 0) return;
        int alpha = (int)(200 * (flashTicks / 7f));
        g.SmoothingMode = SmoothingMode.AntiAlias;
        for (int i = 3; i >= 1; i--)
        {
            using var p = new Pen(Color.FromArgb(Math.Max(14, alpha / (i + 1)), 255, 255, 255), 3f);
            var r = Rectangle.Inflate(flashRect, i * 3, i * 3);
            using var pth = Round(new RectangleF(r.X, r.Y, r.Width, r.Height), 8f);
            g.DrawPath(p, pth);
        }
        using var pen = new Pen(Color.FromArgb(alpha, 0, 150, 255), 1.5f);
        using var path = Round(new RectangleF(flashRect.X, flashRect.Y, flashRect.Width, flashRect.Height), 8f);
        g.DrawPath(pen, path);
    }

    /// <summary>点颜色：优先改选中的那一笔，否则改最后一笔；都没有就只记成下一笔的颜色</summary>
    void SetColor(int i)
    {
        colorIndex = Math.Max(0, Math.Min(Renderer.Palette.Length - 1, i));
        int idx = (selectedAnn >= 0 && selectedAnn < anns.Count) ? selectedAnn : anns.Count - 1;
        if (idx >= 0 && anns[idx].Color != Renderer.Palette[colorIndex])
        {
            PushUndo();
            anns[idx].Color = Renderer.Palette[colorIndex];
            FlashAnn(idx);
        }
        Invalidate();
    }

    /// <summary>[ / ] 微调当前粗细（马赛克是颗粒、文字是字号），范围跟着工具走</summary>
    void NudgeWidth(int step)
    {
        int v = Math.Max(ParamMin, Math.Min(ParamMax, ParamValue + step));
        if (v == ParamValue) return;
        ApplyWidth(v);
        int idx = ParamTarget();
        if (idx >= 0) FlashAnn(idx);
    }

    void ApplyLineStyle(LineStyle v)
    {
        lineStyle = v;
        int idx = ParamTarget();
        if (idx >= 0 && anns[idx].LineStyle != v) { PushUndo(); anns[idx].LineStyle = v; FlashAnn(idx); }
        Invalidate();
    }

    void ApplyArrowHead(ArrowHead v)
    {
        arrowHead = v;
        int idx = ParamTarget();
        if (idx >= 0 && anns[idx].Kind == Tool.Arrow && anns[idx].ArrowHead != v) { PushUndo(); anns[idx].ArrowHead = v; FlashAnn(idx); }
        Invalidate();
    }

    /// <summary>参数条里的小分段按钮</summary>
    void DrawSeg(Graphics g, Rectangle r, string[] labels, int active, Font font)
    {
        // 未选中项也要看得清：底色提到 0.18 白、文字接近纯白，靠蓝底区分选中
        using (var pth = Round(new RectangleF(r.X, r.Y, r.Width, r.Height), 6f))
        using (var bg = new SolidBrush(Color.FromArgb(46, 255, 255, 255)))
            g.FillPath(bg, pth);
        using (var pth = Round(new RectangleF(r.X + 0.5f, r.Y + 0.5f, r.Width - 1, r.Height - 1), 6f))
        using (var pen = new Pen(Color.FromArgb(70, 255, 255, 255), 1f))
            g.DrawPath(pen, pth);

        int segW = r.Width / labels.Length;
        using var onBrush = new SolidBrush(Accent);
        using var onText = new SolidBrush(Color.White);
        using var offText = new SolidBrush(Color.FromArgb(238, 240, 246));
        using var divider = new Pen(Color.FromArgb(60, 0, 0, 0), 1f);
        for (int i = 0; i < labels.Length; i++)
        {
            var sr = new Rectangle(r.X + i * segW, r.Y, segW, r.Height);
            if (i == active)
            {
                using var pth = Round(new RectangleF(sr.X + 1, sr.Y + 1, sr.Width - 2, sr.Height - 2), 5f);
                g.FillPath(onBrush, pth);
            }
            else if (i > 0 && i - 1 != active)
            {
                g.DrawLine(divider, sr.X, sr.Y + 4, sr.X, sr.Bottom - 4);
            }
            var size = g.MeasureString(labels[i], font);
            g.DrawString(labels[i], font, i == active ? onText : offText,
                sr.X + (sr.Width - size.Width) / 2f, sr.Y + (sr.Height - size.Height) / 2f);
        }
    }

    void ApplyFont(string family)
    {
        fontName = family ?? "";
        int idx = ParamTarget();
        if (idx >= 0 && anns[idx].Kind == Tool.Text)
        {
            anns[idx].FontName = fontName;
            anns[idx].FontSize = Math.Max(10, fontSize);
            FlashAnn(idx);
        }
        Invalidate();
    }

    /// <summary>滑杆当前值对应的横向位置</summary>
    int ParamKnobX()
    {
        int min = ParamMin, max = ParamMax;
        float t = (ParamValue - min) / (float)Math.Max(1, max - min);
        return paramTrack.X + 6 + (int)Math.Round(t * (paramTrack.Width - 12));
    }

    void ParamFromX(int px)
    {
        int min = ParamMin, max = ParamMax;
        float t = (px - (paramTrack.X + 6)) / (float)Math.Max(1, paramTrack.Width - 12);
        t = Math.Max(0, Math.Min(1, t));
        ApplyWidth((int)Math.Round(min + t * (max - min)));
    }

    void ShowFontMenu(Point p)
    {
        var menu = new ContextMenuStrip();
        foreach (var (name, family) in FontChoices)
        {
            var item = new ToolStripMenuItem(name) { Checked = (fontName ?? "") == family };
            string fam = family;
            item.Click += (s, e) => { ApplyFont(fam); LayoutParamBar(); };
            menu.Items.Add(item);
        }
        menu.Show(this, p);
    }

    void DrawParamBar(Graphics g)
    {
        if (paramRect.IsEmpty) return;
        g.SmoothingMode = SmoothingMode.AntiAlias;

        for (int i = 3; i >= 1; i--)
        {
            var sr = new RectangleF(paramRect.X - i, paramRect.Y - i + 2, paramRect.Width + i * 2, paramRect.Height + i * 2);
            using var sp = Round(sr, 10f + i);
            using var sb = new SolidBrush(Color.FromArgb(9, 0, 0, 0));
            g.FillPath(sb, sp);
        }
        using (var path = Round(new RectangleF(paramRect.X, paramRect.Y, paramRect.Width, paramRect.Height), 10f))
        using (var bg = new SolidBrush(BarBg))
            g.FillPath(bg, path);
        using (var path = Round(new RectangleF(paramRect.X + 0.5f, paramRect.Y + 0.5f, paramRect.Width - 1, paramRect.Height - 1), 10f))
        using (var pen = new Pen(BarBorder, 1f))
            g.DrawPath(pen, path);

        using var labelFont = new Font("Microsoft YaHei UI", 11f);
        using var valueFont = new Font("Consolas", 10.5f);
        using var dim = new SolidBrush(Color.FromArgb(150, 255, 255, 255));
        using var bright = new SolidBrush(Color.FromArgb(240, 255, 255, 255));

        string label = tool == Tool.Text ? "字号" : ParamLabel;
        g.DrawString(label, labelFont, dim, paramRect.X + 12, paramRect.Y + (paramRect.Height - 16) / 2f);

        // 滑杆：底槽 + 已选段 + 圆钮
        var trackY = paramTrack.Y + paramTrack.Height / 2 - 2;
        using (var track = new SolidBrush(Color.FromArgb(70, 255, 255, 255)))
            g.FillRectangle(track, paramTrack.X, trackY, paramTrack.Width, 4);
        int knobX = ParamKnobX();
        float t = (ParamValue - ParamMin) / (float)Math.Max(1, ParamMax - ParamMin);
        using (var fill = new SolidBrush(Accent))
            g.FillRectangle(fill, paramTrack.X, trackY, (int)(t * paramTrack.Width), 4);
        using (var knob = new SolidBrush(Color.White))
            g.FillEllipse(knob, knobX - 6, paramTrack.Y + paramTrack.Height / 2 - 6, 12, 12);

        string val = tool == Tool.Text ? ((int)fontSize).ToString() : ParamValue.ToString();
        var vs = g.MeasureString(val, valueFont);
        g.DrawString(val, valueFont, bright, paramValueRect.Right - vs.Width, paramRect.Y + (paramRect.Height - vs.Height) / 2f);

        using var segFont = new Font("Microsoft YaHei UI", 10.5f);
        if (!paramStyleRect.IsEmpty)
            DrawSeg(g, paramStyleRect, new[] { "实线", "虚线" }, (int)lineStyle, segFont);
        if (!paramHeadRect.IsEmpty)
            DrawSeg(g, paramHeadRect, new[] { "右", "左", "双", "无" }, (int)arrowHead, segFont);

        if (!paramFontRect.IsEmpty)
        {
            using (var pth = Round(new RectangleF(paramFontRect.X, paramFontRect.Y, paramFontRect.Width, paramFontRect.Height), 6f))
            using (var b = new SolidBrush(Color.FromArgb(46, 255, 255, 255)))
                g.FillPath(b, pth);
            string shown = "默认";
            foreach (var (name, family) in FontChoices)
                if ((fontName ?? "") == family) { shown = name; break; }
            g.DrawString(shown + "  ▾", labelFont, bright,
                paramFontRect.X + 8, paramFontRect.Y + (paramFontRect.Height - 16) / 2f);
        }
    }

    static readonly string[] ToolNames = { "矩形", "椭圆", "箭头", "画笔", "文字", "马赛克", "序号", "高亮" };

    static string ActionName(int a) => a switch
    {
        10 => "红  Ctrl+1", 11 => "橙  Ctrl+2", 12 => "黄  Ctrl+3", 13 => "绿  Ctrl+4",
        14 => "蓝  Ctrl+5", 15 => "紫  Ctrl+6", 16 => "白  Ctrl+7", 17 => "近黑  Ctrl+8",
        20 => "撤销  Ctrl+Z",
        21 => "复制  Ctrl+C",
        22 => "保存  Ctrl+S",
        23 => "贴图  Ctrl+T",
        24 => "关闭  Esc",
        25 => "图层  L",
        26 => "重做  Ctrl+Y",
        _ => ""
    };

    static GraphicsPath Round(RectangleF r, float radius)
    {
        var path = new GraphicsPath();
        float d = radius * 2;
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    // macOS 风格：圆角气泡条 + 蓝色高亮 + 圆形色点
    static readonly Color BarBg = Color.FromArgb(242, 33, 34, 38);
    static readonly Color BarBorder = Color.FromArgb(38, 255, 255, 255);
    static readonly Color Accent = Color.FromArgb(10, 132, 255);
    static readonly Color IconFg = Color.FromArgb(232, 232, 235);

    void DrawToolbar(Graphics g)
    {
        if (toolbarItems.Count == 0) LayoutToolbar();
        g.SmoothingMode = SmoothingMode.AntiAlias;

        // 柔和投影（mac 上 NSWindow 自带，这里手画）
        for (int i = 4; i >= 1; i--)
        {
            var sr = new RectangleF(toolbarRect.X - i, toolbarRect.Y - i + 2, toolbarRect.Width + i * 2, toolbarRect.Height + i * 2);
            using var sp = Round(sr, 10f + i);
            using var sb = new SolidBrush(Color.FromArgb(9, 0, 0, 0));
            g.FillPath(sb, sp);
        }
        using (var path = Round(new RectangleF(toolbarRect.X, toolbarRect.Y, toolbarRect.Width, toolbarRect.Height), 10f))
        using (var bg = new SolidBrush(BarBg))
            g.FillPath(bg, path);
        using (var path = Round(new RectangleF(toolbarRect.X + 0.5f, toolbarRect.Y + 0.5f, toolbarRect.Width - 1, toolbarRect.Height - 1), 10f))
        using (var pen = new Pen(BarBorder, 1f))
            g.DrawPath(pen, path);

        foreach (var (rect, action) in toolbarItems)
        {
            if (action < 10)
            {
                bool active = (int)tool == action;
                var box = Rectangle.Inflate(rect, -3, -3);       // 和 mac 一样：按钮内缩 3px、圆角 5
                if (active || hovered == action)
                {
                    using var path = Round(new RectangleF(box.X, box.Y, box.Width, box.Height), 5f);
                    using var hl = new SolidBrush(active ? Accent : Color.FromArgb(32, 255, 255, 255));
                    g.FillPath(hl, path);
                }
                DrawToolIcon(g, rect, (Tool)action, active ? Color.White : Color.FromArgb(209, 209, 213));
            }
            else if (action < 20)
            {
                var c = Renderer.Palette[action - 10];
                bool on = action - 10 == colorIndex;
                var rr = Rectangle.Inflate(rect, -1, -1);
                using (var mix = new SolidBrush(c))
                    g.FillEllipse(mix, rr);
                if (on)   // mac 的选色是外面套一圈蓝环，不是把点放大
                {
                    using var ring = new Pen(Accent, 2f);
                    var outR = Rectangle.Inflate(rr, 3, 3);
                    g.DrawEllipse(ring, outR);
                }
                else
                {
                    using var edge = new Pen(Color.FromArgb(60, 255, 255, 255), 1f);
                    g.DrawEllipse(edge, rr);
                }
            }
            else
            {
                var box = Rectangle.Inflate(rect, -2, -2);
                if (hovered == action)
                {
                    using var path = Round(new RectangleF(box.X, box.Y, box.Width, box.Height), 7f);
                    using var hl = new SolidBrush(Color.FromArgb(32, 255, 255, 255));
                    g.FillPath(hl, path);
                }
                bool dim = (action == 20 && !CanUndo) || (action == 26 && !CanRedo);
                DrawActionIcon(g, rect, action, dim);
            }
        }
        DrawTooltip(g);
    }

    static string AnnLabel(Annotation a, int index)
    {
        switch (a.Kind)
        {
            case Tool.Rect: return "矩形";
            case Tool.Ellipse: return "椭圆";
            case Tool.Arrow: return "箭头";
            case Tool.Pen: return "画笔";
            case Tool.Text: return a.Text.Length > 0 ? "文字：" + a.Text : "文字";
            case Tool.Mosaic: return "马赛克";
            case Tool.Number: return "序号 " + a.Number;
            case Tool.Highlight: return "高亮";
            default: return "标注";
        }
    }

    /// <summary>图层面板：最新的在最上面，点一行=选中，右边 × 删除，底部可上下移</summary>
    void DrawLayers(Graphics g)
    {
        const int rowH = 26, pad = 10, footerH = 34, w = 208;
        int rows = Math.Min(anns.Count, 9);
        int h = pad + 20 + Math.Max(1, rows) * rowH + footerH + pad;
        int x = sel.Right + 12;
        if (x + w > Width - 8) x = sel.Left - w - 12;
        if (x < 8) x = Math.Max(8, Math.Min(sel.Right - w - 8, Width - w - 8));
        int y = Math.Max(8, Math.Min(sel.Top, Height - h - 8));
        layersPanelRect = new Rectangle(x, y, w, h);

        layersHit.Clear();
        g.SmoothingMode = SmoothingMode.AntiAlias;
        for (int i = 4; i >= 1; i--)
        {
            var sr = new RectangleF(layersPanelRect.X - i, layersPanelRect.Y - i + 2, w + i * 2, h + i * 2);
            using var sp = Round(sr, 11f + i);
            using var sb = new SolidBrush(Color.FromArgb(9, 0, 0, 0));
            g.FillPath(sb, sp);
        }
        using (var path = Round(new RectangleF(x, y, w, h), 11f))
        using (var bg = new SolidBrush(BarBg))
            g.FillPath(bg, path);
        using (var path = Round(new RectangleF(x + 0.5f, y + 0.5f, w - 1, h - 1), 11f))
        using (var pen = new Pen(BarBorder, 1f))
            g.DrawPath(pen, path);

        using (var font = new Font("Microsoft YaHei UI", 12f, FontStyle.Bold, GraphicsUnit.Pixel))
        using (var fg = new SolidBrush(IconFg))
            g.DrawString("图层（" + anns.Count + "）", font, fg, x + pad, y + pad);

        using var rowFont = new Font("Microsoft YaHei UI", 12f, GraphicsUnit.Pixel);
        int rowY = y + pad + 20;
        if (anns.Count == 0)
        {
            using var empty = new SolidBrush(Color.FromArgb(150, 152, 160));
            g.DrawString("还没有标注，画两笔试试", rowFont, empty, x + pad, rowY + 4);
        }
        for (int i = 0; i < rows; i++)
        {
            int idx = anns.Count - 1 - i;      // 最新的画最上面
            var a = anns[idx];
            var row = new Rectangle(x + 6, rowY + i * rowH, w - 12, rowH - 2);
            bool selRow = idx == selectedAnn;
            if (selRow)
            {
                using var path = Round(new RectangleF(row.X, row.Y, row.Width, row.Height), 6f);
                using var hl = new SolidBrush(Color.FromArgb(70, Accent));
                g.FillPath(hl, path);
            }
            using (var dot = new SolidBrush(a.Color))
                g.FillEllipse(dot, row.X + 6, row.Y + rowH / 2 - 9, 10, 10);
            using (var fg2 = new SolidBrush(IconFg))
                g.DrawString(AnnLabel(a, idx), rowFont, fg2, row.X + 22, row.Y + 5);

            var del = new Rectangle(row.Right - 22, row.Y + 4, 18, 16);
            using (var fg3 = new SolidBrush(Color.FromArgb(190, 190, 196)))
                g.DrawString("×", rowFont, fg3, del.X + 4, del.Y - 1);

            layersHit.Add((row, 0, idx));      // 0 = 选中
            layersHit.Add((del, 1, idx));      // 1 = 删除
        }

        // 底部：上移 / 下移
        int fy = y + h - pad - 24;
        var up = new Rectangle(x + 8, fy, 56, 24);
        var down = new Rectangle(x + 70, fy, 56, 24);
        using (var brush = new SolidBrush(Color.FromArgb(48, 50, 56)))
        {
            foreach (var b in new[] { up, down })
            {
                using var path = Round(new RectangleF(b.X, b.Y, b.Width, b.Height), 6f);
                g.FillPath(brush, path);
            }
        }
        using (var fg4 = new SolidBrush(IconFg))
        {
            g.DrawString("上移", rowFont, fg4, up.X + 14, up.Y + 4);
            g.DrawString("下移", rowFont, fg4, down.X + 14, down.Y + 4);
        }
        layersHit.Add((up, 2, selectedAnn));      // 2 = 上移一层
        layersHit.Add((down, 3, selectedAnn));    // 3 = 下移一层
    }

    /// <summary>图层面板的点击处理，返回 true 表示这次点击被面板吃掉了</summary>
    bool LayersClick(Point p)
    {
        if (!layersOpen || toolbarHidden) return false;
        if (!layersPanelRect.Contains(p)) return false;
        if (layersHit.Count == 0) { Invalidate(); return true; }
        foreach (var (rect, action, index) in layersHit)
        {
            if (!rect.Contains(p)) continue;
            switch (action)
            {
                case 0:
                    selectedAnn = index;
                    SelectForEdit(index);
                    break;
                case 1:
                    if (index >= 0 && index < anns.Count) { PushUndo(); anns.RemoveAt(index); ReleaseFrozen(); }
                    selectedAnn = -1;
                    break;
                case 2: MoveLayer(index, +1); break;
                case 3: MoveLayer(index, -1); break;
            }
            Invalidate();
            return true;
        }
        return true;   // 点在面板空白处也别穿透到图上
    }

    void MoveLayer(int index, int delta)
    {
        if (index < 0 || index >= anns.Count) return;
        int to = index + delta;
        if (to < 0 || to >= anns.Count) return;
        PushUndo();
        var a = anns[index];
        anns.RemoveAt(index);
        anns.Insert(to, a);
        selectedAnn = to;
    }

    /// <summary>悬停在某个按钮上时，上面弹一个中文名的小气泡</summary>
    void DrawTooltip(Graphics g)
    {
        if (hovered < 0) return;
        string text;
        Rectangle anchor;
        if (hovered < 10) { text = ToolNames[hovered]; anchor = FindRect(hovered); }
        else if (hovered < 20) { text = "颜色 " + (hovered - 10 + 1); anchor = FindRect(hovered); }
        else { text = ActionName(hovered); anchor = FindRect(hovered); }
        if (string.IsNullOrEmpty(text) || anchor.IsEmpty) return;

        using var font = new Font("Microsoft YaHei UI", 12f, GraphicsUnit.Pixel);
        var size = g.MeasureString(text, font);
        int w = (int)size.Width + 16, h = (int)size.Height + 8;
        int x = anchor.X + anchor.Width / 2 - w / 2;
        x = Math.Max(4, Math.Min(x, BaseW - w - 4));
        int y = anchor.Y - h - 8;
        if (y < 4) y = anchor.Bottom + 8;

        var r = new Rectangle(x, y, w, h);
        using (var path = Round(new RectangleF(r.X, r.Y, r.Width, r.Height), 6f))
        using (var bg = new SolidBrush(Color.FromArgb(242, 22, 23, 27)))
            g.FillPath(bg, path);
        using (var path = Round(new RectangleF(r.X + 0.5f, r.Y + 0.5f, r.Width - 1, r.Height - 1), 6f))
        using (var pen = new Pen(Color.FromArgb(40, 255, 255, 255), 1f))
            g.DrawPath(pen, path);
        using var fg = new SolidBrush(Color.White);
        g.DrawString(text, font, fg, r.X + 8, r.Y + 4);
    }

    Rectangle FindRect(int action)
    {
        foreach (var (rect, a) in toolbarItems) if (a == action) return rect;
        return Rectangle.Empty;
    }

    static Pen IconPen(Color c, float w = 1.8f) => new Pen(c, w) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };

    /// <summary>箭头头部：从 tip 往 from 的方向回退，画两根对称的短线（和 SF Symbols 的箭头同一套画法）</summary>
    static void HeadAt(Graphics g, Pen pen, PointF tip, PointF from, float len, float spreadDeg = 34f)
    {
        float dx = from.X - tip.X, dy = from.Y - tip.Y;
        float l = (float)Math.Sqrt(dx * dx + dy * dy);
        if (l < 0.01f) return;
        float ux = dx / l, uy = dy / l;
        double sp = spreadDeg * Math.PI / 180.0;
        foreach (int sign in new[] { 1, -1 })
        {
            double a = Math.Atan2(uy, ux) + sign * sp;
            g.DrawLine(pen, tip, new PointF(tip.X + (float)Math.Cos(a) * len, tip.Y + (float)Math.Sin(a) * len));
        }
    }

    /// <summary>
    /// 截图工具栏的工具图标：照着 macOS 版的 SF Symbols 形状在 GDI+ 里重画一遍
    /// （square / circle / arrow.up.right / pencil.tip / textformat / circle.grid.3x3.fill / 1.circle.fill / highlighter），
    /// 统一 16px 光学尺寸、1.8px 圆头描边，两端看着才是同一个软件。
    /// </summary>
    void DrawToolIcon(Graphics g, Rectangle box, Tool t, Color color)
    {
        var r = Rectangle.Inflate(box, -7, -7);      // 16px 字形框，和 mac 的 pointSize 15 视觉差不多
        float s = r.Width;
        float x = r.X, y = r.Y, cx = r.X + s / 2f, cy = r.Y + s / 2f;
        using var pen = IconPen(color);
        using var fill = new SolidBrush(color);
        switch (t)
        {
            case Tool.Rect:                          // square：圆角方框
                using (var path = Round(new RectangleF(x + 1, y + 1, s - 2, s - 2), 3.5f))
                    g.DrawPath(pen, path);
                break;

            case Tool.Ellipse:                       // circle
                g.DrawEllipse(pen, x + 0.9f, y + 0.9f, s - 1.8f, s - 1.8f);
                break;

            case Tool.Arrow:                         // arrow.up.right：斜杆 + 折角箭头
                {
                    var tip = new PointF(r.Right - 1.2f, y + 1.2f);
                    var tail = new PointF(x + 1.2f, r.Bottom - 1.2f);
                    g.DrawLine(pen, tail, tip);
                    HeadAt(g, pen, tip, tail, s * 0.36f);
                }
                break;

            case Tool.Pen:                            // pencil.tip：笔身 + 笔尖
                {
                    using (var body = new Pen(color, 3.6f) { StartCap = LineCap.Round, EndCap = LineCap.Flat })
                        g.DrawLine(body, new PointF(r.Right - 2.2f, y + 2.2f), new PointF(x + 4.6f, r.Bottom - 4.6f));
                    g.FillPolygon(fill, new[]
                    {
                        new PointF(x + 1.2f, r.Bottom - 1.2f),
                        new PointF(x + 5.2f, r.Bottom - 1.2f),
                        new PointF(x + 1.2f, r.Bottom - 5.2f)
                    });
                }
                break;

            case Tool.Text:                           // textformat：一个 A
                {
                    var apex = new PointF(cx, y + 1.5f);
                    g.DrawLine(pen, new PointF(x + 1.5f, r.Bottom - 1.5f), apex);
                    g.DrawLine(pen, apex, new PointF(r.Right - 1.5f, r.Bottom - 1.5f));
                    float barY = y + s * 0.70f;
                    g.DrawLine(pen, new PointF(x + s * 0.27f, barY), new PointF(x + s * 0.73f, barY));
                }
                break;

            case Tool.Mosaic:                         // circle.grid.3x3.fill：九宫格实心圆
                {
                    float d = s * 0.26f, gap = (s - d * 3) / 2f;
                    for (int gy = 0; gy < 3; gy++)
                        for (int gx = 0; gx < 3; gx++)
                            g.FillEllipse(fill, x + gx * (d + gap), y + gy * (d + gap), d, d);
                }
                break;

            case Tool.Highlight:                      // highlighter：粗笔带 + 下面一道笔迹
                {
                    using (var band = new Pen(Color.FromArgb(205, color), s * 0.40f)
                           { StartCap = LineCap.Round, EndCap = LineCap.Round })
                        g.DrawLine(band, new PointF(x + s * 0.34f, r.Bottom - s * 0.34f),
                                        new PointF(r.Right - s * 0.14f, y + s * 0.24f));
                    using (var ink = new Pen(Color.FromArgb(130, color), 1.7f)
                           { StartCap = LineCap.Round, EndCap = LineCap.Round })
                        g.DrawLine(ink, new PointF(x + s * 0.07f, r.Bottom - s * 0.09f),
                                        new PointF(x + s * 0.31f, r.Bottom - s * 0.31f));
                }
                break;

            case Tool.Number:                         // 1.circle.fill：实心圆 + 挖空的 1
                {
                    g.FillEllipse(fill, x + 0.4f, y + 0.4f, s - 0.8f, s - 0.8f);
                    using var font = new Font("Segoe UI", s * 0.66f, FontStyle.Bold, GraphicsUnit.Pixel);
                    using var knock = new SolidBrush(Color.FromArgb(32, 33, 37));
                    var sf = (StringFormat)StringFormat.GenericTypographic.Clone();
                    sf.Alignment = StringAlignment.Center;
                    sf.LineAlignment = StringAlignment.Center;
                    using var bmp = new Bitmap(1, 1);
                    using var mg = Graphics.FromImage(bmp);
                    var size = mg.MeasureString("1", font, PointF.Empty, sf);
                    g.DrawString("1", font, knock,
                        new RectangleF(cx - size.Width / 2, cy - size.Height / 2 + s * 0.03f, size.Width, size.Height), sf);
                }
                break;
        }
    }

    /// <summary>工具栏右侧的动作图标（撤销 / 复制 / 保存 / 贴图 / 图层 / 关闭），形状同样对齐 mac 的 SF Symbols</summary>
    /// <summary>撤销 / 重做共用的一段「掉头弧 + 箭头」</summary>
    static void DrawUturnArc(Graphics g, Pen pen, RectangleF r)
    {
        float s = r.Width, x = r.X, y = r.Y;
        var rect = new RectangleF(x + 1.5f, y + s * 0.16f, s - 3f, s * 0.68f);
        g.DrawArc(pen, rect, 200, 250);
        // 弧的起点（200°）上按切线方向画箭头
        double th = 200 * Math.PI / 180.0;
        float rx = rect.Width / 2f, ry = rect.Height / 2f;
        var p0 = new PointF(rect.X + rx + (float)(rx * Math.Cos(th)), rect.Y + ry + (float)(ry * Math.Sin(th)));
        var p1 = new PointF(rect.X + rx + (float)(rx * Math.Cos(th + 0.25)), rect.Y + ry + (float)(ry * Math.Sin(th + 0.25)));
        HeadAt(g, pen, p0, p1, s * 0.30f);
    }

    void DrawActionIcon(Graphics g, Rectangle box, int action, bool dim = false)
    {
        var r = Rectangle.Inflate(box, -7, -7);
        float s = r.Width;
        float x = r.X, y = r.Y, cx = r.X + s / 2f;
        var color = dim ? Color.FromArgb(118, 118, 124) : Color.FromArgb(232, 232, 235);
        using var pen = IconPen(color);
        using var fill = new SolidBrush(color);
        switch (action)
        {
            case 20: // 撤销 arrow.uturn.backward：一段圆弧 + 左下的箭头
                DrawUturnArc(g, pen, r);
                break;

            case 26: // 重做 arrow.uturn.forward：同一条弧镜像
                {
                    var st = g.Save();
                    g.TranslateTransform(cx * 2f, 0);
                    g.ScaleTransform(-1, 1);
                    DrawUturnArc(g, pen, r);
                    g.Restore(st);
                }
                break;

            case 21: // 复制 doc.on.doc：两张叠起来的纸
                using (var back = Round(new RectangleF(x + 4.2f, y + 0.6f, s - 4.8f, s - 4.8f), 2.6f))
                    g.DrawPath(pen, back);
                using (var front = Round(new RectangleF(x + 0.6f, y + 4.2f, s - 4.8f, s - 4.8f), 2.6f))
                using (var cover = new SolidBrush(BarBg))
                {
                    g.FillPath(cover, front);
                    g.DrawPath(pen, front);
                }
                break;

            case 22: // 保存 square.and.arrow.down：向下的箭头 + 托盘
                {
                    var tip = new PointF(cx, y + s * 0.56f);
                    g.DrawLine(pen, new PointF(cx, y + 1.6f), tip);
                    HeadAt(g, pen, tip, new PointF(cx, y + 1.6f), s * 0.32f);
                    g.DrawLines(pen, new[]
                    {
                        new PointF(x + 1.6f, y + s * 0.60f),
                        new PointF(x + 1.6f, r.Bottom - 1.6f),
                        new PointF(r.Right - 1.6f, r.Bottom - 1.6f),
                        new PointF(r.Right - 1.6f, y + s * 0.60f)
                    });
                }
                break;

            case 23: // 贴图 pin：图钉（圆顶 + 收窄的帽身 + 针）
                {
                    using (var dome = new GraphicsPath())
                    {
                        dome.AddArc(cx - s * 0.26f, y + s * 0.04f, s * 0.52f, s * 0.52f, 180, 180);
                        g.DrawPath(pen, dome);
                    }
                    g.DrawLine(pen, new PointF(cx - s * 0.26f, y + s * 0.30f), new PointF(cx - s * 0.08f, y + s * 0.56f));
                    g.DrawLine(pen, new PointF(cx + s * 0.26f, y + s * 0.30f), new PointF(cx + s * 0.08f, y + s * 0.56f));
                    g.DrawLine(pen, new PointF(cx - s * 0.08f, y + s * 0.56f), new PointF(cx + s * 0.08f, y + s * 0.56f));
                    g.DrawLine(pen, new PointF(cx, y + s * 0.56f), new PointF(cx, y + s * 0.94f));
                }
                break;

            case 25: // 图层：三张叠起来的纸
                g.DrawLines(pen, new[]
                {
                    new PointF(x + 1.6f, y + s * 0.30f), new PointF(cx, y + s * 0.06f), new PointF(r.Right - 1.6f, y + s * 0.30f),
                    new PointF(cx, y + s * 0.54f), new PointF(x + 1.6f, y + s * 0.30f)
                });
                g.DrawLines(pen, new[]
                {
                    new PointF(x + 1.6f, y + s * 0.62f), new PointF(cx, y + s * 0.86f),
                    new PointF(r.Right - 1.6f, y + s * 0.62f)
                });
                break;

            case 24: // 关闭 xmark
                using (var red = IconPen(Color.FromArgb(255, 69, 58)))
                {
                    g.DrawLine(red, new PointF(x + 1.6f, y + 1.6f), new PointF(r.Right - 1.6f, r.Bottom - 1.6f));
                    g.DrawLine(red, new PointF(r.Right - 1.6f, y + 1.6f), new PointF(x + 1.6f, r.Bottom - 1.6f));
                }
                break;
        }
    }

    int HitToolbar(Point p)
    {
        if (toolbarHidden) return -1;
        var q = ToUI(p);
        if (!toolbarRect.Contains(q)) return -1;
        foreach (var (rect, action) in toolbarItems)
            if (rect.Contains(q)) return action;
        return -1;
    }

    // ---------- 鼠标 ----------

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();
        var p = e.Location;
        cursorPos = p;
        cursorValid = true;

        if (selecting)
        {
            // 还没开始截：在已有的框里按下去就是挪这个框（外面拖才是重新框）
            if (sel.Width > 4 && sel.Height > 4 && sel.Contains(p))
            {
                movingSel = true;
                moveFrom = p;
                moveBase = sel;
                Cursor = Cursors.SizeAll;
                return;
            }
            if (!hoverRect.IsEmpty && hoverMode != HoverMode.Free)
            {
                pendingPick = true;      // 先不框，松手时若没拖动就截这个窗口
                dragStart = p;
                return;
            }
            dragStart = p;
            sel = new Rectangle(p, Size.Empty);
            draggingSel = true;
            return;
        }

        if (textBox != null) CommitText();

        // 隐藏操作栏：进入纯拖动状态——不能画标注、选不了工具；
        // 选区里按住就整体挪，边上还能拉，点选区外面不响应（不破坏已有标注）
        if (toolbarHidden)
        {
            if (sel.Contains(p) || MovePillRect().Contains(p))
            {
                movingSel = true;
                moveFrom = p;
                moveBase = sel;
                Cursor = Cursors.SizeAll;
                return;
            }
            int hh = HitHandle(p);
            if (hh >= 0)
            {
                handle = hh;
                handleBase = sel;
                var hc = HandleCenter(hh);
                handleGrab = new Point(p.X - hc.X, p.Y - hc.Y);
                return;
            }
            return;
        }

        // 参数条：滑杆拖动 / 字体下拉
        var ui = ToUI(p);
        if (!paramRect.IsEmpty && paramRect.Contains(ui))
        {
            if (!paramFontRect.IsEmpty && paramFontRect.Contains(ui)) { ShowFontMenu(p); return; }
            if (!paramStyleRect.IsEmpty && paramStyleRect.Contains(ui))
            {
                ApplyLineStyle(ui.X < paramStyleRect.X + paramStyleRect.Width / 2 ? LineStyle.Solid : LineStyle.Dashed);
                return;
            }
            if (!paramHeadRect.IsEmpty && paramHeadRect.Contains(ui))
            {
                int seg = Math.Max(0, Math.Min(3, (ui.X - paramHeadRect.X) / Math.Max(1, paramHeadRect.Width / 4)));
                ApplyArrowHead((ArrowHead)seg);
                return;
            }
            draggingParam = true;
            ParamFromX(ui.X);
            Cursor = Cursors.Hand;
            return;
        }

        if (LayersClick(p)) return;   // 图层面板的点击先吃掉

        if (e.Button == MouseButtons.Right && sizeChipRect.Contains(p)) { ShowChipMenu(p); return; }

        if (sizeWidthRect.Contains(p) && !sizeWidthRect.IsEmpty) { BeginSizeEdit(true); return; }
        if (sizeHeightRect.Contains(p) && !sizeHeightRect.IsEmpty) { BeginSizeEdit(false); return; }
        if (sizeLockRect.Contains(p) && !sizeLockRect.IsEmpty) { ToggleLock(); return; }

        int action = HitToolbar(p);
        if (action >= 0)
        {
            ExecuteToolbar(action);
            return;
        }

        var pill = MovePillRect();
        if (pill.Contains(p))
        {
            movingSel = true;
            moveFrom = p;
            moveBase = sel;
            Cursor = Cursors.SizeAll;
            return;
        }

        int h = HitHandle(p);
        if (h >= 0)
        {
            handle = h;
            handleBase = sel;
            var hc = HandleCenter(h);
            handleGrab = new Point(p.X - hc.X, p.Y - hc.Y);
            return;
        }

        // 双击空白处 = 直接复制出图
        if (e.Clicks == 2 && sel.Contains(p) && Renderer.HitTest(anns, p) < 0)
        {
            DoCopy();
            return;
        }

        // 先看有没有点到已画的标注：点到就整体拖动
        int hitAnn = Renderer.HitTest(anns, p);
        if (hitAnn >= 0)
        {
            selectedAnn = hitAnn;
            SelectForEdit(hitAnn);
            PushUndo();          // 拖动会原地改坐标，先记一张
            movingAnn = true;
            annFrom = p;
            Cursor = Cursors.SizeAll;
            Invalidate();
            return;
        }
        if (selectedAnn >= 0)
        {
            selectedAnn = -1;
            Invalidate();
        }

        if (sel.Contains(p))
        {
            if (tool == Tool.Text)
            {
                // 文字框万一建不出来（字体/输入法之类），提示一下就好，别把整个截图界面带崩
                try { BeginText(p); }
                catch (Exception ex) { CrashLog.Report("文字工具", ex, true); }
                return;
            }
            if (tool == Tool.Number) { PlaceNumber(p); return; }
            drafting = new Annotation
            {
                Kind = tool,
                Start = p,
                End = p,
                Color = Renderer.Palette[colorIndex],
                Width = tool == Tool.Mosaic ? mosaicGrain
                      : tool == Tool.Highlight ? hlWidth
                      : lineWidth,
                LineStyle = lineStyle,
                ArrowHead = arrowHead
            };
            drafting.Points.Add(p);
            annotating = true;
            Invalidate();
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var p = e.Location;
        cursorPos = p;
        cursorValid = true;

        if (pendingPick)
        {
            if (Math.Abs(p.X - dragStart.X) > 4 || Math.Abs(p.Y - dragStart.Y) > 4)
            {
                pendingPick = false;
                hoverRect = Rectangle.Empty;
                draggingSel = true;
                sel = Renderer.Norm(dragStart, p);
                Invalidate();
            }
            return;
        }

        if (draggingSel)
        {
            var snapped = SnapDragPoint(p);
            sel = Renderer.Norm(dragStart, snapped);
            sel = SnapWholeWindow(sel, p);
            Invalidate();
            return;
        }

        if (selecting) UpdateHover(p);

        if (handle >= 0)
        {
            // 老写法用「对边」当原点算增量，结果每次移动都把整框宽度叠加上去，
            // 拖一下就一路胀到屏幕边缘。改成绝对定位：按住的把手跟手走，对边钉死。
            int dirX = HandleDirs[handle * 2], dirY = HandleDirs[handle * 2 + 1];
            int px = Math.Max(0, Math.Min(Width, p.X - handleGrab.X));
            int py = Math.Max(0, Math.Min(Height, p.Y - handleGrab.Y));
            int left = handleBase.Left, top = handleBase.Top;
            int right = handleBase.Right, bottom = handleBase.Bottom;
            if (dirX < 0) left = px;
            else if (dirX > 0) right = px;
            if (dirY < 0) top = py;
            else if (dirY > 0) bottom = py;
            if (right - left < 8 || bottom - top < 8) return;   // 太薄就停在临界，不翻转
            var next = Rectangle.FromLTRB(left, top, right, bottom);
            if (lockAspect) next = ApplyAspect(next, dirX, dirY);
            sel = next;
            LayoutToolbar();
            Invalidate();
            return;
        }

        if (movingAnn && selectedAnn >= 0 && selectedAnn < anns.Count)
        {
            int dx = p.X - annFrom.X, dy = p.Y - annFrom.Y;
            if (dx != 0 || dy != 0)
            {
                Renderer.Translate(anns[selectedAnn], dx, dy);
                annFrom = p;
                Invalidate();
            }
            return;
        }

        if (movingSel)
        {
            int dx = p.X - moveFrom.X, dy = p.Y - moveFrom.Y;
            var next = new Rectangle(moveBase.X + dx, moveBase.Y + dy, moveBase.Width, moveBase.Height);
            if (frozen != null)
            {
                int sx = next.X - sel.X, sy = next.Y - sel.Y;
                if (sx != 0 || sy != 0)
                    foreach (var a in anns) Renderer.Translate(a, sx, sy);
            }
            sel = next;
            LayoutToolbar();
            Invalidate();
            return;
        }

        if (annotating && drafting != null)
        {
            drafting.End = p;
            if (drafting.Kind == Tool.Pen || drafting.Kind == Tool.Highlight) drafting.Points.Add(p);
            Invalidate();
            return;
        }

        if (draggingParam)
        {
            ParamFromX(ToUI(p).X);
            return;
        }

        int hover = HitToolbar(p);
        if (hover != hovered)
        {
            hovered = hover;
            Invalidate();
        }

        if (e.Button == MouseButtons.None && !paramRect.IsEmpty && paramRect.Contains(ToUI(p)))
            Cursor = Cursors.Hand;
        else if (e.Button == MouseButtons.None &&
            (sizeWidthRect.Contains(p) || sizeHeightRect.Contains(p) || sizeLockRect.Contains(p)))
            Cursor = Cursors.Hand;
        else if (selecting) Cursor = Cursors.Cross;
        else if (toolbarHidden) Cursor = sel.Contains(p) ? Cursors.SizeAll : Cursors.Default;
        else if (HitHandle(p) >= 0) Cursor = Cursors.SizeNWSE;
        else if (MovePillRect().Contains(p)) Cursor = Cursors.SizeAll;
        else if (sel.Contains(p)) Cursor = Cursors.Cross;
        else Cursor = Cursors.Default;
    }

    // ---------- 尺寸角标：精确输入 + 比例锁定 ----------

    void ToggleLock()
    {
        lockAspect = !lockAspect;
        if (lockAspect && sel.Width > 0 && sel.Height > 0)
            lockedAspect = sel.Width / (float)sel.Height;
        Invalidate();
    }

    Rectangle ApplyAspect(Rectangle nr, int dirX, int dirY)
    {
        if (lockedAspect <= 0.01f || nr.Width < 2 || nr.Height < 2) return nr;
        int w, h;
        if (dirX == 0) { h = nr.Height; w = (int)Math.Round(h * lockedAspect); }
        else { w = nr.Width; h = (int)Math.Round(w / lockedAspect); }
        w = Math.Max(8, w);
        h = Math.Max(8, h);
        w = Math.Min(w, Width);
        h = Math.Min(h, Height);

        int left = dirX < 0 ? nr.Right - w : dirX > 0 ? nr.Left : nr.Left + (nr.Width - w) / 2;
        int top = dirY < 0 ? nr.Bottom - h : dirY > 0 ? nr.Top : nr.Top + (nr.Height - h) / 2;
        left = Math.Max(0, Math.Min(left, Width - w));
        top = Math.Max(0, Math.Min(top, Height - h));
        return new Rectangle(left, top, w, h);
    }

    void BeginSizeEdit(bool widthPart)
    {
        if (sizeBox != null) { ApplySizeEdit(); }
        editingWidth = widthPart;
        sizeBox = new TextBox
        {
            Location = new Point(Math.Max(2, sizeChipRect.X + 4), sizeChipRect.Y + 2),
            Width = 78,
            Font = new Font("Consolas", 10.5f),
            Text = (widthPart ? sel.Width : sel.Height).ToString(),
            TextAlign = HorizontalAlignment.Center
        };
        sizeBox.KeyDown += (s, e) =>
        {
            if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; ApplySizeEdit(); }
            else if (e.KeyCode == Keys.Escape) { e.SuppressKeyPress = true; sizeBox?.Dispose(); sizeBox = null; Focus(); Invalidate(); }
        };
        sizeBox.LostFocus += (s, e) => ApplySizeEdit();
        Controls.Add(sizeBox);
        sizeBox.BringToFront();
        sizeBox.Focus();
        sizeBox.SelectAll();
        Invalidate();
    }

    void ApplySizeEdit()
    {
        if (sizeBox == null) return;
        var box = sizeBox;
        sizeBox = null;
        int value;
        if (!int.TryParse(box.Text.Trim(), out value) || value < 8)
        {
            box.Dispose();
            Focus();
            Invalidate();
            return;
        }
        value = Math.Min(value, Math.Max(Width, Height));
        int w = sel.Width, h = sel.Height;
        if (editingWidth) w = value; else h = value;

        if (lockAspect && lockedAspect > 0.01f)
        {
            if (editingWidth) h = Math.Max(8, (int)Math.Round(w / lockedAspect));
            else w = Math.Max(8, (int)Math.Round(h * lockedAspect));
        }

        int left = Math.Max(0, Math.Min(sel.Left, Width - w));
        int top = Math.Max(0, Math.Min(sel.Top, Height - h));
        sel = new Rectangle(left, top, Math.Min(w, Width - left), Math.Min(h, Height - top));
        box.Dispose();
        LayoutToolbar();
        Focus();
        Invalidate();
    }

    void ShowChipMenu(Point at)
    {
        var menu = new ContextMenuStrip();
        menu.Items.Add((lockAspect ? "✓ " : "") + "锁定宽高比", null, (s, e) => { if (!lockAspect) ToggleLock(); });
        menu.Items.Add((lockAspect ? "" : "✓ ") + "自由缩放", null, (s, e) => { if (lockAspect) ToggleLock(); });
        menu.Items.Add(new ToolStripSeparator());
        foreach (var preset in new[] { (name: "16 : 9", ratio: 16f / 9f), (name: "4 : 3", ratio: 4f / 3f),
                                       (name: "1 : 1", ratio: 1f), (name: "9 : 16", ratio: 9f / 16f) })
        {
            var r = preset.ratio;
            var label = preset.name;
            menu.Items.Add(label, null, (s, e) =>
            {
                lockAspect = true;
                lockedAspect = r;
                int w = sel.Width;
                int h = Math.Max(8, (int)Math.Round(w / r));
                if (h > Height) { h = Height; w = Math.Max(8, (int)Math.Round(h * r)); }
                sel = new Rectangle(sel.Left, sel.Top, Math.Min(w, Width - sel.Left), Math.Min(h, Height - sel.Top));
                LayoutToolbar();
                Invalidate();
            });
        }
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("按比例取整宽度…", null, (s, e) => BeginSizeEdit(true));
        menu.Show(this, at);
    }


    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        var p = e.Location;
        draggingParam = false;

        if (pendingPick)
        {
            pendingPick = false;
            if (!hoverRect.IsEmpty)
            {
                sel = hoverRect;
                hoverRect = Rectangle.Empty;
                selecting = false;
                SaveLastRegion();
                // 录制/OCR 这类「框完直接交出去」的调用方不能被这两个开关截走
                bool directHandoff = OnCommit != null;
                bool saveOnce = OneShotSave;
                OneShotSave = false;
                if (!directHandoff)
                {
                    if (saveOnce) { DoSave(); return; }
                    bool autoCopyPick = Config.DirectCopy || OneShotCopy;
                    OneShotCopy = false;
                    if (autoCopyPick) { DoCopy(); return; }
                }
                NavigateToEditing();
                return;
            }
        }

        if (draggingSel)
        {
            draggingSel = false;
            sel = Rectangle.Intersect(Renderer.Norm(dragStart, p), ClientRectangle);
            if (sel.Width < 6 || sel.Height < 6)
            {
                sel = Rectangle.Empty;
                Invalidate();
                return;
            }
            selecting = false;
            SaveLastRegion();
            bool directHandoff = OnCommit != null;
            bool saveOnce2 = OneShotSave;
            OneShotSave = false;
            if (!directHandoff)
            {
                if (saveOnce2) { DoSave(); return; }
                bool autoCopy = Config.DirectCopy || OneShotCopy;
                OneShotCopy = false;
                if (autoCopy) { DoCopy(); return; }
            }
            NavigateToEditing();
            return;
        }

        handle = -1;
        movingSel = false;
        movingAnn = false;
        Cursor = Cursors.Default;

        if (annotating && drafting != null)
        {
            var d = drafting;
            drafting = null;
            annotating = false;
            bool tiny = d.Kind != Tool.Pen &&
                        Math.Abs(d.End.X - d.Start.X) < 4 && Math.Abs(d.End.Y - d.Start.Y) < 4;
            if (!tiny) { PushUndo(); anns.Add(d); LockFrozen(); }
            Invalidate();
        }
    }

    /// <summary>拖动时把鼠标点吸到（别的程序的）窗口角/边上，方便精确套住一个窗口</summary>
    Point SnapDragPoint(Point p)
    {
        var win = WindowRectAtClient(p);
        if (win.IsEmpty) return p;
        const int near = 14;
        int x = p.X, y = p.Y;
        if (Math.Abs(x - win.Left) <= near) x = win.Left;
        else if (Math.Abs(x - (win.Right - 1)) <= near) x = win.Right - 1;
        if (Math.Abs(y - win.Top) <= near) y = win.Top;
        else if (Math.Abs(y - (win.Bottom - 1)) <= near) y = win.Bottom - 1;
        return new Point(x, y);
    }

    /// <summary>四条边都已经贴到同一个窗口上时，直接把框对齐成整窗</summary>
    Rectangle SnapWholeWindow(Rectangle r, Point p)
    {
        var win = WindowRectAtClient(p);
        if (win.IsEmpty || r.Width < 4 || r.Height < 4) return r;
        const int tolerance = 10;
        bool snapL = Math.Abs(r.Left - win.Left) <= tolerance;
        bool snapT = Math.Abs(r.Top - win.Top) <= tolerance;
        bool snapR = Math.Abs(r.Right - (win.Right - 1)) <= tolerance;
        bool snapB = Math.Abs(r.Bottom - (win.Bottom - 1)) <= tolerance;
        if (!(snapL && snapT && snapR && snapB)) return r;
        var snapped = new Rectangle(win.Left, win.Top, win.Width, win.Height);
        return Rectangle.Intersect(snapped, ClientRectangle);
    }

    Rectangle WindowRectAtClient(Point p)
    {
        var abs = new Point(virtualRect.Left + p.X, virtualRect.Top + p.Y);
        var win = Native.WindowRectAt(abs);
        if (win.IsEmpty) return Rectangle.Empty;
        return new Rectangle(win.X - virtualRect.Left, win.Y - virtualRect.Top, win.Width, win.Height);
    }

    void UpdateHover(Point p)
    {
        if (hoverMode == HoverMode.Free)
        {
            if (!hoverRect.IsEmpty) { hoverRect = Rectangle.Empty; Invalidate(); }
            return;
        }

        Rectangle r;
        if (hoverMode == HoverMode.Display)
        {
            var sc = Screen.FromPoint(new Point(virtualRect.Left + p.X, virtualRect.Top + p.Y));
            r = new Rectangle(sc.Bounds.X - virtualRect.X, sc.Bounds.Y - virtualRect.Y,
                              sc.Bounds.Width, sc.Bounds.Height);
            r.Intersect(ClientRectangle);
        }
        else
        {
            var abs = new Point(virtualRect.Left + p.X, virtualRect.Top + p.Y);
            var win = Native.WindowRectAt(abs);
            if (win.IsEmpty)
            {
                if (!hoverRect.IsEmpty) { hoverRect = Rectangle.Empty; Invalidate(); }
                return;
            }
            r = new Rectangle(win.X - virtualRect.Left, win.Y - virtualRect.Top, win.Width, win.Height);
            r.Intersect(ClientRectangle);
        }

        if (r != hoverRect)
        {
            hoverRect = r;
            Invalidate();
        }
    }

    void CycleHoverMode()
    {
        hoverMode = hoverMode switch
        {
            HoverMode.Window => HoverMode.Display,
            HoverMode.Display => HoverMode.Free,
            _ => HoverMode.Window
        };
        hoverRect = Rectangle.Empty;
        UpdateHover(PointToClient(Cursor.Position));
        Invalidate();
    }

    /// <summary>一次拉起所有屏幕的覆盖层（托盘和 OCR 共用）</summary>
    public static void BeginOnAllScreens()
    {
        var f = new CaptureForm();
        f.Show();
        f.Activate();
        f.Focus();
    }

    /// <summary>把一张贴图放回编辑状态；result 会被拿去替换原贴图</summary>
    public static void EditImage(Bitmap bmp, Rectangle screenRect, Action<Bitmap> done)
    {
        if (Open.Count > 0) return;
        EditSource = bmp;
        EditRect = screenRect;
        EditDone = done;
        var f = new CaptureForm();
        f.Show();
        f.Activate();
        f.Focus();
    }

    /// <summary>编辑完成：把结果交给贴图窗口，清掉编辑态</summary>
    void FinishEditIfAny()
    {
        if (EditDone == null) return;
        var done = EditDone;
        EditDone = null;
        var shotCopy = BuildBitmap();
        try { done(shotCopy); } catch (Exception) { }
    }

    void NavigateToEditing()
    {
        if (OnCommit != null)
        {
            var handler = OnCommit;
            OnCommit = null;
            var bmp = BuildBitmap();
            CloseAll();
            handler(bmp, ScreenRegion);
            return;
        }
        modeEditing = true;
        LayoutToolbar();
        Focus();
        Invalidate();
    }

    public bool modeEditing;

    /// <summary>当前选区换算成屏幕绝对坐标</summary>
    Rectangle ScreenRegion => new Rectangle(virtualRect.Left + sel.Left, virtualRect.Top + sel.Top,
                                            sel.Width, sel.Height);

    void SaveLastRegion()
    {
        var r = ScreenRegion;
        if (r.Width <= 0 || r.Height <= 0) return;
        Config.LastRegion = r;
        Config.Save();
    }

    void ExecuteToolbar(int action)
    {
        if (action >= 0 && action < 8)
        {
            tool = (Tool)action;
            SyncParamsFromTarget();
            LayoutParamBar();
            Invalidate();
        }
        else if (action >= 10 && action < 16)
        {
            SetColor(action - 10);
        }
        else
        {
            switch (action)
            {
                case 20: Undo(); break;
                case 21: DoCopy(); break;
                case 22: DoSave(); break;
                case 23: DoPin(); break;
                case 24: CloseAll(); break;
                case 25:
                    layersOpen = !layersOpen;
                    layersHit.Clear();
                    Invalidate();
                    break;
                case 26: Redo(); break;
            }
        }
    }

    void PlaceNumber(Point p)
    {
        int n = 1;
        foreach (var a in anns) if (a.Kind == Tool.Number) n = Math.Max(n, a.Number + 1);
        PushUndo();
        anns.Add(new Annotation
        {
            Kind = Tool.Number,
            Start = p,
            End = p,
            Number = n,
            Color = Renderer.Palette[colorIndex],
            Width = 1
        });
        LockFrozen();
        Invalidate();
    }

    void BeginText(Point p)
    {
        CommitText();
        textAnchor = p;
        textBox = new TextBox
        {
            Location = new Point(p.X, Math.Max(0, p.Y - fontSize / 2 - 4)),
            Width = Math.Max(260, fontSize * 8),
            Font = new Font(string.IsNullOrEmpty(fontName) ? "Microsoft YaHei UI" : fontName,
                            Math.Max(10, fontSize), FontStyle.Bold),
            ForeColor = Renderer.Palette[colorIndex],
            // 注意：TextBox 不支持透明背景色，BackColor 的 alpha 必须是 255，
            // 否则 WinForms 直接抛 "Control does not support transparent background colors."
            BackColor = Color.FromArgb(24, 24, 26),
            BorderStyle = BorderStyle.FixedSingle
        };
        textBox.KeyDown += (s, e) =>
        {
            if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; CommitText(); }
            else if (e.KeyCode == Keys.Escape) { e.SuppressKeyPress = true; CancelText(); }
        };
        Controls.Add(textBox);
        textBox.Focus();
    }

    void CommitText()
    {
        if (textBox == null) return;
        var text = textBox.Text.Trim();
        Controls.Remove(textBox);
        textBox.Dispose();
        textBox = null;
        if (text.Length > 0)
        {
            PushUndo();
            anns.Add(new Annotation
            {
                Kind = Tool.Text,
                Start = textAnchor,
                End = textAnchor,
                Text = text,
                Color = Renderer.Palette[colorIndex],
                Width = 3,
                FontSize = Math.Max(10, fontSize),
                FontName = fontName
            });
            LockFrozen();
        }
        Focus();
        Invalidate();
    }

    void CancelText()
    {
        if (textBox == null) return;
        Controls.Remove(textBox);
        textBox.Dispose();
        textBox = null;
        Focus();
        Invalidate();
    }

    // ---------- 键盘 ----------

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        // 空格收起/展开工具栏：走 ProcessCmdKey，避免被输入法或控件吃掉
        if (keyData == Keys.Space && textBox == null)
        {
            ToggleToolbar();
            return true;
        }
        if (keyData == Keys.Tab && selecting)
        {
            CycleHoverMode();
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Alt && !loupeOn) return;
        if (e.KeyCode == Keys.Menu) { loupeOn = false; Invalidate(); return; }
        if (selecting && e.KeyCode == Keys.C && !e.Control && !e.Shift && !e.Alt)
        {
            CopyPixelColor();
            e.SuppressKeyPress = true;
            return;
        }
        if (textBox != null) return;

        if (e.KeyCode == Keys.Escape)
        {
            if (EditSource != null) { CloseAll(); return; }
            if (selecting) CloseAll();
            else
            {
                selecting = true;
                modeEditing = false;
                anns.Clear();
                sel = Rectangle.Empty;
                Invalidate();
            }
            return;
        }
        if (e.KeyCode == Keys.Tab && selecting)
        {
            CycleHoverMode();
            e.SuppressKeyPress = true;
            return;
        }
        if (e.KeyCode == Keys.Space)
        {
            ToggleToolbar();
            e.SuppressKeyPress = true;
            return;
        }
        // 隐藏操作栏 = 只读拖动态：编辑类按键全部不响应（只留 Esc 与复制/保存/贴图）
        if (toolbarHidden && !selecting)
        {
            // 收着也能撤销，不然按了没反应像坏了；顺手展开，让用户看见撤销了什么
            if (e.Control && e.KeyCode == Keys.Z)
            {
                ToggleToolbar();
                if (e.Shift) Redo(); else Undo();
                e.SuppressKeyPress = true;
                return;
            }
            if (e.Control && e.KeyCode == Keys.Y) { ToggleToolbar(); Redo(); e.SuppressKeyPress = true; return; }
            if (e.Control && e.KeyCode == Keys.C) { DoCopy(); return; }
            if (e.Control && e.KeyCode == Keys.S) { DoSave(); return; }
            if (e.Control && e.KeyCode == Keys.T) { DoPin(); return; }
            e.SuppressKeyPress = true;
            return;
        }
        if ((e.KeyCode == Keys.Delete || e.KeyCode == Keys.Back) && selectedAnn >= 0 && !selecting)
        {
            if (selectedAnn < anns.Count) { PushUndo(); anns.RemoveAt(selectedAnn); }
            selectedAnn = -1;
            ReleaseFrozen();
            Invalidate();
            return;
        }
        if (e.Control && e.KeyCode == Keys.C) { if (!selecting) DoCopy(); return; }
        if (e.Control && e.KeyCode == Keys.S) { if (!selecting) DoSave(); return; }
        if (e.Control && e.KeyCode == Keys.T) { if (!selecting) DoPin(); return; }
        if (e.Control && e.KeyCode == Keys.Z) { if (e.Shift) Redo(); else Undo(); return; }
        if (e.Control && e.KeyCode == Keys.Y) { Redo(); return; }
        if (e.KeyCode == Keys.Enter) { if (!selecting) DoCopy(); return; }

        if (!selecting && e.KeyCode == Keys.L && !e.Control && !e.Alt)
        {
            layersOpen = !layersOpen;
            layersHit.Clear();
            Invalidate();
            e.Handled = true;
            e.SuppressKeyPress = true;
            return;
        }

        // Ctrl+1..6 换色（数字键本身是切工具）
        if (!selecting && e.Control && e.KeyCode >= Keys.D1 && e.KeyCode <= Keys.D8)
        {
            SetColor(e.KeyCode - Keys.D1);
            e.SuppressKeyPress = true;
            return;
        }
        // [ / ] 微调粗细
        if (!selecting && (e.KeyCode == Keys.OemOpenBrackets || e.KeyCode == Keys.OemCloseBrackets))
        {
            NudgeWidth(e.KeyCode == Keys.OemCloseBrackets ? 1 : -1);
            e.SuppressKeyPress = true;
            return;
        }
        if (!selecting && !toolbarHidden && e.KeyCode >= Keys.D1 && e.KeyCode <= Keys.D8)
        {
            tool = (Tool)(e.KeyCode - Keys.D1);
            Invalidate();
        }
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        base.OnKeyUp(e);
        if (e.KeyCode == Keys.Menu && !loupeOn)
        {
            loupeOn = true;
            Invalidate();
        }
    }

    /// <summary>取鼠标下方那个像素的颜色，按 #RRGGBB 复制</summary>
    void CopyPixelColor()
    {
        try
        {
            var c = shot.GetPixel(Math.Max(0, Math.Min(cursorPos.X, shot.Width - 1)),
                                  Math.Max(0, Math.Min(cursorPos.Y, shot.Height - 1)));
            var hex = "#" + c.R.ToString("X2") + c.G.ToString("X2") + c.B.ToString("X2");
            for (int i = 0; i < 5; i++)
            {
                try { Clipboard.SetText(hex); break; }
                catch (Exception) { Thread.Sleep(30); }
            }
            Toast?.Invoke("已复制颜色 " + hex);
        }
        catch (Exception) { }
    }

    // ---------- 导出 ----------

    public Bitmap BuildBitmap()
    {
        if (frozen != null && sel.Width > 1 && sel.Height > 1)
        {
            var fb = new Bitmap(sel.Width, sel.Height);
            using (var fg = Graphics.FromImage(fb))
            {
                fg.InterpolationMode = InterpolationMode.HighQualityBicubic;
                fg.DrawImage(frozen, new Rectangle(0, 0, fb.Width, fb.Height));
                var fs = Renderer.Shifted(anns, -sel.X, -sel.Y);
                Renderer.Draw(fg, fs, frozen, new Rectangle(0, 0, frozen.Width, frozen.Height));
            }
            return fb;
        }
        var bounds = ClientRectangle;
        if (sel.Width > 1 && sel.Height > 1) bounds = sel;
        var bmp = new Bitmap(Math.Max(1, bounds.Width), Math.Max(1, bounds.Height));
        using (var g = Graphics.FromImage(bmp))
        {
            g.DrawImage(shot, new Rectangle(0, 0, bmp.Width, bmp.Height), bounds, GraphicsUnit.Pixel);
            var shifted = Renderer.Shifted(anns, -bounds.X, -bounds.Y);
            Renderer.Draw(g, shifted, shot, new Rectangle(-bounds.X, -bounds.Y, shot.Width, shot.Height));
        }
        return bmp;
    }

    void DoCopy()
    {
        FinishEditIfAny();
        var bmp = BuildBitmap();
        var path = Config.SaveToHistory(bmp);
        SaveLastRegion();
        Config.RecordRecent(path, ScreenRegion.X, ScreenRegion.Y, 1f);
        Native.SetClipboardImage(bmp);
        Toast?.Invoke("已复制到剪贴板" + (path != null ? "（同时存进历史）" : ""));
        CloseAll();
    }

    void DoSave()
    {
        FinishEditIfAny();
        var bmp = BuildBitmap();
        var path = Config.SaveToHistory(bmp);
        SaveLastRegion();
        Config.RecordRecent(path, ScreenRegion.X, ScreenRegion.Y, 1f);
        using var dlg = new SaveFileDialog
        {
            Filter = "PNG 图片|*.png|JPEG 图片|*.jpg",
            FileName = "SnipSpot-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".png"
        };
        SaveDir.Apply(dlg, Environment.GetFolderPath(Environment.SpecialFolder.MyPictures));
        if (dlg.ShowDialog() == DialogResult.OK)
        {
            var fmt = dlg.FileName.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase)
                ? System.Drawing.Imaging.ImageFormat.Jpeg
                : System.Drawing.Imaging.ImageFormat.Png;
            bmp.Save(dlg.FileName, fmt);
            SaveDir.Note(dlg.FileName);
            Toast?.Invoke("已保存：" + Path.GetFileName(dlg.FileName));
        }
        CloseAll();
    }

    void DoPin()
    {
        FinishEditIfAny();
        var bmp = BuildBitmap();
        var path = Config.SaveToHistory(bmp);
        SaveLastRegion();
        var pos = new Point(virtualRect.Left + sel.Left, virtualRect.Top + sel.Top);
        Config.RecordRecent(path, pos.X, pos.Y, 1f);
        var pin = PinForm.Create(bmp, pos);
        pin.HistoryPath = path;   // 关贴图时把拖动/缩放后的现场写回这条记录
        CloseAll();
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        flashTimer?.Stop();
        flashTimer?.Dispose();
        flashTimer = null;
        base.OnFormClosed(e);
    }

    public static void CloseAll()
    {
        foreach (var f in Open.ToList()) f.Close();
    }
}