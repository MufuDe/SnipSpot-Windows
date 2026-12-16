using System.Drawing;
using System.Drawing.Drawing2D;

namespace SnipSpot;

/// <summary>
/// 深色参数条：左边标题、中间滑杆、右边数值。
/// 截图编辑的标注参数条、视频图层编辑窗共用这一套外观，避免同一个软件里两种长相。
/// </summary>
sealed class ParamBar : Control
{
    static readonly Color BarBg = Color.FromArgb(44, 46, 52);
    static readonly Color BarBorder = Color.FromArgb(62, 64, 72);
    static readonly Color Accent = Color.FromArgb(10, 132, 255);

    public string Caption = "";
    public string Suffix = "";
    /// <summary>数值保留几位小数（0 = 整数）</summary>
    public int Decimals;
    public int Minimum;
    public int Maximum = 100;

    int _value;
    bool dragging;

    public event Action<int>? ValueChanged;

    public ParamBar()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint
                 | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Height = 34;
        BackColor = Color.FromArgb(250, 250, 250);
        Cursor = Cursors.Hand;
    }

    public int Value
    {
        get => _value;
        set
        {
            int v = Math.Max(Minimum, Math.Min(Maximum, value));
            if (v == _value) return;
            _value = v;
            Invalidate();
            ValueChanged?.Invoke(_value);
        }
    }

    public void SetRange(int min, int max, int value)
    {
        Minimum = min;
        Maximum = Math.Max(min + 1, max);
        _value = Math.Max(Minimum, Math.Min(Maximum, value));
        Invalidate();
    }

    string ValueText => (Decimals > 0 ? (_value / Math.Pow(10, Decimals)).ToString("F" + Decimals) : _value.ToString()) + Suffix;

    Rectangle TrackRect()
    {
        int captionW = string.IsNullOrEmpty(Caption) ? 0 : TextRenderer.MeasureText(Caption, Font).Width + 10;
        int valueW = TextRenderer.MeasureText(ValueText, Font).Width + 12;
        int x = 10 + captionW;
        int w = Math.Max(40, Width - x - valueW - 10);
        return new Rectangle(x, Height / 2 - 2, w, 4);
    }

    int KnobX()
    {
        var t = TrackRect();
        float k = (_value - Minimum) / (float)Math.Max(1, Maximum - Minimum);
        return t.X + (int)Math.Round(k * t.Width);
    }

    void SetFromX(int px)
    {
        var t = TrackRect();
        float k = (px - t.X) / (float)Math.Max(1, t.Width);
        k = Math.Max(0, Math.Min(1, k));
        Value = (int)Math.Round(Minimum + k * (Maximum - Minimum));
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        dragging = true;
        SetFromX(e.X);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (dragging) SetFromX(e.X);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        dragging = false;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var r = new RectangleF(0.5f, 0.5f, Width - 1, Height - 1);
        using (var path = Round(r, 8f))
        using (var bg = new SolidBrush(BarBg))
            g.FillPath(bg, path);
        using (var path = Round(r, 8f))
        using (var pen = new Pen(BarBorder, 1f))
            g.DrawPath(pen, path);

        int cy = Height / 2;
        int x = 10;
        if (!string.IsNullOrEmpty(Caption))
        {
            TextRenderer.DrawText(g, Caption, Font, new Point(x, cy - Font.Height / 2),
                Color.FromArgb(205, 208, 216));
            x += TextRenderer.MeasureText(Caption, Font).Width + 10;
        }

        var t = TrackRect();
        using (var track = new SolidBrush(Color.FromArgb(70, 255, 255, 255)))
            g.FillRectangle(track, t.X, t.Y, t.Width, t.Height);
        float k = (_value - Minimum) / (float)Math.Max(1, Maximum - Minimum);
        using (var fill = new SolidBrush(Accent))
            g.FillRectangle(fill, t.X, t.Y, (int)(k * t.Width), t.Height);
        using (var knob = new SolidBrush(Color.White))
            g.FillEllipse(knob, KnobX() - 6, cy - 6, 12, 12);

        var vtxt = ValueText;
        int vw = TextRenderer.MeasureText(vtxt, Font).Width;
        TextRenderer.DrawText(g, vtxt, Font, new Point(Width - 10 - vw, cy - Font.Height / 2),
            Color.FromArgb(235, 238, 245));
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