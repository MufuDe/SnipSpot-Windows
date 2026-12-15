using System.Drawing.Drawing2D;

namespace SnipSpot;

enum Tool { Rect, Ellipse, Arrow, Pen, Text, Mosaic, Number }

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
}

/// <summary>标注模型与绘制（GDI+），坐标与截图位图一致</summary>
static class Renderer
{
    public static readonly Color[] Palette =
    {
        Color.FromArgb(255, 59, 48),     // 红
        Color.FromArgb(255, 204, 0),     // 黄
        Color.FromArgb(52, 199, 89),     // 绿
        Color.FromArgb(0, 122, 255),     // 蓝
        Color.White,
        Color.Black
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
                case Tool.Text:
                {
                    using var font = new Font("Microsoft YaHei UI", Math.Max(14, a.Width * 5.5f), FontStyle.Bold, GraphicsUnit.Pixel);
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
                    int bw = Math.Max(1, r.Width / 14);
                    int bh = Math.Max(1, r.Height / 14);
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

    static void DrawArrow(Graphics g, Pen pen, Annotation a)
    {
        var p0 = a.Start;
        var p1 = a.End;
        double dx = p1.X - p0.X, dy = p1.Y - p0.Y;
        double len = Math.Sqrt(dx * dx + dy * dy);
        if (len < 3) return;
        double ux = dx / len, uy = dy / len;
        double head = Math.Max(11, a.Width * 4.4);
        var tip = new PointF(p1.X, p1.Y);
        var basePt = new PointF((float)(p1.X - ux * head), (float)(p1.Y - uy * head));
        var left = new PointF((float)(basePt.X - uy * head * 0.45), (float)(basePt.Y + ux * head * 0.45));
        var right = new PointF((float)(basePt.X + uy * head * 0.45), (float)(basePt.Y - ux * head * 0.45));

        g.DrawLine(pen, p0, new PointF((float)(basePt.X + ux * head * 0.1), (float)(basePt.Y + uy * head * 0.1)));
        using var brush = new SolidBrush(a.Color);
        g.FillPolygon(brush, new[] { tip, left, right });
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
                Number = a.Number
            };
            foreach (var p in a.Points) c.Points.Add(new Point(p.X + dx, p.Y + dy));
            list.Add(c);
        }
        return list;
    }
}