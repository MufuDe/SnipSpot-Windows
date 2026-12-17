using System.Drawing.Drawing2D;

namespace SnipSpot;

/// <summary>四点透视校正：拖四个角，把拍歪的四边形拉直成正矩形</summary>
class PerspectiveForm : Form
{
    public static readonly List<PerspectiveForm> Open = new List<PerspectiveForm>();

    readonly Bitmap shot;
    readonly Rectangle virtualBounds;
    readonly PointF[] quad = new PointF[4];
    int dragIndex = -1;
    int dragEdge = -1;          // 正在拖的那条边（整边平移）
    PointF dragEdgeFrom;
    PointF[] dragEdgeBase;
    int hoverIndex = -1;        // 鼠标悬停的角点：给高亮反馈，别让人猜能不能抓
    int hoverEdge = -1;
    int selected = -1;          // 键盘微调的目标角点（数字键 1–4 选）
    bool dragWhole;
    PointF dragWholeFrom;
    PointF[] dragWholeBase;
    Bitmap preview;
    Size previewSize;               // 当前预览图的实际像素（面板尺寸由它推出来）
    readonly System.Windows.Forms.Timer previewTimer;
    bool dirty = true;

    // 底部操作条：与 mac 1.11.11 同一套（重选四点 / 宽 × 高 / 校正并编辑）
    Rectangle barRect, resetRect, okRect;
    TextBox wBox, hBox;
    Size outSize;                   // 输出像素；拖角点时自动跟着四边形走，手改了就以手改的为准
    int hoverBtn = -1;              // 悬停的按钮：0 重选四点、1 校正并编辑
    static readonly Color BarFill = Color.FromArgb(240, 28, 28, 30);   // 与 mac 0.78 黑压在屏上等效
    static readonly Color FieldFill = Color.FromArgb(55, 55, 58);      // 条底上叠白 0.14 的实色近似
    static readonly Color Accent = Color.FromArgb(160, 90, 255);       // 与四边形边线同色

    public PerspectiveForm()
    {
        virtualBounds = Native.VirtualScreen;
        shot = new Bitmap(virtualBounds.Width, virtualBounds.Height);
        using (var g = Graphics.FromImage(shot))
            g.CopyFromScreen(virtualBounds.Location, Point.Empty, virtualBounds.Size);

        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        Bounds = virtualBounds;
        TopMost = true;
        ShowInTaskbar = false;
        DoubleBuffered = true;
        KeyPreview = true;
        Cursor = Cursors.Cross;
        BackColor = Color.Black;

        DefaultQuad();
        selected = 0;                   // 与 mac 一致：进来就选中第一个角点（紫）
        outSize = NaturalSize();

        wBox = MakeSizeBox();
        hBox = MakeSizeBox();
        Controls.Add(wBox);
        Controls.Add(hBox);
        LayoutBar();
        SyncSizeFields();

        previewTimer = new System.Windows.Forms.Timer { Interval = 90 };
        previewTimer.Tick += (s, e) => { if (dirty) { RenderPreview(); dirty = false; } };
        previewTimer.Start();
        Open.Add(this);
    }

    /// <summary>新尺寸输入框：无边框、深底白字、居中，跟 mac 的 NSTextField 观感对齐</summary>
    TextBox MakeSizeBox()
    {
        var t = new TextBox
        {
            BorderStyle = BorderStyle.None,
            BackColor = FieldFill,
            ForeColor = Color.White,
            TextAlign = HorizontalAlignment.Center,
            Font = new Font("Microsoft YaHei UI", 12f, GraphicsUnit.Pixel),
            MaxLength = 5
        };
        t.KeyDown += (s, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                ApplyFields();
                ActiveControl = null;      // 回车 = 收起输入焦点（不直接提交，免得改尺寸时误出图）
                e.SuppressKeyPress = true;
            }
            else if (e.KeyCode == Keys.Escape)
            {
                ActiveControl = null;
                e.SuppressKeyPress = true;
            }
        };
        t.LostFocus += (s, e) => ApplyFields();
        // 指针进了输入框，Form 收不到 mousemove：顺手把按钮的悬停态清掉，免得亮着不动
        t.MouseEnter += (s, e) => { if (hoverBtn != -1) { hoverBtn = -1; Invalidate(); } };
        return t;
    }

    /// <summary>按四边形尺寸算自然输出像素（与 mac Perspective.naturalSize 的口径一致）</summary>
    Size NaturalSize()
    {
        double topW = Dist(quad[0], quad[1]);
        double bottomW = Dist(quad[3], quad[2]);
        double leftH = Dist(quad[0], quad[3]);
        double rightH = Dist(quad[1], quad[2]);
        return new Size(Math.Max(16, (int)Math.Round((topW + bottomW) / 2)),
                        Math.Max(16, (int)Math.Round((leftH + rightH) / 2)));
    }

    /// <summary>条的几何：436×48 居中靠底，按钮/输入框按 mac 的同一串偏移排</summary>
    void LayoutBar()
    {
        const int w = 436, h = 48;
        int x = Math.Min(Math.Max(16, (Width - w) / 2), Math.Max(16, Width - w - 16));
        int y = Height - h - 56;
        barRect = new Rectangle(x, y, w, h);

        int cursor = x + 12;
        resetRect = new Rectangle(cursor, y + 9, 84, 30);
        cursor += 84 + 10;
        wBox.Bounds = new Rectangle(cursor, y + 13, 70, 22);
        cursor += 70 + 22;
        hBox.Bounds = new Rectangle(cursor, y + 13, 70, 22);
        cursor += 70 + 12;
        okRect = new Rectangle(cursor, y + 9, 122, 30);
    }

    /// <summary>输入框 → outSize。夹在 16..16384，避免手滑输入把内存打爆</summary>
    /// <summary>重选四点：回到默认四点并让尺寸跟着走（按钮与 R 键共用）</summary>
    void ResetQuad()
    {
        DefaultQuad();
        selected = 0;                   // mac 的 resetQuadPoints 也是把活跃角点复位到第一个
        hoverIndex = -1;
        hoverEdge = -1;
        SizeFollowQuad();
        dirty = true;
        RepaintNow();
    }

    void ApplyFields()
    {
        if (IsDisposed || Disposing) return;     // 关窗时控件释放也会触发 LostFocus，别在这里再画一遍
        int w = ParseBox(wBox), h = ParseBox(hBox);
        outSize = new Size(w, h);
        SyncSizeFields();
        dirty = true;
        Invalidate();
    }

    static int ParseBox(TextBox t)
    {
        int v;
        if (!int.TryParse(t.Text, out v)) v = 0;
        return Math.Clamp(v, 16, 16384);
    }

    /// <summary>outSize → 输入框（拖角点、复位时同步）</summary>
    void SyncSizeFields()
    {
        if (wBox != null && wBox.Text != outSize.Width.ToString()) wBox.Text = outSize.Width.ToString();
        if (hBox != null && hBox.Text != outSize.Height.ToString()) hBox.Text = outSize.Height.ToString();
    }

    /// <summary>拖完四边形：尺寸跟着走（mac 同款做法），然后刷新输入框</summary>
    void SizeFollowQuad()
    {
        outSize = NaturalSize();
        SyncSizeFields();
    }

    const int GrabCorner = 30;  // 角点抓取半径，比 mac 的 22pt 视觉半径再宽一点，好抓
    const int GrabEdge = 22;    // 边中点抓取半径

    static readonly string[] Labels = { "左上", "右上", "右下", "左下" };

    /// <summary>
    /// 默认四点。优先套住「光标下那个窗口」（与 mac 的 defaultQuadPoints 一致：
    /// hoverRect 宽高都 > 40 就用它），否则退回居中内缩 18% / 16%。
    /// 光标下是桌面/全屏窗口时不用它——那样四点会正好压在屏幕边角，反而更难抓。
    /// </summary>
    void DefaultQuad()
    {
        var list = BuildPresets();
        SetQuadFromRect(list.Count > 0 ? list[0].rect : InsetQuadRect());
    }

    /// <summary>居中内缩 18% / 16% 的默认框</summary>
    Rectangle InsetQuadRect()
    {
        float w = Width, h = Height;
        return Rectangle.Round(new RectangleF(w * 0.18f, h * 0.16f, w * 0.64f, h * 0.68f));
    }

    /// <summary>
    /// 空格循环的三个候选框：光标下的窗口 → 光标所在屏幕 → 居中默认框。
    /// 无效的（太空、太小、重复）自动跳过，所以列表长度 1–3。
    /// </summary>
    List<(Rectangle rect, string name)> BuildPresets()
    {
        var list = new List<(Rectangle, string)>();
        if (TryHoverWindow(out var win)) list.Add((win, "光标下的窗口"));

        try
        {
            var sc = Screen.FromPoint(Cursor.Position).Bounds;
            var r = new Rectangle(sc.X - virtualBounds.Left, sc.Y - virtualBounds.Top, sc.Width, sc.Height);
            r.Intersect(new Rectangle(0, 0, Width, Height));
            if (r.Width > 40 && r.Height > 40 && (list.Count == 0 || list[0].Item1 != r))
                list.Add((r, "光标所在屏幕"));
        }
        catch (Exception) { }

        var inset = InsetQuadRect();
        if (list.Count == 0 || list[list.Count - 1].Item1 != inset)
            list.Add((inset, "居中默认框"));
        return list;
    }

    Rectangle QuadBounds()
    {
        float l = quad.Min(p => p.X), t = quad.Min(p => p.Y);
        float r = quad.Max(p => p.X), b = quad.Max(p => p.Y);
        return Rectangle.Round(new RectangleF(l, t, Math.Max(1, r - l), Math.Max(1, b - t)));
    }

    /// <summary>
    /// 空格换候选框。当前四点相对自己外接框的比例不变地搬到新框上——
    /// 已经拖过的微调（比如某个角往里收了 20px）会按比例保留，不会被抹平。
    /// </summary>
    void CyclePreset(int dir)
    {
        var list = BuildPresets();
        if (list.Count == 0) return;

        var cur = QuadBounds();
        int nearest = 0;
        double best = double.MaxValue;
        for (int i = 0; i < list.Count; i++)
        {
            var r = list[i].rect;
            double d = Math.Abs(r.X - cur.X) + Math.Abs(r.Y - cur.Y)
                     + Math.Abs(r.Width - cur.Width) + Math.Abs(r.Height - cur.Height);
            if (d < best) { best = d; nearest = i; }
        }
        int idx = ((nearest + dir) % list.Count + list.Count) % list.Count;
        var target = list[idx].rect;

        // 归一化基准：如果现在还基本贴着某个候选（总和差 < 80px），就用那个候选当基准，
        // 这样「整体往里收了 10%」这种微调也会按比例带过去；否则退回四点自己的外接框。
        var baseRect = best < 80 ? list[nearest].rect : cur;
        if (baseRect.Width > 1 && baseRect.Height > 1)
        {
            for (int i = 0; i < 4; i++)
            {
                double u = (quad[i].X - baseRect.Left) / (double)baseRect.Width;
                double v = (quad[i].Y - baseRect.Top) / (double)baseRect.Height;
                float nx = (float)(target.Left + u * target.Width);
                float ny = (float)(target.Top + v * target.Height);
                quad[i] = new PointF(
                    Math.Clamp(nx, 0, Width),
                    Math.Clamp(ny, 0, Height));
            }
        }
        else SetQuadFromRect(target);

        SizeFollowQuad();
        RepaintNow();

        var abs = new Rectangle(target.X + virtualBounds.Left, target.Y + virtualBounds.Top,
                                target.Width, target.Height);
        TipChip.Show($"候选框 {idx + 1}/{list.Count} · {list[idx].name}", abs, 1500);
    }

    void SetQuadFromRect(Rectangle r)
    {
        quad[0] = new PointF(r.Left, r.Top);
        quad[1] = new PointF(r.Right, r.Top);
        quad[2] = new PointF(r.Right, r.Bottom);
        quad[3] = new PointF(r.Left, r.Bottom);
    }

    /// <summary>光标下窗口的矩形（换成窗体本地坐标）；不合适就返回 false</summary>
    bool TryHoverWindow(out Rectangle local)
    {
        local = Rectangle.Empty;
        try
        {
            var win = Native.WindowRectAt(Cursor.Position);
            if (win.IsEmpty) return false;
            var r = new Rectangle(win.X - virtualBounds.Left, win.Y - virtualBounds.Top, win.Width, win.Height);
            r.Intersect(new Rectangle(0, 0, Width, Height));
            if (r.Width <= 40 || r.Height <= 40) return false;
            // 桌面或最大化到整屏的那一层：套上去等于没套，四点还会贴死在屏幕边角
            if (r.Left <= 0 && r.Top <= 0 && r.Right >= Width - 1 && r.Bottom >= Height - 1) return false;
            // 窗口边界上通常压着 1px 描边 / 圆角抗锯齿，四点正好落在边界线上
            // 校正出来的图会带一圈边——往里让 1px（与 mac 1.11.13 同口径）
            local = Rectangle.Inflate(r, -1, -1);
            return true;
        }
        catch (Exception) { return false; }
    }

    PointF EdgeMid(int i)
        => new PointF((quad[i].X + quad[(i + 1) % 4].X) / 2, (quad[i].Y + quad[(i + 1) % 4].Y) / 2);

    /// <summary>拖完立刻同步重画：Invalidate 只是把重绘挂到消息队列，拖动时会明显慢半拍</summary>
    void RepaintNow()
    {
        dirty = true;
        Invalidate();
        Update();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (wBox != null) LayoutBar();
    }

    protected override void OnClosed(EventArgs e)
    {
        previewTimer.Stop();
        preview?.Dispose();
        wBox?.Dispose();
        hBox?.Dispose();
        Open.Remove(this);
        base.OnClosed(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.InterpolationMode = InterpolationMode.NearestNeighbor;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        g.DrawImage(shot, ClientRectangle);

        // 四边形外部压暗，内部原样显示
        using (var path = new GraphicsPath())
        {
            path.AddRectangle(ClientRectangle);
            using var inner = new GraphicsPath();
            inner.AddPolygon(quad);
            path.SetMarkers();
            var region = new Region(path);
            region.Exclude(inner);
            using var dim = new SolidBrush(Color.FromArgb(120, 0, 0, 0));
            g.FillRegion(dim, region);
            region.Dispose();
        }

        using (var pen = new Pen(Color.FromArgb(160, 90, 255), 2f))
            g.DrawPolygon(pen, quad);
        using (var dashed = new Pen(Color.FromArgb(230, 255, 255, 255), 1f) { DashStyle = DashStyle.Dash })
            g.DrawPolygon(dashed, quad);

        // 预览面板先画：四个角的把手永远盖在它上面，不会被缩略图吃掉
        DrawPreview(g);

        // 角点手柄：观感按 mac 1.11.11 —— 选中紫实心 / 未选中白实心，统一一圈黑 0.35，
        // 数字画在圆内居中（选中白字、未选中黑字），角点名字单独画在圆右侧
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var numFont = new Font("Consolas", 10f, FontStyle.Bold, GraphicsUnit.Pixel))
        using (var nameFont = new Font("Microsoft YaHei UI", 10f, GraphicsUnit.Pixel))
        {
            for (int i = 0; i < 4; i++)
            {
                var p = quad[i];
                bool hot = i == selected || (i == hoverIndex && dragIndex < 0);
                float r = hot ? 9f : 7f;

                using (var fill = new SolidBrush(hot ? Accent : Color.White))
                    g.FillEllipse(fill, p.X - r, p.Y - r, r * 2, r * 2);
                using (var ring = new Pen(Color.FromArgb(90, 0, 0, 0), 1f))
                    g.DrawEllipse(ring, p.X - r, p.Y - r, r * 2, r * 2);

                var num = (i + 1).ToString();
                var nsize = g.MeasureString(num, numFont);
                using (var nb = new SolidBrush(hot ? Color.White : Color.Black))
                    g.DrawString(num, numFont, nb, p.X - nsize.Width / 2f, p.Y - nsize.Height / 2f);

                var name = Labels[i];
                var lsize = g.MeasureString(name, nameFont);
                float lx = p.X + r + 4, ly = p.Y - lsize.Height / 2f;
                // 白字压在浅色截图上读不出来：先四向 1px 描一圈黑边（与 mac 1.11.14 同口径）
                using (var edge = new SolidBrush(Color.FromArgb(166, 0, 0, 0)))
                {
                    g.DrawString(name, nameFont, edge, lx + 1, ly);
                    g.DrawString(name, nameFont, edge, lx - 1, ly);
                    g.DrawString(name, nameFont, edge, lx, ly + 1);
                    g.DrawString(name, nameFont, edge, lx, ly - 1);
                }
                using (var lb = new SolidBrush(Color.FromArgb(242, 255, 255, 255)))
                    g.DrawString(name, nameFont, lb, lx, ly);
            }

            // 四条边的中点：拖它整条边平移（角点单独拖只是转一个角，整边挪更常用）
            // Windows 独有；做成与角点同一套语言：半透明白圆角小块 + 黑 0.35 细边，悬停变实
            for (int i = 0; i < 4; i++)
            {
                var m = EdgeMid(i);
                bool hot = i == dragEdge || (i == hoverEdge && dragEdge < 0);
                var box = new RectangleF(m.X - 4.5f, m.Y - 4.5f, 9f, 9f);
                using (var path = RoundRect(Rectangle.Round(box), 2))
                {
                    using (var f = new SolidBrush(Color.FromArgb(hot ? 235 : 150, 255, 255, 255)))
                        g.FillPath(f, path);
                    using (var p2 = new Pen(Color.FromArgb(90, 0, 0, 0), 1f))
                        g.DrawPath(p2, path);
                }
            }
        }
        g.SmoothingMode = SmoothingMode.Default;

        DrawBar(g);
        DrawHint(g);
    }

    /// <summary>圆角矩形（GDI+ 没有现成圆角）</summary>
    static GraphicsPath RoundRect(Rectangle r, int radius)
    {
        int d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
        var path = new GraphicsPath();
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d - 1, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d - 1, r.Bottom - d - 1, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d - 1, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    void DrawBar(Graphics g)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;

        using (var bg = RoundRect(barRect, 12))
        using (var brush = new SolidBrush(BarFill))
            g.FillPath(brush, bg);

        using var btnFont = new Font("Microsoft YaHei UI", 13f, GraphicsUnit.Pixel);

        void Button(Rectangle r, string title, bool accent, bool hot)
        {
            using (var p = RoundRect(r, 8))
            {
                Color c;
                if (accent) c = hot ? ControlPaint.Light(Accent, 0.12f) : Accent;
                else
                {
                    // 白 0.14（常态）/ 0.22（悬停）压在条底上，GDI+ 不支持真半透明，算成实色
                    double a = hot ? 0.22 : 0.14;
                    c = Color.FromArgb(
                        (int)(a * 255 + (1 - a) * 29),
                        (int)(a * 255 + (1 - a) * 29),
                        (int)(a * 255 + (1 - a) * 30));
                }
                using (var brush = new SolidBrush(c))
                    g.FillPath(brush, p);
            }
            var size = g.MeasureString(title, btnFont);
            using var fg = new SolidBrush(Color.White);
            g.DrawString(title, btnFont, fg,
                r.X + (r.Width - size.Width) / 2f, r.Y + (r.Height - size.Height) / 2f);
        }

        Button(resetRect, "重选四点", false, hoverBtn == 0);
        Button(okRect, "校正并编辑 ⏎", true, hoverBtn == 1);

        // 两个输入框之间的 ×
        using var xFont = new Font("Consolas", 12f, GraphicsUnit.Pixel);
        using var xBrush = new SolidBrush(Color.FromArgb(180, 255, 255, 255));
        float mid = (wBox.Right + hBox.Left) / 2f;
        var xs = g.MeasureString("×", xFont);
        g.DrawString("×", xFont, xBrush, mid - xs.Width / 2f, barRect.Y + 18);

        g.SmoothingMode = SmoothingMode.Default;
    }

    /// <summary>底部居中的一行提示（mac 是 drawQuadHint，位置、字号、圆角都照抄）</summary>
    void DrawHint(Graphics g)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var font = new Font("Microsoft YaHei UI", 12f, GraphicsUnit.Pixel);
        const string text = "拖角点对准四角 · 拖边中点整边平移 · 拖内部整体移动 · Tab/1-4 换点 · 方向键微调 · 空格换候选框 · R 重选 · ⏎ 校正 · Esc 退出";
        var size = g.MeasureString(text, font);
        var r = new Rectangle(
            (Width - (int)size.Width - 24) / 2,
            16,
            (int)size.Width + 24,
            (int)size.Height + 12);
        using (var p = RoundRect(r, 8))
        using (var bg = new SolidBrush(Color.FromArgb(153, 0, 0, 0)))
            g.FillPath(bg, p);
        using var fg = new SolidBrush(Color.FromArgb(235, 255, 255, 255));
        g.DrawString(text, font, fg, r.X + 12, r.Y + 6);
        g.SmoothingMode = SmoothingMode.Default;
    }

    static double Dist(PointF a, PointF b)
    {
        double dx = a.X - b.X, dy = a.Y - b.Y;
        return Math.Sqrt(dx * dx + dy * dy);
    }

    static double DistToRect(PointF p, Rectangle r)
    {
        double dx = Math.Max(Math.Max(r.Left - p.X, 0), p.X - r.Right);
        double dy = Math.Max(Math.Max(r.Top - p.Y, 0), p.Y - r.Bottom);
        return Math.Sqrt(dx * dx + dy * dy);
    }

    /// <summary>
    /// 预览面板放哪个角：默认右上；只要有角被它压住就换到离四个角最远的那个角
    /// （顺序 右上 → 左上 → 左下 → 右下，平分时优先前面的；和底部操作条打架直接扣分）
    /// </summary>
    Rectangle PreviewBox()
    {
        const int m = 20;   // 与 mac quadPanelRect 的边距一致
        var pv = previewSize.Width > 0 ? previewSize : PreviewTargetSize();
        // mac 的 quadPanelSize：图 + 左右各 10，上下各 10 加底部 18 的标题栏
        var size = new Size(pv.Width + 20, pv.Height + 20 + 18);
        var cands = new[]
        {
            new Rectangle(Width - size.Width - m, m, size.Width, size.Height),
            new Rectangle(m, m, size.Width, size.Height),
            new Rectangle(m, Height - size.Height - m, size.Width, size.Height),
            new Rectangle(Width - size.Width - m, Height - size.Height - m, size.Width, size.Height)
        };
        var bar = Rectangle.Inflate(barRect, 8, 8);
        var best = cands[0];
        double bestScore = double.MinValue;
        for (int i = 0; i < cands.Length; i++)
        {
            var r = cands[i];
            if (r.Left < -1 || r.Top < -1 || r.Right > Width + 1 || r.Bottom > Height + 1) continue;
            double score = double.MaxValue;
            foreach (var q in quad) score = Math.Min(score, DistToRect(q, r));
            if (r.IntersectsWith(bar)) score -= 400;
            score -= i * 0.5;
            if (score > bestScore) { bestScore = score; best = r; }
        }
        return best;
    }

    void DrawPreview(Graphics g)
    {
        var box = PreviewBox();
        // 拖某个角、而那个角还压在面板里：面板半透明，别把角点盖死
        // 判据与 mac 一致：面板外扩 14，被「正在拖的那个角」（没在拖就是全部角）命中则淡出
        bool faded = false;
        if (dragIndex >= 0)
        {
            var one = Rectangle.Inflate(box, 14, 14);
            if (one.Contains(Point.Round(quad[dragIndex]))) faded = true;
        }
        else
        {
            var big = Rectangle.Inflate(box, 14, 14);
            foreach (var q in quad) if (big.Contains(Point.Round(q))) { faded = true; break; }
        }

        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var card = RoundRect(box, 10))
        {
            using (var bg = new SolidBrush(Color.FromArgb(faded ? 66 : 184, 0, 0, 0)))
                g.FillPath(bg, card);
            using (var edge = new Pen(Color.FromArgb(faded ? 26 : 41, 255, 255, 255), 1f))
                g.DrawPath(edge, card);
        }
        g.SmoothingMode = SmoothingMode.Default;

        const int pad = 10, capH = 18;
        if (preview != null)
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.DrawImage(preview, new Rectangle(box.X + pad, box.Y + pad + capH, preview.Width, preview.Height));
        }

        using var font = new Font("Consolas", 11f, GraphicsUnit.Pixel);
        using var brush = new SolidBrush(Color.FromArgb(faded ? 140 : 230, 255, 255, 255));
        // 标题在底部（mac 是 panel.minY + 4），带当前输出尺寸
        g.DrawString("校正预览 · " + outSize.Width + " × " + outSize.Height, font, brush,
                     box.X + pad, box.Bottom - capH + 2);
    }

    /// <summary>预览该渲染多大：mac 的 k = min(340/输出宽, 240/输出高, 1)，小图不放大</summary>
    Size PreviewTargetSize()
    {
        const double boxW = 340, boxH = 240;
        double k = Math.Min(Math.Min(boxW / Math.Max(1, outSize.Width), boxH / Math.Max(1, outSize.Height)), 1);
        return new Size(
            Math.Max(16, (int)Math.Round(outSize.Width * k)),
            Math.Max(16, (int)Math.Round(outSize.Height * k)));
    }

    void RenderPreview()
    {
        try
        {
            var target = PreviewTargetSize();
            var old = preview;
            preview = Warp.Rectify(shot, quad, target);
            previewSize = target;
            old?.Dispose();
        }
        catch (Exception) { }
        Invalidate();
    }

    int HitCorner(PointF p)
    {
        for (int i = 0; i < 4; i++)
            if (Dist(quad[i], p) <= GrabCorner) return i;
        return -1;
    }

    int HitEdge(PointF p)
    {
        for (int i = 0; i < 4; i++)
            if (Dist(EdgeMid(i), p) <= GrabEdge) return i;
        return -1;
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        var p = e.Location;

        // 操作条优先：点在条上就不要把底下的角点/四边形拖走
        if (resetRect.Contains(p)) { ResetQuad(); return; }
        if (okRect.Contains(p)) { Commit(); return; }
        if (barRect.Contains(p)) return;

        int ci = HitCorner(p);
        if (ci >= 0)
        {
            dragIndex = ci;
            selected = ci;
            hoverIndex = ci;
            Cursor = Cursors.Hand;
            Invalidate();
            return;
        }
        int ei = HitEdge(p);
        if (ei >= 0)
        {
            dragEdge = ei;
            dragEdgeFrom = p;
            dragEdgeBase = (PointF[])quad.Clone();
            selected = ei;                       // 键盘微调顺手落在这一条边的起点角上
            hoverEdge = ei;
            Cursor = Cursors.SizeAll;
            Invalidate();
            return;
        }
        if (PointInQuad(p))
        {
            dragWhole = true;
            dragWholeFrom = p;
            dragWholeBase = (PointF[])quad.Clone();
            Cursor = Cursors.SizeAll;
        }
    }

    bool PointInQuad(PointF p)
    {
        bool inside = false;
        for (int i = 0, j = 3; i < 4; j = i++)
        {
            if (((quad[i].Y > p.Y) != (quad[j].Y > p.Y)) &&
                (p.X < (quad[j].X - quad[i].X) * (p.Y - quad[i].Y) / (quad[j].Y - quad[i].Y) + quad[i].X))
                inside = !inside;
        }
        return inside;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var p = (PointF)e.Location;
        if (dragIndex >= 0)
        {
            quad[dragIndex] = p;
            SizeFollowQuad();
            RepaintNow();
            return;
        }
        if (dragEdge >= 0)
        {
            // 整边平移：这条边的两个端点一起走
            float dx = p.X - dragEdgeFrom.X, dy = p.Y - dragEdgeFrom.Y;
            int a = dragEdge, b = (dragEdge + 1) % 4;
            quad[a] = new PointF(dragEdgeBase[a].X + dx, dragEdgeBase[a].Y + dy);
            quad[b] = new PointF(dragEdgeBase[b].X + dx, dragEdgeBase[b].Y + dy);
            SizeFollowQuad();
            RepaintNow();
            return;
        }
        if (dragWhole)
        {
            float dx = p.X - dragWholeFrom.X, dy = p.Y - dragWholeFrom.Y;
            for (int i = 0; i < 4; i++)
                quad[i] = new PointF(dragWholeBase[i].X + dx, dragWholeBase[i].Y + dy);
            SizeFollowQuad();
            RepaintNow();
            return;
        }

        // 操作条上的按钮：悬停发亮 + 手型
        var pi = Point.Round(p);
        int hb = resetRect.Contains(pi) ? 0 : okRect.Contains(pi) ? 1 : -1;
        if (hb != hoverBtn) { hoverBtn = hb; Invalidate(); }
        if (hb >= 0)
        {
            Cursor = Cursors.Hand;
            hoverIndex = -1;
            hoverEdge = -1;
            return;
        }
        if (barRect.Contains(pi)) { Cursor = Cursors.Default; return; }

        // 悬停反馈：靠近角点/边中点就变手型 + 高亮，不用试才知道能不能抓
        int hc = HitCorner(p);
        int he = hc >= 0 ? -1 : HitEdge(p);
        if (hc != hoverIndex || he != hoverEdge)
        {
            hoverIndex = hc;
            hoverEdge = he;
            Invalidate();
        }
        Cursor = hc >= 0 ? Cursors.Hand : he >= 0 ? Cursors.SizeAll : PointInQuad(p) ? Cursors.SizeAll : Cursors.Cross;
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (dragIndex >= 0) hoverIndex = dragIndex;
        if (dragEdge >= 0) hoverEdge = dragEdge;
        dragIndex = -1;
        dragEdge = -1;
        dragWhole = false;
        Invalidate();
    }

    protected override void OnDoubleClick(EventArgs e)
    {
        base.OnDoubleClick(e);
        // 双击角点/边中点：回到初始四点，省得一个个拖回来
        var p = PointToClient(Cursor.Position);
        if (HitCorner(p) >= 0 || HitEdge(p) >= 0) ResetQuad();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);

        // 正在宽高框里打字：除了 Enter/Esc（由输入框自己收尾），别让方向键、数字键跑去挪角点
        if (ActiveControl is TextBox) return;

        // 空格换候选框（Shift+空格反向）：光标窗口 → 所在屏幕 → 居中默认框
        if (e.KeyCode == Keys.Space)
        {
            CyclePreset(e.Shift ? -1 : 1);
            e.Handled = true;
            e.SuppressKeyPress = true;
            return;
        }

        // Tab 换角点（mac 同款；不换控件焦点）
        if (e.KeyCode == Keys.Tab)
        {
            selected = selected < 0 ? 0 : (selected + 1) % 4;
            Invalidate();
            e.Handled = true;
            e.SuppressKeyPress = true;
            return;
        }
        if (e.KeyCode == Keys.D1 || e.KeyCode == Keys.NumPad1) { selected = 0; Invalidate(); return; }
        if (e.KeyCode == Keys.D2 || e.KeyCode == Keys.NumPad2) { selected = 1; Invalidate(); return; }
        if (e.KeyCode == Keys.D3 || e.KeyCode == Keys.NumPad3) { selected = 2; Invalidate(); return; }
        if (e.KeyCode == Keys.D4 || e.KeyCode == Keys.NumPad4) { selected = 3; Invalidate(); return; }
        if (e.KeyCode == Keys.Escape)
        {
            // 正在拖就先把这一笔收回去，再按一次才退出
            if (dragIndex >= 0 || dragEdge >= 0 || dragWhole)
            {
                if (dragWhole) { for (int i = 0; i < 4; i++) quad[i] = dragWholeBase[i]; }
                else if (dragEdge >= 0)
                {
                    int a = dragEdge, b = (dragEdge + 1) % 4;
                    quad[a] = dragEdgeBase[a];
                    quad[b] = dragEdgeBase[b];
                }
                dragIndex = -1; dragEdge = -1; dragWhole = false;
                RepaintNow();
                return;
            }
            Close();
            return;
        }
        if (e.KeyCode == Keys.Enter) { Commit(); return; }
        if (e.KeyCode == Keys.R && !e.Control && !e.Alt) { ResetQuad(); return; }
        int step = e.Shift ? 10 : 1;
        int dx = 0, dy = 0;
        if (e.KeyCode == Keys.Left) dx = -step;
        else if (e.KeyCode == Keys.Right) dx = step;
        else if (e.KeyCode == Keys.Up) dy = -step;
        else if (e.KeyCode == Keys.Down) dy = step;
        if (dx != 0 || dy != 0)
        {
            if (selected >= 0)
            {
                // 选了角点就只动它，没选就整体挪
                quad[selected] = new PointF(quad[selected].X + dx, quad[selected].Y + dy);
            }
            else
            {
                for (int i = 0; i < 4; i++) quad[i] = new PointF(quad[i].X + dx, quad[i].Y + dy);
            }
            RepaintNow();
        }
    }

    void Commit()
    {
        ApplyFields();                       // 万一还在输入框里没失焦，先按框里的值来
        var warped = Warp.Rectify(shot, quad, outSize);
        Config.SaveToHistory(warped);
        Native.SetClipboardImage(warped);
        var minX = quad.Min(p => p.X);
        var minY = quad.Min(p => p.Y);
        PinForm.Create(warped, new Point(virtualBounds.Left + (int)minX, virtualBounds.Top + (int)minY));
        Close();
    }
}

/// <summary>单应性变换（把任意四边形拉直成矩形），双线性采样</summary>
static class Warp
{
    public static Bitmap Rectify(Bitmap src, PointF[] quad, Size outSize)
    {
        double[] h = Solve(quad);
        var dst = new Bitmap(outSize.Width, outSize.Height);

        var rect = new Rectangle(0, 0, src.Width, src.Height);
        var data = src.LockBits(rect, System.Drawing.Imaging.ImageLockMode.ReadOnly,
                                System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        var dstData = dst.LockBits(new Rectangle(0, 0, dst.Width, dst.Height),
                                   System.Drawing.Imaging.ImageLockMode.WriteOnly,
                                   System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        try
        {
            int sw = src.Width, sh = src.Height, dw = dst.Width, dh = dst.Height;
            int stride = data.Stride;
            int dstride = dstData.Stride;
            var sp = new byte[stride * sh];
            System.Runtime.InteropServices.Marshal.Copy(data.Scan0, sp, 0, sp.Length);
            var dp = new byte[dstride * dh];

            for (int y = 0; y < dh; y++)
            {
                double v = (y + 0.5) / dh;
                for (int x = 0; x < dw; x++)
                {
                    double u = (x + 0.5) / dw;
                    double den = h[6] * u + h[7] * v + 1.0;
                    double sx = (h[0] * u + h[1] * v + h[2]) / den;
                    double sy = (h[3] * u + h[4] * v + h[5]) / den;
                    int o = y * dstride + x * 4;
                    if (sx < 0 || sy < 0 || sx >= sw - 1 || sy >= sh - 1) continue;
                    int x0 = (int)sx, y0 = (int)sy;
                    double fx = sx - x0, fy = sy - y0;
                    int i00 = (y0 * stride) + x0 * 4;
                    int i10 = i00 + 4;
                    int i01 = i00 + stride;
                    int i11 = i01 + 4;
                    for (int c = 0; c < 3; c++)
                    {
                        double a = sp[i00 + c] * (1 - fx) + sp[i10 + c] * fx;
                        double b = sp[i01 + c] * (1 - fx) + sp[i11 + c] * fx;
                        dp[o + c] = (byte)Math.Clamp((int)Math.Round(a * (1 - fy) + b * fy), 0, 255);
                    }
                    dp[o + 3] = 255;
                }
            }
            System.Runtime.InteropServices.Marshal.Copy(dp, 0, dstData.Scan0, dp.Length);
        }
        finally
        {
            src.UnlockBits(data);
            dst.UnlockBits(dstData);
        }
        return dst;
    }

    /// <summary>解 8x8 线性系统，得到单位方格 → 四边形的单应矩阵</summary>
    static double[] Solve(PointF[] q)
    {
        var m = new double[8, 9];
        double[][] uv = { new double[] { 0, 0 }, new double[] { 1, 0 }, new double[] { 1, 1 }, new double[] { 0, 1 } };
        for (int i = 0; i < 4; i++)
        {
            double u = uv[i][0], v = uv[i][1], x = q[i].X, y = q[i].Y;
            m[i * 2, 0] = u; m[i * 2, 1] = v; m[i * 2, 2] = 1;
            m[i * 2, 6] = -u * x; m[i * 2, 7] = -v * x; m[i * 2, 8] = x;
            m[i * 2 + 1, 3] = u; m[i * 2 + 1, 4] = v; m[i * 2 + 1, 5] = 1;
            m[i * 2 + 1, 6] = -u * y; m[i * 2 + 1, 7] = -v * y; m[i * 2 + 1, 8] = y;
        }
        for (int col = 0; col < 8; col++)
        {
            int pivot = col;
            for (int r = col + 1; r < 8; r++)
                if (Math.Abs(m[r, col]) > Math.Abs(m[pivot, col])) pivot = r;
            if (Math.Abs(m[pivot, col]) < 1e-12) return new double[] { 1, 0, 0, 0, 1, 0, 0, 0 };
            if (pivot != col)
                for (int c = col; c < 9; c++)
                {
                    (m[col, c], m[pivot, c]) = (m[pivot, c], m[col, c]);
                }
            double d = m[col, col];
            for (int c = col; c < 9; c++) m[col, c] /= d;
            for (int r = 0; r < 8; r++)
            {
                if (r == col) continue;
                double f = m[r, col];
                if (Math.Abs(f) < 1e-15) continue;
                for (int c = col; c < 9; c++) m[r, c] -= f * m[col, c];
            }
        }
        var res = new double[8];
        for (int i = 0; i < 8; i++) res[i] = m[i, 8];
        return res;
    }
}