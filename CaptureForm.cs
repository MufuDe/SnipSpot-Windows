using System.Drawing.Drawing2D;

namespace SnipSpot;

/// <summary>框选 + 标注覆盖层（每块屏幕一个）</summary>
class CaptureForm : Form
{
    public static readonly List<CaptureForm> Open = new List<CaptureForm>();
    public static Action<string> Toast;
    /// <summary>「截屏并自动复制」用的单次开关，用完复位</summary>
    public static bool OneShotCopy;
    /// <summary>「捕获上次区域」用：预先框好这块（屏幕绝对坐标），跳过框选</summary>
    public static Rectangle PresetAbsolute = Rectangle.Empty;

    readonly Screen screen;
    readonly Bitmap shot;

    bool selecting = true;
    Rectangle sel;
    Point dragStart;
    bool draggingSel;

    readonly List<Annotation> anns = new List<Annotation>();
    Tool tool = Tool.Rect;
    int colorIndex = 0;
    const int LineWidth = 3;
    Annotation drafting;
    bool annotating;

    int handle = -1;
    Rectangle handleBase;
    bool movingSel;
    Point moveFrom;
    Rectangle moveBase;

    Rectangle toolbarRect;
    readonly List<(Rectangle rect, int action)> toolbarItems = new List<(Rectangle, int)>();
    bool toolbarHidden;
    int hovered = -1;

    TextBox textBox;
    Point textAnchor;

    public CaptureForm(Screen sc)
    {
        screen = sc;
        shot = new Bitmap(sc.Bounds.Width, sc.Bounds.Height);
        using (var g = Graphics.FromImage(shot))
            g.CopyFromScreen(sc.Bounds.Location, Point.Empty, sc.Bounds.Size);

        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        Bounds = sc.Bounds;
        TopMost = true;
        ShowInTaskbar = false;
        DoubleBuffered = true;
        KeyPreview = true;
        Cursor = Cursors.Cross;
        BackColor = Color.Black;

        if (!PresetAbsolute.IsEmpty)
        {
            var local = new Rectangle(PresetAbsolute.X - sc.Bounds.X, PresetAbsolute.Y - sc.Bounds.Y,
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
        if (!selecting && sel.Width > 1)
        {
            LayoutToolbar();
            Focus();
            Invalidate();
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        Open.Remove(this);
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
            using (var dim = new SolidBrush(Color.FromArgb(95, 0, 0, 0)))
                g.FillRectangle(dim, ClientRectangle);
            if (sel.Width > 1 && sel.Height > 1)
            {
                g.DrawImage(shot, sel, sel, GraphicsUnit.Pixel);
                using var pen = new Pen(Color.FromArgb(0, 150, 255), 1.5f);
                g.DrawRectangle(pen, sel);
                DrawSizeChip(g, sel);
            }
            DrawHint(g);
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
        var list = new List<Annotation>(anns);
        if (drafting != null) list.Add(drafting);
        Renderer.Draw(g, list, shot, sel);
        g.Clip = clip;

        using (var pen = new Pen(Color.FromArgb(0, 150, 255), 1.5f))
            g.DrawRectangle(pen, sel);
        DrawHandles(g);
        DrawSizeChip(g, sel);
        DrawMovePill(g);
        if (!toolbarHidden) DrawToolbar(g);
        else DrawHiddenHint(g);
    }

    void DrawHint(Graphics g)
    {
        var text = "拖动框选区域 · Esc 取消 · 松开后进入标注";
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

    void DrawSizeChip(Graphics g, Rectangle r)
    {
        var text = r.Width + " × " + r.Height;
        using var font = new Font("Consolas", 12f, GraphicsUnit.Pixel);
        var size = g.MeasureString(text, font);
        var chip = new RectangleF(r.Left, r.Top - size.Height - 12, size.Width + 16, size.Height + 7);
        using (var bg = new SolidBrush(Color.FromArgb(205, 0, 0, 0)))
            g.FillRectangle(bg, chip);
        using var fg = new SolidBrush(Color.White);
        g.DrawString(text, font, fg, chip.X + 8, chip.Y + 3);
    }

    static readonly int[] HandleDirs = { -1, -1, 0, -1, 1, -1, -1, 0, 1, 0, -1, 1, 0, 1, 1, 1 };

    void DrawHandles(Graphics g)
    {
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

    void LayoutToolbar()
    {
        toolbarItems.Clear();
        const int h = 44, btn = 32, gap = 4, dot = 18, colorCount = 6;
        int width = 12 + 7 * (btn + gap) + 8 + colorCount * 20 + 6 + 5 * (btn + gap) + 12;
        int y;
        if (sel.Bottom + h + 12 < Height - 10) y = sel.Bottom + 12;
        else y = Math.Max(10, sel.Top - h - 12);
        int x = Math.Max(8, Math.Min(sel.Left + (sel.Width - width) / 2, Width - width - 8));
        toolbarRect = new Rectangle(x, y, width, h);

        int cursor = x + 12;
        int by = y + (h - btn) / 2;
        for (int i = 0; i < 7; i++)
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
        for (int i = 0; i < 5; i++)
        {
            toolbarItems.Add((new Rectangle(cursor, by, btn, btn), 20 + i));
            cursor += btn + gap;
        }
    }

    void DrawToolbar(Graphics g)
    {
        if (toolbarItems.Count == 0) LayoutToolbar();
        using (var bg = new SolidBrush(Color.FromArgb(235, 28, 28, 30)))
            g.FillRectangle(bg, toolbarRect);

        foreach (var (rect, action) in toolbarItems)
        {
            if (action < 10)
            {
                bool active = (int)tool == action;
                if (active || hovered == action)
                {
                    using var hl = new SolidBrush(active ? Color.FromArgb(90, 0, 150, 255) : Color.FromArgb(45, 255, 255, 255));
                    g.FillRectangle(hl, rect);
                }
                DrawToolIcon(g, rect, (Tool)action, active ? Color.FromArgb(90, 190, 255) : Color.FromArgb(235, 235, 235));
            }
            else if (action < 20)
            {
                var c = Renderer.Palette[action - 10];
                int pad = action - 10 == colorIndex ? 1 : 3;
                var rr = Rectangle.Inflate(rect, -pad, -pad);
                using var mix = new SolidBrush(c);
                g.FillEllipse(mix, rr);
                using var pen = new Pen(action - 10 == colorIndex ? Color.White : Color.FromArgb(110, 255, 255, 255), action - 10 == colorIndex ? 2f : 1f);
                g.DrawEllipse(pen, rr);
            }
            else
            {
                if (hovered == action)
                {
                    using var hl = new SolidBrush(Color.FromArgb(45, 255, 255, 255));
                    g.FillRectangle(hl, rect);
                }
                DrawActionIcon(g, rect, action);
            }
        }
    }

    static Pen IconPen(Color c, float w = 1.8f) => new Pen(c, w) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };

    void DrawToolIcon(Graphics g, Rectangle box, Tool t, Color color)
    {
        var r = Rectangle.Inflate(box, -8, -8);
        using var pen = IconPen(color);
        switch (t)
        {
            case Tool.Rect: g.DrawRectangle(pen, r); break;
            case Tool.Ellipse: g.DrawEllipse(pen, r); break;
            case Tool.Arrow:
                g.DrawLine(pen, r.Left, r.Bottom, r.Right, r.Top);
                g.DrawLine(pen, r.Right, r.Top, r.Right - 6, r.Top + 1);
                g.DrawLine(pen, r.Right, r.Top, r.Right - 1, r.Top + 6);
                break;
            case Tool.Pen:
                g.DrawLines(pen, new[]
                {
                    new Point(r.Left, r.Bottom - 2), new Point(r.Left + r.Width / 3, r.Top + 2),
                    new Point(r.Left + r.Width * 2 / 3, r.Bottom - 4), new Point(r.Right, r.Top + 4)
                });
                break;
            case Tool.Text:
                using (var font = new Font("Times New Roman", r.Height * 1.05f, FontStyle.Bold, GraphicsUnit.Pixel))
                using (var brush = new SolidBrush(color))
                    g.DrawString("A", font, brush, r.Left - 1, r.Top - 2);
                break;
            case Tool.Mosaic:
                using (var brush = new SolidBrush(Color.FromArgb(150, color)))
                {
                    int cell = r.Width / 3;
                    for (int y = 0; y < 3; y++)
                        for (int x = 0; x < 3; x += 2)
                            g.FillRectangle(brush, r.Left + x * cell, r.Top + y * cell, cell - 1, cell - 1);
                }
                break;
            case Tool.Number:
                g.DrawEllipse(pen, r);
                using (var font = new Font("Segoe UI", r.Height * 0.8f, FontStyle.Bold, GraphicsUnit.Pixel))
                using (var brush = new SolidBrush(color))
                {
                    var size = g.MeasureString("1", font);
                    g.DrawString("1", font, brush, r.Left + (r.Width - size.Width) / 2, r.Top + (r.Height - size.Height) / 2);
                }
                break;
        }
    }

    void DrawActionIcon(Graphics g, Rectangle box, int action)
    {
        var r = Rectangle.Inflate(box, -9, -9);
        var color = Color.FromArgb(235, 235, 235);
        using var pen = IconPen(color);
        switch (action)
        {
            case 20: // 撤销
                g.DrawArc(pen, r.Left, r.Top, r.Width, r.Height, 40, 280);
                g.DrawLine(pen, r.Left + 1, r.Top + r.Height / 2, r.Left + 7, r.Top + r.Height / 2 - 5);
                g.DrawLine(pen, r.Left + 1, r.Top + r.Height / 2, r.Left + 6, r.Top + r.Height / 2 + 5);
                break;
            case 21: // 复制
                g.DrawRectangle(pen, r.Left, r.Top + 3, r.Width - 4, r.Height - 4);
                g.DrawRectangle(pen, r.Left + 4, r.Top, r.Width - 4, r.Height - 4);
                break;
            case 22: // 保存
                g.DrawLine(pen, r.Left + r.Width / 2, r.Top, r.Left + r.Width / 2, r.Bottom - 5);
                g.DrawLine(pen, r.Left + r.Width / 2 - 5, r.Bottom - 10, r.Left + r.Width / 2, r.Bottom - 5);
                g.DrawLine(pen, r.Left + r.Width / 2 + 5, r.Bottom - 10, r.Left + r.Width / 2, r.Bottom - 5);
                g.DrawLine(pen, r.Left, r.Bottom, r.Right, r.Bottom);
                break;
            case 23: // 贴图（图钉）
                g.DrawEllipse(pen, r.Left + 3, r.Top, r.Width - 6, r.Height - 8);
                g.DrawLine(pen, r.Left + r.Width / 2, r.Top + r.Height - 8, r.Left + r.Width / 2, r.Bottom);
                break;
            case 24: // 关闭
                g.DrawLine(pen, r.Left, r.Top, r.Right, r.Bottom);
                g.DrawLine(pen, r.Right, r.Top, r.Left, r.Bottom);
                break;
        }
    }

    int HitToolbar(Point p)
    {
        if (toolbarHidden || !toolbarRect.Contains(p)) return -1;
        foreach (var (rect, action) in toolbarItems)
            if (rect.Contains(p)) return action;
        return -1;
    }

    // ---------- 鼠标 ----------

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();
        var p = e.Location;

        if (selecting)
        {
            dragStart = p;
            sel = new Rectangle(p, Size.Empty);
            draggingSel = true;
            return;
        }

        if (textBox != null) CommitText();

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
            return;
        }

        if (sel.Contains(p))
        {
            if (tool == Tool.Text) { BeginText(p); return; }
            if (tool == Tool.Number) { PlaceNumber(p); return; }
            drafting = new Annotation
            {
                Kind = tool,
                Start = p,
                End = p,
                Color = Renderer.Palette[colorIndex],
                Width = LineWidth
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

        if (draggingSel)
        {
            sel = Renderer.Norm(dragStart, p);
            Invalidate();
            return;
        }

        if (handle >= 0)
        {
            var r = handleBase;
            int dx = p.X - MoveOrigin(handle, r).X;
            int dy = p.Y - MoveOrigin(handle, r).Y;
            int left = r.Left, top = r.Top, right = r.Right, bottom = r.Bottom;
            if (HandleDirs[handle * 2] < 0) left += dx;
            if (HandleDirs[handle * 2] > 0) right += dx;
            if (HandleDirs[handle * 2 + 1] < 0) top += dy;
            if (HandleDirs[handle * 2 + 1] > 0) bottom += dy;
            sel = Rectangle.FromLTRB(Math.Min(left, right), Math.Min(top, bottom),
                                     Math.Max(left, right), Math.Max(top, bottom));
            handleBase = sel;
            LayoutToolbar();
            Invalidate();
            return;
        }

        if (movingSel)
        {
            int dx = p.X - moveFrom.X, dy = p.Y - moveFrom.Y;
            sel = new Rectangle(moveBase.X + dx, moveBase.Y + dy, moveBase.Width, moveBase.Height);
            LayoutToolbar();
            Invalidate();
            return;
        }

        if (annotating && drafting != null)
        {
            drafting.End = p;
            if (drafting.Kind == Tool.Pen) drafting.Points.Add(p);
            Invalidate();
            return;
        }

        int hover = HitToolbar(p);
        if (hover != hovered)
        {
            hovered = hover;
            Invalidate();
        }

        if (selecting) Cursor = Cursors.Cross;
        else if (HitHandle(p) >= 0) Cursor = Cursors.SizeNWSE;
        else if (MovePillRect().Contains(p)) Cursor = Cursors.SizeAll;
        else if (sel.Contains(p)) Cursor = Cursors.Cross;
        else Cursor = Cursors.Default;
    }

    Point MoveOrigin(int h, Rectangle r) => new Point(
        HandleDirs[h * 2] < 0 ? r.Right : r.Left,
        HandleDirs[h * 2 + 1] < 0 ? r.Bottom : r.Top);

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        var p = e.Location;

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
            bool autoCopy = Config.DirectCopy || OneShotCopy;
            OneShotCopy = false;
            if (autoCopy) { DoCopy(); return; }
            NavigateToEditing();
            return;
        }

        handle = -1;
        movingSel = false;
        Cursor = Cursors.Default;

        if (annotating && drafting != null)
        {
            var d = drafting;
            drafting = null;
            annotating = false;
            bool tiny = d.Kind != Tool.Pen &&
                        Math.Abs(d.End.X - d.Start.X) < 4 && Math.Abs(d.End.Y - d.Start.Y) < 4;
            if (!tiny) anns.Add(d);
            Invalidate();
        }
    }

    void NavigateToEditing()
    {
        modeEditing = true;
        LayoutToolbar();
        Focus();
        Invalidate();
    }

    public bool modeEditing;

    /// <summary>当前选区换算成屏幕绝对坐标</summary>
    Rectangle ScreenRegion => new Rectangle(screen.Bounds.Left + sel.Left, screen.Bounds.Top + sel.Top,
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
        if (action < 7) { tool = (Tool)action; Invalidate(); }
        else if (action < 16) { colorIndex = action - 10; Invalidate(); }
        else
        {
            switch (action)
            {
                case 20: if (anns.Count > 0) { anns.RemoveAt(anns.Count - 1); Invalidate(); } break;
                case 21: DoCopy(); break;
                case 22: DoSave(); break;
                case 23: DoPin(); break;
                case 24: CloseAll(); break;
            }
        }
    }

    void PlaceNumber(Point p)
    {
        int n = 1;
        foreach (var a in anns) if (a.Kind == Tool.Number) n = Math.Max(n, a.Number + 1);
        anns.Add(new Annotation
        {
            Kind = Tool.Number,
            Start = p,
            End = p,
            Number = n,
            Color = Renderer.Palette[colorIndex],
            Width = 1
        });
        Invalidate();
    }

    void BeginText(Point p)
    {
        CommitText();
        textAnchor = p;
        textBox = new TextBox
        {
            Location = new Point(p.X, Math.Max(0, p.Y - 14)),
            Width = 260,
            Font = new Font("Microsoft YaHei UI", 14f, FontStyle.Bold),
            ForeColor = Renderer.Palette[colorIndex],
            BackColor = Color.FromArgb(230, 0, 0, 0),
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
            anns.Add(new Annotation
            {
                Kind = Tool.Text,
                Start = textAnchor,
                End = textAnchor,
                Text = text,
                Color = Renderer.Palette[colorIndex],
                Width = 3
            });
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

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (textBox != null) return;

        if (e.KeyCode == Keys.Escape)
        {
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
        if (e.KeyCode == Keys.Space)
        {
            toolbarHidden = !toolbarHidden;
            Invalidate();
            e.SuppressKeyPress = true;
            return;
        }
        if (e.Control && e.KeyCode == Keys.C) { if (!selecting) DoCopy(); return; }
        if (e.Control && e.KeyCode == Keys.S) { if (!selecting) DoSave(); return; }
        if (e.Control && e.KeyCode == Keys.T) { if (!selecting) DoPin(); return; }
        if (e.Control && e.KeyCode == Keys.Z) { if (anns.Count > 0) { anns.RemoveAt(anns.Count - 1); Invalidate(); } return; }
        if (e.KeyCode == Keys.Enter) { if (!selecting) DoCopy(); return; }

        if (!selecting && e.KeyCode >= Keys.D1 && e.KeyCode <= Keys.D7)
        {
            tool = (Tool)(e.KeyCode - Keys.D1);
            Invalidate();
        }
    }

    // ---------- 导出 ----------

    public Bitmap BuildBitmap()
    {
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
        var bmp = BuildBitmap();
        var path = Config.SaveToHistory(bmp);
        SaveLastRegion();
        Config.RecordRecent(path, ScreenRegion.X, ScreenRegion.Y, 1f);
        using var dlg = new SaveFileDialog
        {
            Filter = "PNG 图片|*.png|JPEG 图片|*.jpg",
            FileName = "SnipSpot-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".png",
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures)
        };
        if (dlg.ShowDialog() == DialogResult.OK)
        {
            var fmt = dlg.FileName.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase)
                ? System.Drawing.Imaging.ImageFormat.Jpeg
                : System.Drawing.Imaging.ImageFormat.Png;
            bmp.Save(dlg.FileName, fmt);
            Toast?.Invoke("已保存：" + Path.GetFileName(dlg.FileName));
        }
        CloseAll();
    }

    void DoPin()
    {
        var bmp = BuildBitmap();
        var path = Config.SaveToHistory(bmp);
        SaveLastRegion();
        var pos = new Point(screen.Bounds.Left + sel.Left, screen.Bounds.Top + sel.Top);
        Config.RecordRecent(path, pos.X, pos.Y, 1f);
        PinForm.Create(bmp, pos);
        CloseAll();
    }

    public static void CloseAll()
    {
        foreach (var f in Open.ToList()) f.Close();
    }
}