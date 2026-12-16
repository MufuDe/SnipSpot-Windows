using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace SnipSpot;

/// <summary>一排色块，点一下就选（截图工具和视频标注共用这套颜色）</summary>
sealed class SwatchRow : Control
{
    public static readonly Color[] Palette =
    {
        Color.FromArgb(255, 59, 48),    // 红
        Color.FromArgb(255, 149, 0),    // 橙
        Color.FromArgb(255, 214, 10),   // 黄
        Color.FromArgb(52, 199, 89),    // 绿
        Color.FromArgb(10, 132, 255),   // 蓝
        Color.FromArgb(175, 82, 222),   // 紫
        Color.FromArgb(255, 255, 255),  // 白
        Color.FromArgb(24, 24, 28)      // 近黑
    };

    int _selected = 1;
    bool _picking;

    public event Action<Color>? Picked;

    public SwatchRow()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint
                 | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Height = 24;
        Cursor = Cursors.Hand;
    }

    public int SelectedIndex
    {
        get => _selected;
        set { _selected = Math.Max(0, Math.Min(Palette.Length - 1, value)); Invalidate(); }
    }

    public Color SelectedColor => Palette[_selected];

    RectangleF CellAt(int i)
    {
        float cell = (float)Width / Palette.Length;
        float d = Math.Min(18f, cell - 8f);
        if (d < 8) d = 8;
        return new RectangleF(i * cell + (cell - d) / 2, (Height - d) / 2, d, d);
    }

    int IndexAt(Point p)
    {
        int n = Palette.Length;
        int i = (int)(p.X / Math.Max(1f, (float)Width / n));
        return Math.Max(0, Math.Min(n - 1, i));
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        _picking = true;
        Pick(e.Location);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_picking) Pick(e.Location);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        _picking = false;
    }

    void Pick(Point p)
    {
        int i = IndexAt(p);
        if (i == _selected) return;
        _selected = i;
        Invalidate();
        Picked?.Invoke(SelectedColor);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        for (int i = 0; i < Palette.Length; i++)
        {
            var r = CellAt(i);
            using var b = new SolidBrush(Palette[i]);
            g.FillEllipse(b, r);
            if (i == _selected)
            {
                using var pen = new Pen(Color.FromArgb(10, 132, 255), 2f);
                g.DrawEllipse(pen, r.X - 3, r.Y - 3, r.Width + 6, r.Height + 6);
            }
            else
            {
                using var pen = new Pen(Color.FromArgb(80, 255, 255, 255), 1f);
                g.DrawEllipse(pen, r);
            }
        }
    }
}
/// <summary>形状选择按钮：画个小图标，选中的那个蓝底</summary>
sealed class ShapePick : Control
{
    public VShape Shape = VShape.Arrow;
    bool _selected;

    public bool Selected
    {
        get => _selected;
        set { _selected = value; Invalidate(); }
    }

    public ShapePick()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint
                 | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Height = 30;
        Cursor = Cursors.Hand;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var r = new RectangleF(0.5f, 0.5f, Width - 1, Height - 1);
        using var path = new GraphicsPath();
        path.AddArc(r.X, r.Y, 12, 12, 180, 90);
        path.AddArc(r.Right - 12, r.Y, 12, 12, 270, 90);
        path.AddArc(r.Right - 12, r.Bottom - 12, 12, 12, 0, 90);
        path.AddArc(r.X, r.Bottom - 12, 12, 12, 90, 90);
        path.CloseFigure();
        using (var bg = new SolidBrush(_selected ? Color.FromArgb(10, 132, 255) : Color.FromArgb(52, 54, 60)))
            g.FillPath(bg, path);

        var fg = Color.White;
        var area = new RectangleF(8, 7, Width - 16 - 40, Height - 14);
        using var pen = new Pen(fg, 2f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        switch (Shape)
        {
            case VShape.Rect:
                g.DrawRectangle(pen, area.X, area.Y, area.Width, area.Height);
                break;
            case VShape.Ellipse:
                g.DrawEllipse(pen, area);
                break;
            case VShape.Highlight:
                using (var thick = new Pen(Color.FromArgb(120, 255, 235, 90), area.Height * 0.85f)
                       { StartCap = LineCap.Round, EndCap = LineCap.Round })
                    g.DrawLine(thick, area.X, area.Bottom - area.Height * 0.2f, area.Right, area.Y + area.Height * 0.2f);
                break;
            default:
                var a = new PointF(area.X, area.Bottom);
                var b = new PointF(area.Right, area.Y);
                g.DrawLine(pen, a, b);
                using (var br = new SolidBrush(fg))
                {
                    float dx = b.X - a.X, dy = b.Y - a.Y, len = (float)Math.Sqrt(dx * dx + dy * dy);
                    float ux = dx / len, uy = dy / len, head = 7f;
                    g.FillPolygon(br, new[]
                    {
                        b,
                        new PointF(b.X - ux * head - uy * head * 0.45f, b.Y - uy * head + ux * head * 0.45f),
                        new PointF(b.X - ux * head + uy * head * 0.45f, b.Y - uy * head - ux * head * 0.45f)
                    });
                }
                break;
        }

        TextRenderer.DrawText(g, Shape.Title(), Font,
            new Rectangle(Width - 46, 0, 40, Height), fg,
            TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
    }
}

/// <summary>
/// 深色分段条（形状 / 线型 / 箭头朝向）：外观和截图编辑的 DrawSeg、ParamBar 是同一套——
/// 深灰底 + 28% 白描边 + 选中蓝底白字，避免同一个软件里出现几种长相。
/// </summary>
sealed class SegRow : Control
{
    static readonly Color BarBg = Color.FromArgb(44, 46, 52);
    static readonly Color BarBorder = Color.FromArgb(62, 64, 72);
    static readonly Color Divider = Color.FromArgb(70, 72, 80);
    static readonly Color Accent = Color.FromArgb(10, 132, 255);
    static readonly Color Idle = Color.FromArgb(232, 232, 236);
    static readonly Color HoverBg = Color.FromArgb(62, 64, 72);

    public string[] Items = Array.Empty<string>();
    /// <summary>左边的小标题，留空就不占位置</summary>
    public string Caption = "";

    int _selected;
    int _hover = -1;

    public event Action<int>? SelectionChanged;

    public SegRow()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint
                 | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Height = 26;
        Cursor = Cursors.Hand;
        BackColor = BarBg;
    }

    public int SelectedIndex
    {
        get => _selected;
        set
        {
            int v = Math.Max(0, Math.Min(Math.Max(0, Items.Length - 1), value));
            if (v == _selected) return;
            _selected = v;
            Invalidate();
        }
    }

    int CaptionWidth => string.IsNullOrEmpty(Caption) ? 0 : TextRenderer.MeasureText(Caption, Font).Width + 14;

    RectangleF Field => new RectangleF(0.5f, 0.5f, Width - 1, Height - 1);

    float SegW => Math.Max(1f, (Width - CaptionWidth - 3f) / Math.Max(1, Items.Length));

    int IndexAt(Point p)
    {
        if (Items.Length == 0) return -1;
        float x = p.X - CaptionWidth - 1.5f;
        int i = (int)(x / SegW);
        return Math.Max(0, Math.Min(Items.Length - 1, i));
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        int i = IndexAt(e.Location);
        if (i < 0) return;
        if (i != _selected)
        {
            _selected = i;
            Invalidate();
            SelectionChanged?.Invoke(i);
        }
        else
        {
            // 点同一个也回调，方便「再点一次取消绘制」这类逻辑自己判断
            SelectionChanged?.Invoke(i);
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int i = IndexAt(e.Location);
        if (i != _hover) { _hover = i; Invalidate(); }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hover != -1) { _hover = -1; Invalidate(); }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var path = Round(Field, 8f))
        using (var bg = new SolidBrush(BarBg))
            g.FillPath(bg, path);
        using (var path = Round(Field, 8f))
        using (var pen = new Pen(BarBorder, 1f))
            g.DrawPath(pen, path);

        int cy = Height / 2;
        if (!string.IsNullOrEmpty(Caption))
        {
            TextRenderer.DrawText(g, Caption, Font, new Point(10, cy - Font.Height / 2),
                Color.FromArgb(168, 172, 182));
        }

        for (int i = 0; i < Items.Length; i++)
        {
            var seg = new RectangleF(CaptionWidth + 1.5f + i * SegW, 3f, SegW - 1f, Height - 6f);
            bool on = i == _selected;
            if (on || i == _hover)
            {
                using var path = Round(new RectangleF(seg.X, seg.Y, seg.Width, seg.Height), 6f);
                using var fill = new SolidBrush(on ? Accent : HoverBg);
                g.FillPath(fill, path);
            }
            if (i > 0 && !on && i - 1 != _selected)
            {
                using var pen = new Pen(Divider, 1f);
                g.DrawLine(pen, seg.X, seg.Y + 3, seg.X, seg.Bottom - 3);
            }
            var font = on ? new Font(Font, FontStyle.Bold) : Font;
            TextRenderer.DrawText(g, Items[i], font,
                Rectangle.Round(new RectangleF(seg.X, 0, seg.Width, Height)),
                on ? Color.White : Idle,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            if (on) font.Dispose();
        }
    }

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
}
