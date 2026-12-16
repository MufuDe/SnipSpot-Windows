using System.Drawing.Drawing2D;

namespace SnipSpot;

enum Tool { Rect, Ellipse, Arrow, Pen, Text, Mosaic, Number, Highlight }

/// <summary>线型：实线 / 虚线</summary>
enum LineStyle { Solid, Dashed }

/// <summary>箭头朝向：右（终点）/ 左（起点）/ 双向 / 无</summary>
enum ArrowHead { End, Start, Both, None }

static class ArrowHeadExt
{
    public static bool AtEnd(this ArrowHead h) => h == ArrowHead.End || h == ArrowHead.Both;
    public static bool AtStart(this ArrowHead h) => h == ArrowHead.Start || h == ArrowHead.Both;
}

class Annotation
{
    public Tool Kind;
    public Point Start;
    public Point End;
    public List<Point> Points = new List<Point>();
    public string Text = "";
    public Color Color = Color.Red;
    public int Width = 3;
    public int Number;
    /// <summary>文字字号（像素），&lt;=0 时按线宽推算</summary>
    public int FontSize;
    /// <summary>文字字体名，空串表示默认字体</summary>
    public string FontName = "";
    /// <summary>线型：实线 / 虚线（矩形、圆形、箭头、画笔）</summary>
    public LineStyle LineStyle = LineStyle.Solid;
    /// <summary>箭头朝向</summary>
    public ArrowHead ArrowHead = ArrowHead.End;

    /// <summary>深拷贝（撤销快照用：列表里的对象是原地改的，不拷会一起变）</summary>
    public Annotation Clone() => new Annotation
    {
        Kind = Kind,
        Start = Start,
        End = End,
        Points = new List<Point>(Points),
        Text = Text,
        Color = Color,
        Width = Width,
        Number = Number,
        FontSize = FontSize,
        FontName = FontName,
        LineStyle = LineStyle,
        ArrowHead = ArrowHead
    };
}

/// <summary>标注模型与绘制（GDI+），坐标与截图位图一致</summary>
static class Renderer
{
    /// <summary>8 色板和 macOS 版一一对应（红 橙 黄 绿 蓝 紫 白 近黑）</summary>
    public static readonly Color[] Palette =
    {
        Color.FromArgb(255, 59, 48),     // 红
        Color.FromArgb(255, 149, 0),     // 橙
        Color.FromArgb(255, 214, 10),    // 黄
        Color.FromArgb(52, 199, 89),     // 绿
        Color.FromArgb(10, 132, 255),    // 蓝
        Color.FromArgb(175, 82, 222),    // 紫
        Color.White,                     // 白
        Color.FromArgb(24, 24, 28)       // 近黑
    };

    public static Rectangle Norm(Point a, Point b) => new Rectangle(
        Math.Min(a.X, b.X), Math.Min(a.Y, b.Y),
        Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));

    public static void Draw(Graphics g, List<Annotation> list, Bitmap source, Rectangle frame)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        foreach (var a in list)
        {
            using var pen = new Pen(a.Color, a.Width) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
            if (a.LineStyle == LineStyle.Dashed && a.Kind != Tool.Mosaic && a.Kind != Tool.Text && a.Kind != Tool.Number)
                ApplyDash(pen, a.Width);
            switch (a.Kind)
            {
                case Tool.Rect:
                {
                    var r = Norm(a.Start, a.End);
                    g.DrawRectangle(pen, r.X, r.Y, r.Width, r.Height);
                    break;
                }
                case Tool.Ellipse:
                    g.DrawEllipse(pen, Norm(a.Start, a.End));
                    break;
                case Tool.Arrow:
                    DrawArrow(g, pen, a);
                    break;
                case Tool.Pen:
                {
                    if (a.Points.Count < 2) break;
                    g.DrawLines(pen, a.Points.ToArray());
                    break;
                }
                case Tool.Highlight:
                {
                    if (a.Points.Count < 2) break;
                    // 马克笔：半透明、粗、圆头，压在文字上还能看清字
                    using var hl = new Pen(Color.FromArgb(78, a.Color), a.Width)
                    {
                        StartCap = LineCap.Round,
                        EndCap = LineCap.Round,
                        LineJoin = LineJoin.Round
                    };
                    if (a.LineStyle == LineStyle.Dashed) ApplyDash(hl, a.Width);
                    g.DrawLines(hl, a.Points.ToArray());
                    break;
                }
                case Tool.Text:
                {
                    using var font = TextFont(a);
                    using var shadow = new SolidBrush(Color.FromArgb(140, 0, 0, 0));
                    using var brush = new SolidBrush(a.Color);
                    var pos = new PointF(a.Start.X, a.Start.Y);
                    g.DrawString(a.Text, font, shadow, pos.X + 1.5f, pos.Y + 1.5f);
                    g.DrawString(a.Text, font, brush, pos);
                    break;
                }
                case Tool.Mosaic:
                {
                    var r = Norm(a.Start, a.End);
                    r.Intersect(frame);
                    if (source == null || r.Width < 2 || r.Height < 2) break;
                    int grain = Math.Max(3, a.Width);
                    int bw = Math.Max(1, r.Width / grain);
                    int bh = Math.Max(1, r.Height / grain);
                    using var small = new Bitmap(bw, bh);
                    using (var sg = Graphics.FromImage(small))
                    {
                        sg.InterpolationMode = InterpolationMode.NearestNeighbor;
                        sg.PixelOffsetMode = PixelOffsetMode.Half;
                        sg.DrawImage(source, new Rectangle(0, 0, bw, bh), r, GraphicsUnit.Pixel);
                    }
                    var old = g.InterpolationMode;
                    var oldPix = g.PixelOffsetMode;
                    g.InterpolationMode = InterpolationMode.NearestNeighbor;
                    g.PixelOffsetMode = PixelOffsetMode.Half;
                    g.DrawImage(small, r);
                    g.InterpolationMode = old;
                    g.PixelOffsetMode = oldPix;
                    break;
                }
                case Tool.Number:
                {
                    int rad = 13 + a.Width;
                    var c = a.Start;
                    using var fill = new SolidBrush(a.Color);
                    using var ring = new Pen(Color.FromArgb(235, 255, 255, 255), 1.6f);
                    g.FillEllipse(fill, c.X - rad, c.Y - rad, rad * 2, rad * 2);
                    g.DrawEllipse(ring, c.X - rad, c.Y - rad, rad * 2, rad * 2);
                    using var font = new Font("Microsoft YaHei UI", rad * 1.15f, FontStyle.Bold, GraphicsUnit.Pixel);
                    using var white = new SolidBrush(Color.White);
                    var s = (a.Number <= 0 ? 1 : a.Number).ToString();
                    var size = g.MeasureString(s, font);
                    g.DrawString(s, font, white, c.X - size.Width / 2f, c.Y - size.Height / 2f);
                    break;
                }
            }
        }
    }

    /// <summary>文字标注该用的字体：按 FontName 找，找不到退回雅黑</summary>
    public static Font TextFont(Annotation a)
    {
        float size = a.FontSize > 0 ? a.FontSize : Math.Max(14, a.Width * 5.5f);
        string name = string.IsNullOrEmpty(a.FontName) ? "Microsoft YaHei UI" : a.FontName;
        try { return new Font(name, size, FontStyle.Bold, GraphicsUnit.Pixel); }
        catch { return new Font("Microsoft YaHei UI", size, FontStyle.Bold, GraphicsUnit.Pixel); }
    }

    /// <summary>虚线：虚长 = max(4, w*3)，空长 = max(3, w*2)，都按线宽归一化</summary>
    static void ApplyDash(Pen pen, int width)
    {
        float w = Math.Max(1, width);
        pen.DashStyle = DashStyle.Custom;
        pen.DashPattern = new[] { Math.Max(4f, w * 3f) / w, Math.Max(3f, w * 2f) / w };
    }

    /// <summary>一个箭头三角：tip 为尖端，方向 (ux,uy) 指向尖端外侧</summary>
    static PointF[] HeadPoints(PointF tip, double ux, double uy, double head)
    {
        double bx = tip.X - ux * head, by = tip.Y - uy * head;
        return new[]
        {
            tip,
            new PointF((float)(bx - uy * head * 0.45), (float)(by + ux * head * 0.45)),
            new PointF((float)(bx + uy * head * 0.45), (float)(by - ux * head * 0.45))
        };
    }

    static void DrawArrow(Graphics g, Pen pen, Annotation a)
    {
        var p0 = a.Start;
        var p1 = a.End;
        double dx = p1.X - p0.X, dy = p1.Y - p0.Y;
        double len = Math.Sqrt(dx * dx + dy * dy);
        if (len < 3) return;
        double ux = dx / len, uy = dy / len;
        double head = Math.Max(11, a.Width * 4.4);

        bool atEnd = a.ArrowHead.AtEnd();
        bool atStart = a.ArrowHead.AtStart();

        // 线缩到箭头根部，别让线头从三角里戳出来
        double sOff = atStart ? head * 0.85 : 0;
        double eOff = atEnd ? head * 0.85 : 0;
        var sPt = new PointF((float)(p0.X + ux * sOff), (float)(p0.Y + uy * sOff));
        var ePt = new PointF((float)(p1.X - ux * eOff), (float)(p1.Y - uy * eOff));
        double lineLen = len - sOff - eOff;
        if (lineLen > 0.5)
            g.DrawLine(pen, sPt, ePt);

        using var brush = new SolidBrush(a.Color);
        if (atEnd) g.FillPolygon(brush, HeadPoints(new PointF(p1.X, p1.Y), ux, uy, head));
        if (atStart) g.FillPolygon(brush, HeadPoints(new PointF(p0.X, p0.Y), -ux, -uy, head));
    }

    /// <summary>标注的大致外框（用于选中高亮和命中判断）</summary>
    public static Rectangle Bounds(Annotation a)
    {
        switch (a.Kind)
        {
            case Tool.Rect:
            case Tool.Ellipse:
            case Tool.Mosaic:
                return Rectangle.Inflate(Norm(a.Start, a.End), a.Width, a.Width);
            case Tool.Arrow:
            {
                var r = Norm(a.Start, a.End);
                return Rectangle.Inflate(r, (int)(a.Width * 2.5) + 6, (int)(a.Width * 2.5) + 6);
            }
            case Tool.Highlight:
            {
                if (a.Points.Count == 0) return Rectangle.Empty;
                int hminX = int.MaxValue, hminY = int.MaxValue, hmaxX = int.MinValue, hmaxY = int.MinValue;
                foreach (var p in a.Points)
                {
                    hminX = Math.Min(hminX, p.X); hminY = Math.Min(hminY, p.Y);
                    hmaxX = Math.Max(hmaxX, p.X); hmaxY = Math.Max(hmaxY, p.Y);
                }
                return Rectangle.Inflate(Rectangle.FromLTRB(hminX, hminY, hmaxX, hmaxY), a.Width / 2, a.Width / 2);
            }
            case Tool.Pen:
            {
                if (a.Points.Count == 0) return Rectangle.Empty;
                int minX = int.MaxValue, minY = int.MaxValue, maxX = int.MinValue, maxY = int.MinValue;
                foreach (var p in a.Points)
                {
                    minX = Math.Min(minX, p.X); minY = Math.Min(minY, p.Y);
                    maxX = Math.Max(maxX, p.X); maxY = Math.Max(maxY, p.Y);
                }
                return Rectangle.FromLTRB(minX, minY, maxX, maxY);
            }
            case Tool.Text:
            {
                float fs = a.FontSize > 0 ? a.FontSize : Math.Max(14, a.Width * 5.5f);
                int w = Math.Max(10, (int)((a.Text ?? "").Length * fs * 0.62f));
                return new Rectangle(a.Start.X, a.Start.Y, w, (int)(fs * 1.35f));
            }
            case Tool.Number:
            {
                int rad = 13 + a.Width;
                return new Rectangle(a.Start.X - rad, a.Start.Y - rad, rad * 2, rad * 2);
            }
        }
        return Rectangle.Empty;
    }

    static bool NearOutline(Rectangle r, Point p, int tol)
    {
        bool inOuter = p.X >= r.Left - tol && p.X <= r.Right + tol && p.Y >= r.Top - tol && p.Y <= r.Bottom + tol;
        bool inInner = p.X > r.Left + tol && p.X < r.Right - tol && p.Y > r.Top + tol && p.Y < r.Bottom - tol;
        return inOuter && !inInner;
    }

    static bool NearSegment(Point p, Point a, Point b, int tol)
    {
        double dx = b.X - a.X, dy = b.Y - a.Y;
        double len2 = dx * dx + dy * dy;
        double t = len2 <= 0.001 ? 0 : ((p.X - a.X) * dx + (p.Y - a.Y) * dy) / len2;
        t = Math.Max(0, Math.Min(1, t));
        double px = a.X + t * dx, py = a.Y + t * dy;
        double ddx = p.X - px, ddy = p.Y - py;
        return ddx * ddx + ddy * ddy <= (double)tol * tol;
    }

    /// <summary>点到某条标注的距离够近就算命中，返回最上面那一笔的序号</summary>
    public static int HitTest(List<Annotation> list, Point p)
    {
        for (int i = list.Count - 1; i >= 0; i--)
        {
            var a = list[i];
            int tol = Math.Max(8, a.Width + 5);
            switch (a.Kind)
            {
                case Tool.Rect:
                case Tool.Ellipse:
                    if (NearOutline(Norm(a.Start, a.End), p, tol)) return i;
                    break;
                case Tool.Mosaic:
                    if (Norm(a.Start, a.End).Contains(p)) return i;
                    break;
                case Tool.Arrow:
                    if (NearSegment(p, a.Start, a.End, tol + 6)) return i;
                    break;
                case Tool.Pen:
                case Tool.Highlight:
                    for (int k = 1; k < a.Points.Count; k++)
                        if (NearSegment(p, a.Points[k - 1], a.Points[k], tol)) return i;
                    break;
                case Tool.Text:
                case Tool.Number:
                    if (Bounds(a).Contains(p)) return i;
                    break;
            }
        }
        return -1;
    }

    /// <summary>整笔平移</summary>
    public static void Translate(Annotation a, int dx, int dy)
    {
        a.Start = new Point(a.Start.X + dx, a.Start.Y + dy);
        a.End = new Point(a.End.X + dx, a.End.Y + dy);
        for (int i = 0; i < a.Points.Count; i++)
            a.Points[i] = new Point(a.Points[i].X + dx, a.Points[i].Y + dy);
    }

    /// <summary>把所有标注整体平移（截图裁剪到选区时用）</summary>
    public static List<Annotation> Shifted(List<Annotation> src, int dx, int dy)
    {
        var list = new List<Annotation>();
        foreach (var a in src)
        {
            var c = new Annotation
            {
                Kind = a.Kind,
                Start = new Point(a.Start.X + dx, a.Start.Y + dy),
                End = new Point(a.End.X + dx, a.End.Y + dy),
                Text = a.Text,
                Color = a.Color,
                Width = a.Width,
                Number = a.Number,
                FontSize = a.FontSize,
                FontName = a.FontName,
                LineStyle = a.LineStyle,
                ArrowHead = a.ArrowHead
            };
            foreach (var p in a.Points) c.Points.Add(new Point(p.X + dx, p.Y + dy));
            list.Add(c);
        }
        return list;
    }
}