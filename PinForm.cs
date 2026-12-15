namespace SnipSpot;

/// <summary>贴图窗口：置顶、可拖动、滚轮缩放、右键菜单</summary>
class PinForm : Form
{
    public static readonly List<PinForm> All = new List<PinForm>();

    /// <summary>贴图分两组：只显示当前组，另一组藏起来（对应 macOS 版 ⌘F3 换组）</summary>
    public static int CurrentGroup = 0;
    public int Group = 0;

    Bitmap img;
    float zoom = 1f;
    Point dragFrom;
    bool dragging;
    bool hiddenAll;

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
        DoubleBuffered = true;
        BackColor = Color.Black;
        KeyPreview = true;
        Location = pos;
        Group = CurrentGroup;
        ApplyZoom();
        All.Add(this);
    }

    void ApplyZoom()
    {
        var size = new Size(Math.Max(8, (int)(img.Width * zoom)), Math.Max(8, (int)(img.Height * zoom)));
        ClientSize = size;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.Half;
        g.DrawImage(img, ClientRectangle);
        using var pen = new Pen(Color.FromArgb(60, 0, 0, 0), 1f);
        g.DrawRectangle(pen, 0, 0, ClientSize.Width - 1, ClientSize.Height - 1);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button == MouseButtons.Left)
        {
            dragging = true;
            dragFrom = Cursor.Position;
        }
        else if (e.Button == MouseButtons.Right)
        {
            ShowMenu(e.Location);
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (dragging)
        {
            var now = Cursor.Position;
            Location = new Point(Location.X + now.X - dragFrom.X, Location.Y + now.Y - dragFrom.Y);
            dragFrom = now;
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        dragging = false;
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        var cursor = Cursor.Position;
        var rel = new PointF((cursor.X - Location.X) / (float)Math.Max(1, ClientSize.Width),
                            (cursor.Y - Location.Y) / (float)Math.Max(1, ClientSize.Height));
        float next = zoom * (e.Delta > 0 ? 1.1f : 0.9f);
        zoom = Math.Max(0.1f, Math.Min(8f, next));
        ApplyZoom();
        // 以鼠标不动为准重算左上角
        var newPos = new Point((int)(cursor.X - rel.X * ClientSize.Width),
                               (int)(cursor.Y - rel.Y * ClientSize.Height));
        Location = newPos;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode == Keys.Escape) Close();
    }

    void ShowMenu(Point at)
    {
        var menu = new ContextMenuStrip();
        menu.Items.Add("复制", null, (s, e) => Native.SetClipboardImage(img));
        menu.Items.Add("保存…", null, (s, e) => SaveAs());
        menu.Items.Add("贴图带阴影", null, (s, e) => { Config.PinShadow = !Config.PinShadow; Config.Save(); });
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("关闭（Esc）", null, (s, e) => Close());
        menu.Show(this, at);
    }

    void SaveAs()
    {
        using var dlg = new SaveFileDialog
        {
            Filter = "PNG 图片|*.png",
            FileName = "SnipSpot-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".png",
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures)
        };
        if (dlg.ShowDialog() == DialogResult.OK) img.Save(dlg.FileName, System.Drawing.Imaging.ImageFormat.Png);
    }

    protected override void OnClosed(EventArgs e)
    {
        All.Remove(this);
        base.OnClosed(e);
    }

    /// <summary>切到另一组：本组显示、另一组隐藏</summary>
    public static int SwitchGroup()
    {
        CurrentGroup = 1 - CurrentGroup;
        foreach (var p in All)
        {
            if (p.Group == CurrentGroup) p.Show();
            else p.Hide();
        }
        return CurrentGroup;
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