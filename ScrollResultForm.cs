using System.Drawing.Drawing2D;

namespace SnipSpot;

/// <summary>滚动截屏结果窗：可缩放/平移的长图预览（右侧缩略图导航）+ 复制 / 保存 / 贴图</summary>
class ScrollResultForm : Form
{
    public static ScrollResultForm Last;

    readonly Bitmap img;
    readonly ZoomView view;
    readonly Label percent;

    public ScrollResultForm(Bitmap stitched)
    {
        Last = this;
        img = stitched;

        Text = "滚动截屏结果 · " + img.Width + " × " + img.Height;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(1000, 764);
        Font = new Font("Microsoft YaHei UI", 9f);
        KeyPreview = true;
        BackColor = DarkUi.WinBg;

        view = new ZoomView
        {
            Location = new Point(20, 20),
            Size = new Size(ClientSize.Width - 40, ClientSize.Height - 40 - 52),
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom,
            Image = img
        };
        Controls.Add(view);

        int y = ClientSize.Height - 44;
        var btnCopy = MakeButton("复制到剪贴板（Enter）", 20, y, 180, () => DoCopy());
        var btnSave = MakeButton("保存为 PNG…", 210, y, 130, () => DoSave());
        var btnPin = MakeButton("贴到屏幕上", 350, y, 120, () => DoPin());

        var btnFit = MakeButton("适应窗口", 490, y, 92, () => view.FitToWindow());
        var btnOne = MakeButton("1:1", 588, y, 56, () => view.OneToOne());
        var btnMinus = MakeButton("－", 650, y, 36, () => view.ZoomBy(1 / 1.25));
        var btnPlus = MakeButton("＋", 692, y, 36, () => view.ZoomBy(1.25));

        percent = new Label
        {
            Text = "100%",
            Location = new Point(736, y + 8),
            AutoSize = true,
            ForeColor = DarkUi.TextFg
        };

        var btnClose = MakeButton("关闭", ClientSize.Width - 140, y, 120, () => Close());

        Controls.Add(btnCopy);
        Controls.Add(btnSave);
        Controls.Add(btnPin);
        Controls.Add(btnFit);
        Controls.Add(btnOne);
        Controls.Add(btnMinus);
        Controls.Add(btnPlus);
        Controls.Add(percent);
        Controls.Add(btnClose);

        var info = new Label
        {
            Text = img.Width + " × " + img.Height + " px · 已自动存进历史目录 · Ctrl+滚轮缩放 · 拖动画布 · 右侧缩略图导航",
            Location = new Point(20, ClientSize.Height - 66),
            AutoSize = true,
            ForeColor = DarkUi.MutedFg
        };
        Controls.Add(info);

        DarkUi.Apply(this);
        view.BackColor = DarkUi.FieldBg;

        view.ZoomChanged += () => percent.Text = view.PercentText;

        // 长图默认按 1:1 打开（字才看得清），整幅装得下就按适应窗口
        view.InitialView();

        KeyDown += (s, e) =>
        {
            if (e.KeyCode == Keys.Enter) DoCopy();
            else if (e.KeyCode == Keys.Escape) Close();
            else if (e.KeyCode == Keys.D0 && e.Control) view.OneToOne();
            else if (e.KeyCode == Keys.D9 && e.Control) view.FitToWindow();
            else if (e.KeyCode == Keys.Oemplus && e.Control) view.ZoomBy(1.25);
            else if (e.KeyCode == Keys.OemMinus && e.Control) view.ZoomBy(1 / 1.25);
        };
    }

    static Button MakeButton(string text, int x, int y, int w, Action onClick)
    {
        var b = new Button
        {
            Text = text,
            Location = new Point(x, y),
            Size = new Size(w, 32)
        };
        b.Click += (s, e) => onClick();
        return b;
    }

    void DoCopy()
    {
        Native.SetClipboardImage(img);
        Close();
    }

    void DoSave()
    {
        using var dlg = new SaveFileDialog
        {
            Filter = "PNG 图片|*.png|JPEG 图片|*.jpg",
            FileName = "SnipSpot-scroll-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".png"
        };
        SaveDir.Apply(dlg, Environment.GetFolderPath(Environment.SpecialFolder.MyPictures));
        if (dlg.ShowDialog() != DialogResult.OK) return;
        var fmt = dlg.FileName.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase)
            ? System.Drawing.Imaging.ImageFormat.Jpeg
            : System.Drawing.Imaging.ImageFormat.Png;
        img.Save(dlg.FileName, fmt);
        SaveDir.Note(dlg.FileName);
        Close();
    }

    void DoPin()
    {
        var work = Screen.FromPoint(Cursor.Position).WorkingArea;
        int x = Math.Max(work.Left, work.Left + (work.Width - Math.Min(img.Width, work.Width)) / 2);
        int y = Math.Max(work.Top, work.Top + (work.Height - Math.Min(img.Height, work.Height)) / 2);
        PinForm.Create((Bitmap)img.Clone(), new Point(x, y));
        Close();
    }

    protected override void OnClosed(EventArgs e)
    {
        if (Last == this) Last = null;
        base.OnClosed(e);
    }
}

/// <summary>
/// 长图预览：缩放 + 平移 + 右侧缩略图导航。
/// Zoom 是「屏幕像素 / 图片像素」，1.0 就是 1:1；缩略图上画框表示当前可见范围，点/拖它直接跳过去。
/// </summary>
class ZoomView : Control
{
    public Bitmap Image;
    public double Zoom = 1;
    public PointF Origin;                    // 图片左上角在控件坐标系里的位置
    public event Action ZoomChanged;

    bool panning;
    Point panFrom;
    PointF panBase;

    Bitmap mini;                             // 缩略图缓存（控件尺寸变化时重建）
    int miniForW = -1, miniForH = -1;
    Rectangle miniRect;
    bool dragMini;
    bool hoverMini;

    const int MiniW = 76, MiniGap = 12;

    /// <summary>图片只画在这一块里：右侧整条留给缩略图，缩略图永远不会压在图上</summary>
    Rectangle ViewArea => new Rectangle(0, 0, Math.Max(40, Width - MiniW - MiniGap * 2), Math.Max(40, Height));

    public string PercentText => Math.Round(Zoom * 100) + "%";

    public ZoomView()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        // 滚轮事件只发给有焦点的控件：鼠标移进来就抢焦点，Ctrl+滚轮才生效
        SetStyle(ControlStyles.Selectable, true);
        TabStop = false;
        BackColor = Color.FromArgb(48, 50, 56);
    }

    /// <summary>初始视图：整幅装得下就适应窗口，装不下就 1:1（字清楚，靠缩略图导航）</summary>
    public void InitialView()
    {
        if (Image == null) return;
        Zoom = 1;
        var va = ViewArea;
        // 装不下时贴着顶边显示，第一屏就是长图的头部
        Origin = FitZoom() >= 1
            ? new PointF(va.X + (va.Width - (float)Image.Width) / 2f, (va.Height - (float)Image.Height) / 2f)
            : new PointF(va.X + (va.Width - (float)Image.Width) / 2f, 0);
        ClampOrigin();
        Notify();
    }

    double FitZoom()
    {
        var va = ViewArea;
        if (Image == null || va.Width < 8 || va.Height < 8) return 1;
        return Math.Min((double)va.Width / Image.Width, (double)va.Height / Image.Height);
    }

    public void FitToWindow()
    {
        if (Image == null) return;
        Zoom = Math.Min(1.0, FitZoom());
        CenterImage();
        Notify();
    }

    public void OneToOne()
    {
        if (Image == null) return;
        Zoom = 1;
        CenterImage();
        Notify();
    }

    /// <summary>以控件中心为锚点缩放（按钮 +/- 用）</summary>
    public void ZoomBy(double factor) => ZoomAt(factor, new PointF(ViewArea.Width / 2f, ViewArea.Height / 2f));

    void ZoomAt(double factor, PointF anchor)
    {
        if (Image == null) return;
        double old = Zoom;
        double z = Math.Clamp(old * factor, 0.05, 8.0);
        if (Math.Abs(z - old) < 1e-6) return;
        // 锚点下的那个图片像素停在原地
        float ix = (anchor.X - Origin.X) / (float)old;
        float iy = (anchor.Y - Origin.Y) / (float)old;
        Zoom = z;
        Origin = new PointF(anchor.X - ix * (float)z, anchor.Y - iy * (float)z);
        ClampOrigin();
        Notify();
    }

    void CenterImage()
    {
        if (Image == null) return;
        var va = ViewArea;
        float w = (float)(Image.Width * Zoom), h = (float)(Image.Height * Zoom);
        Origin = new PointF(va.X + (va.Width - w) / 2f, (va.Height - h) / 2f);
        ClampOrigin();
    }

    /// <summary>别把图拖到完全看不见</summary>
    void ClampOrigin()
    {
        if (Image == null) return;
        var va = ViewArea;
        float w = (float)(Image.Width * Zoom), h = (float)(Image.Height * Zoom);
        const float keep = 60f;
        Origin.X = w <= va.Width ? va.X + (va.Width - w) / 2f : Math.Clamp(Origin.X, va.Width - w - keep, keep);
        Origin.Y = h <= va.Height ? (va.Height - h) / 2f : Math.Clamp(Origin.Y, va.Height - h - keep, keep);
    }

    void Notify()
    {
        Invalidate();
        ZoomChanged?.Invoke();
    }

    RectangleF ImageRect => new RectangleF(Origin.X, Origin.Y,
        (float)((Image?.Width ?? 0) * Zoom), (float)((Image?.Height ?? 0) * Zoom));

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);
        if (Image == null) return;

        // 缩略图那条留白先铺底色，图不会跑过去
        var va = ViewArea;
        using (var strip = new SolidBrush(Color.FromArgb(38, 39, 44)))
            g.FillRectangle(strip, new Rectangle(va.Width, 0, Width - va.Width, Height));

        var dest = ImageRect;
        var vis = RectangleF.Intersect(dest, va);
        if (!vis.IsEmpty)
        {
            // 放大用最近邻（像素清楚），缩小用高质量，避免长图糊成一片
            g.InterpolationMode = Zoom >= 1 ? InterpolationMode.NearestNeighbor : InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            float sx = (vis.X - dest.X) / (float)Zoom;
            float sy = (vis.Y - dest.Y) / (float)Zoom;
            float sw = vis.Width / (float)Zoom;
            float sh = vis.Height / (float)Zoom;
            g.DrawImage(Image, vis, new RectangleF(sx, sy, sw, sh), GraphicsUnit.Pixel);
        }

        DrawMini(g);
    }

    Rectangle MiniBox()
    {
        int h = Math.Max(60, Height - MiniGap * 2 - 14);
        return new Rectangle(Width - MiniW - MiniGap, MiniGap, MiniW, h);
    }

    void EnsureMini()
    {
        if (Image == null) return;
        if (mini != null && miniForW == Width && miniForH == Height) return;
        var box = MiniBox();
        double k = Math.Min((double)box.Width / Image.Width, (double)box.Height / Image.Height);
        int w = Math.Max(1, (int)Math.Round(Image.Width * k));
        int h = Math.Max(1, (int)Math.Round(Image.Height * k));
        mini?.Dispose();
        mini = new Bitmap(Image, w, h);
        miniForW = Width;
        miniForH = Height;
        // 缩略图居中放在右侧留白里
        miniRect = new Rectangle(box.X + (box.Width - w) / 2, box.Y + (box.Height - h) / 2, w, h);
    }

    void DrawMini(Graphics g)
    {
        EnsureMini();
        if (mini == null) return;
        var box = MiniBox();
        using (var bg = new SolidBrush(Color.FromArgb(200, 24, 24, 26)))
            g.FillRectangle(bg, box);
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.DrawImage(mini, miniRect);

        // 当前可见范围（按图片坐标换算到缩略图上）
        var dest = ImageRect;
        var inter = RectangleF.Intersect(dest, ViewArea);
        float vx = miniRect.X + (-dest.X) / (float)Image.Width * miniRect.Width;
        float vy = miniRect.Y + (-dest.Y) / (float)Image.Height * miniRect.Height;
        float vw = inter.Width / (float)Image.Width * miniRect.Width;
        float vh = inter.Height / (float)Image.Height * miniRect.Height;
        var v = RectangleF.Intersect(new RectangleF(vx, vy, Math.Max(4f, vw), Math.Max(4f, vh)), miniRect);
        using (var fill = new SolidBrush(Color.FromArgb(40, 10, 132, 255)))
            g.FillRectangle(fill, v);
        using (var pen = new Pen(Color.FromArgb(235, 10, 132, 255), 1.5f))
            g.DrawRectangle(pen, v.X, v.Y, v.Width, v.Height);

        using (var pen = new Pen(Color.FromArgb(hoverMini ? 120 : 70, 255, 255, 255), 1f))
            g.DrawRectangle(pen, box);
        using var font = new Font("Microsoft YaHei UI", 10f, GraphicsUnit.Pixel);
        using var t = new SolidBrush(Color.FromArgb(170, 255, 255, 255));
        g.DrawString("缩略图", font, t, box.X, box.Bottom + 2);
    }

    /// <summary>点/拖缩略图：把那一块挪到可视区中间</summary>
    void MiniJump(Point p)
    {
        if (miniRect.Width < 2 || Image == null) return;
        double fx = Math.Clamp((double)(p.X - miniRect.X) / miniRect.Width, 0, 1);
        double fy = Math.Clamp((double)(p.Y - miniRect.Y) / miniRect.Height, 0, 1);
        double ix = fx * Image.Width, iy = fy * Image.Height;
        var va = ViewArea;
        Origin = new PointF((float)(va.X + va.Width / 2.0 - ix * Zoom), (float)(va.Height / 2.0 - iy * Zoom));
        ClampOrigin();
        Notify();
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        base.OnMouseEnter(e);
        Focus();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();
        if (miniRect.Contains(e.Location))
        {
            dragMini = true;
            MiniJump(e.Location);
            return;
        }
        panning = true;
        panFrom = e.Location;
        panBase = Origin;
        Cursor = Cursors.SizeAll;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (dragMini) { MiniJump(e.Location); return; }
        if (panning)
        {
            Origin = new PointF(panBase.X + (e.X - panFrom.X), panBase.Y + (e.Y - panFrom.Y));
            ClampOrigin();
            Invalidate();
            return;
        }
        bool over = miniRect.Contains(e.Location);
        if (over != hoverMini)
        {
            hoverMini = over;
            Cursor = over ? Cursors.Hand : Cursors.Default;
            Invalidate();
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        dragMini = false;
        panning = false;
        Cursor = Cursors.Default;
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        if ((ModifierKeys & Keys.Control) != 0)
        {
            ZoomAt(e.Delta > 0 ? 1.15 : 1 / 1.15, e.Location);
            return;
        }
        // 不按 Ctrl 就是普通滚动（Windows 的习惯），一次滚四分之一屏
        Origin.Y += e.Delta > 0 ? ViewArea.Height * 0.25f : -ViewArea.Height * 0.25f;
        ClampOrigin();
        Invalidate();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        mini?.Dispose();
        mini = null;
        ClampOrigin();
    }
}