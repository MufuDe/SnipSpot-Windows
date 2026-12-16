using System.Drawing;
using System.Drawing.Drawing2D;

namespace SnipSpot;

/// <summary>视频里能画的标注形状</summary>
enum VShape
{
    Arrow,
    Rect,
    Ellipse,
    Highlight
}

static class VShapeExt
{
    public static string Title(this VShape s)
    {
        switch (s)
        {
            case VShape.Rect: return "矩形";
            case VShape.Ellipse: return "椭圆";
            case VShape.Highlight: return "高亮";
            default: return "箭头";
        }
    }
}

/// <summary>
/// 烧进视频的标注层（箭头 / 矩形 / 椭圆 / 高亮笔）。
/// 坐标按画面比例存（0..1），拖到别的分辨率也不跑位；线宽按画面高度的比例存。
/// 和其它图层一样带出现/结束秒，只在区间内可见。
/// </summary>
sealed class VideoDrawLayer
{
    public VShape Shape = VShape.Arrow;
    /// <summary>起点（箭头尾 / 矩形的角）</summary>
    public double X1 = 0.18, Y1 = 0.20;
    /// <summary>终点（箭头尖 / 矩形的对角）</summary>
    public double X2 = 0.62, Y2 = 0.55;
    public Color Color = Color.FromArgb(255, 59, 48);
    /// <summary>线宽 = 画面高度 × WidthRel</summary>
    public double WidthRel = 0.008;
    public double StartSec = 0, EndSec = 1e9;
    /// <summary>实线 / 虚线（虚线段长跟截图工具同一个公式）</summary>
    public bool Dashed;
    /// <summary>箭头朝向：0 右（终点）1 左（起点）2 双 3 无</summary>
    public int Head;

    public bool VisibleAt(double t) => t >= StartSec && t <= EndSec;

    /// <summary>高亮笔：不透明度和截图里的语义一致（31%）</summary>
    public bool IsHighlighter => Shape == VShape.Highlight;

    /// <summary>实际画出来的线宽（占画面高度的比例）</summary>
    public double HotWidthRel => Math.Clamp(WidthRel, 0.0008, 0.12);

    public void Offset(double dx, double dy)
    {
        X1 = Math.Clamp(X1 + dx, 0, 1);
        Y1 = Math.Clamp(Y1 + dy, 0, 1);
        X2 = Math.Clamp(X2 + dx, 0, 1);
        Y2 = Math.Clamp(Y2 + dy, 0, 1);
    }

    /// <summary>归一化包住这块的矩形（带一点外扩，方便点选）</summary>
    public RectangleF BoundsNorm(double widthRel)
    {
        double pad = Math.Max(0.006, widthRel);
        double x = Math.Min(X1, X2) - pad, y = Math.Min(Y1, Y2) - pad;
        double w = Math.Abs(X2 - X1) + pad * 2, h = Math.Abs(Y2 - Y1) + pad * 2;
        return new RectangleF((float)x, (float)y, (float)w, (float)h);
    }

    public bool HitTest(double nx, double ny, double widthRel)
    {
        var b = BoundsNorm(widthRel);
        return b.Contains((float)nx, (float)ny);
    }

    public string Describe(double total)
    {
        var tail = EndSec >= total ? total : EndSec;
        string extra = (Dashed ? " 虚线" : "");
        if (Shape == VShape.Arrow)
            extra += " " + (Head == 1 ? "左" : Head == 2 ? "双" : Head == 3 ? "无" : "右");
        return Shape.Title() + extra + "   " + StartSec.ToString("0.0") + "s–" + tail.ToString("0.0") + "s";
    }
}

/// <summary>把标注层画到帧上（预览与导出共用一份，保证看到什么就导出什么）</summary>
static class VideoDrawRenderer
{
    /// <summary>高亮笔的透明度，和截图工具一致：78/255 ≈ 31%</summary>
    const int HighlightAlpha = 78;

    public static bool HasWork(List<VideoDrawLayer> layers, double t)
    {
        if (layers == null) return false;
        foreach (var l in layers)
            if (l.VisibleAt(t)) return true;
        return false;
    }

    public static void DrawOnto(Graphics g, SizeF frame, List<VideoDrawLayer> layers, double t)
    {
        if (layers == null || layers.Count == 0) return;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        foreach (var l in layers)
        {
            if (!l.VisibleAt(t)) continue;
            DrawOne(g, frame, l);
        }
    }

    /// <summary>画单个标注；frame 是这块画布的像素尺寸（预览、缩略、导出都走这里）</summary>
    public static void DrawOne(Graphics g, SizeF frame, VideoDrawLayer l)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        switch (l.Shape)
        {
            case VShape.Rect: DrawBox(g, frame, l, false); break;
            case VShape.Ellipse: DrawBox(g, frame, l, true); break;
            case VShape.Highlight: DrawHighlight(g, frame, l); break;
            default: DrawArrow(g, frame, l); break;
        }
    }

    /// <summary>虚线：段 max(4, 3w)、空 max(3, 2w)，换成「线宽倍数」交给 DashPattern</summary>
    static void ApplyDash(Pen pen, float w, VideoDrawLayer l)
    {
        if (!l.Dashed) return;
        pen.DashStyle = DashStyle.Custom;
        pen.DashCap = DashCap.Flat;
        pen.DashPattern = new[]
        {
            Math.Max(4f / w, 3f),
            Math.Max(3f / w, 2f)
        };
    }

    static float Px(SizeF frame, VideoDrawLayer l) =>
        (float)Math.Max(1.5, frame.Height * l.HotWidthRel);

    static PointF Pt(SizeF frame, double nx, double ny) =>
        new PointF((float)(nx * frame.Width), (float)(ny * frame.Height));

    static void DrawArrow(Graphics g, SizeF frame, VideoDrawLayer l)
    {
        float w = Px(frame, l);
        var a = Pt(frame, l.X1, l.Y1);
        var b = Pt(frame, l.X2, l.Y2);
        float dx = b.X - a.X, dy = b.Y - a.Y;
        float len = (float)Math.Sqrt(dx * dx + dy * dy);
        if (len < 2f) return;
        float ux = dx / len, uy = dy / len;

        float head = Math.Max(11f, w * 4.4f);
        head = Math.Min(head, len * 0.9f);
        bool atEnd = l.Head == 0 || l.Head == 2;
        bool atStart = l.Head == 1 || l.Head == 2;
        float trim = head * 0.85f;

        var from = atStart ? new PointF(a.X + ux * trim, a.Y + uy * trim) : a;
        var to = atEnd ? new PointF(b.X - ux * trim, b.Y - uy * trim) : b;

        using var pen = new Pen(l.Color, w)
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round,
            LineJoin = LineJoin.Round
        };
        ApplyDash(pen, w, l);
        if (Math.Abs(to.X - from.X) + Math.Abs(to.Y - from.Y) > 0.5f) g.DrawLine(pen, from, to);

        using var brush = new SolidBrush(l.Color);
        if (atEnd) g.FillPolygon(brush, HeadTri(b, ux, uy, head));
        if (atStart) g.FillPolygon(brush, HeadTri(a, -ux, -uy, head));
    }

    /// <summary>三角头：tip 是尖端，dir 是尖端朝向（单位向量）</summary>
    static PointF[] HeadTri(PointF tip, float ux, float uy, float head)
    {
        float half = head * 0.42f;
        return new[]
        {
            tip,
            new PointF(tip.X - ux * head - uy * half, tip.Y - uy * head + ux * half),
            new PointF(tip.X - ux * head + uy * half, tip.Y - uy * head - ux * half)
        };
    }

    static void DrawBox(Graphics g, SizeF frame, VideoDrawLayer l, bool ellipse)
    {
        float w = Px(frame, l);
        var a = Pt(frame, l.X1, l.Y1);
        var b = Pt(frame, l.X2, l.Y2);
        var r = new RectangleF(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y),
                               Math.Abs(b.X - a.X), Math.Abs(b.Y - a.Y));
        if (r.Width < 2 || r.Height < 2) return;
        using var pen = new Pen(l.Color, w) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round };
        ApplyDash(pen, w, l);
        if (ellipse) g.DrawEllipse(pen, r);
        else g.DrawRectangle(pen, r.X, r.Y, r.Width, r.Height);
    }

    static void DrawHighlight(Graphics g, SizeF frame, VideoDrawLayer l)
    {
        float w = Px(frame, l);
        using var pen = new Pen(Color.FromArgb(HighlightAlpha, l.Color), w)
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round,
            LineJoin = LineJoin.Round
        };
        ApplyDash(pen, w, l);
        g.DrawLine(pen, Pt(frame, l.X1, l.Y1), Pt(frame, l.X2, l.Y2));
    }

    /// <summary>按 1080p 折算的像素线宽，给界面显示用</summary>
    public static int PxAt1080(VideoDrawLayer l) => (int)Math.Round(l.HotWidthRel * 1080);

    public static void SetPxAt1080(VideoDrawLayer l, int px)
    {
        // 所见即所得：设多少像素就画多少像素（高亮只是更透明，不再额外加粗）
        l.WidthRel = Math.Clamp(px, 2, 120) / 1080.0;
    }
}