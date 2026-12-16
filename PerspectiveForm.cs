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
    readonly System.Windows.Forms.Timer previewTimer;
    bool dirty = true;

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

        previewTimer = new System.Windows.Forms.Timer { Interval = 90 };
        previewTimer.Tick += (s, e) => { if (dirty) { RenderPreview(); dirty = false; } };
        previewTimer.Start();
        Open.Add(this);
    }

    const int GrabCorner = 30;  // 角点抓取半径，比 mac 的 22pt 视觉半径再宽一点，好抓
    const int GrabEdge = 22;    // 边中点抓取半径

    static readonly string[] Labels = { "左上", "右上", "右下", "左下" };

    /// <summary>默认四点：居中内缩 18% / 16%</summary>
    void DefaultQuad()
    {
        float w = Width, h = Height;
        quad[0] = new PointF(w * 0.18f, h * 0.16f);
        quad[1] = new PointF(w * 0.82f, h * 0.16f);
        quad[2] = new PointF(w * 0.82f, h * 0.84f);
        quad[3] = new PointF(w * 0.18f, h * 0.84f);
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

    protected override void OnClosed(EventArgs e)
    {
        previewTimer.Stop();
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

        for (int i = 0; i < 4; i++)
        {
            var p = quad[i];
            bool hot = i == selected || (i == hoverIndex && dragIndex < 0);
            float r = hot ? 9f : 7f;
            using (var fill = new SolidBrush(Color.FromArgb(hot ? 240 : 160, 90, 255)))
                g.FillEllipse(fill, p.X - r, p.Y - r, r * 2, r * 2);
            using (var ring = new Pen(Color.White, hot ? 2.6f : 2f))
                g.DrawEllipse(ring, p.X - r, p.Y - r, r * 2, r * 2);
            if (hot)
                using (var halo = new Pen(Color.FromArgb(90, 90, 255), 1.2f))
                    g.DrawEllipse(halo, p.X - r - 5, p.Y - r - 5, (r + 5) * 2, (r + 5) * 2);
            using var font = new Font("Microsoft YaHei UI", 12f, GraphicsUnit.Pixel);
            using var brush = new SolidBrush(Color.White);
            g.DrawString((i + 1) + " " + Labels[i], font, brush, p.X + 12, p.Y - 9);
        }

        // 四条边的中点：拖它整条边平移（角点单独拖只是转一个角，整边挪更常用）
        for (int i = 0; i < 4; i++)
        {
            var m = EdgeMid(i);
            bool hot = i == dragEdge || (i == hoverEdge && dragEdge < 0);
            using (var f = new SolidBrush(Color.FromArgb(hot ? 235 : 150, 255, 255, 255)))
                g.FillRectangle(f, m.X - 4, m.Y - 4, 8, 8);
            using (var p2 = new Pen(Color.FromArgb(hot ? 255 : 190, 90, 255), hot ? 2f : 1.3f))
                g.DrawRectangle(p2, m.X - 4, m.Y - 4, 8, 8);
        }

        DrawBar(g);
    }

    Rectangle BarRect()
    {
        int w = 548, h = 52;
        return new Rectangle((Width - w) / 2, Height - h - 36, w, h);
    }

    void DrawBar(Graphics g)
    {
        var r = BarRect();
        using (var bg = new SolidBrush(Color.FromArgb(240, 28, 28, 30)))
            g.FillRectangle(bg, r);
        using var font = new Font("Microsoft YaHei UI", 12f, GraphicsUnit.Pixel);
        using var brush = new SolidBrush(Color.FromArgb(235, 235, 235));
        var size = SourceSize();
        var text = "拖角点对准四边 · 拖边中点整边平移 · 拖内部整体移动 · 输出 " + size.Width + " × " + size.Height;
        g.DrawString(text, font, brush, r.X + 14, r.Y + 10);

        using var font2 = new Font("Microsoft YaHei UI", 11f, GraphicsUnit.Pixel);
        using var hint = new SolidBrush(Color.FromArgb(150, 255, 255, 255));
        g.DrawString("1–4 选角点 · 方向键微调 1px／Shift 10px · 双击复位 · R 重选 · Enter 校正 · Esc 退出", font2, hint, r.X + 14, r.Y + 30);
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
        const int pw = 340, ph = 240, m = 30;
        var size = new Size(pw, ph + 26);
        var cands = new[]
        {
            new Rectangle(Width - size.Width - m, m, size.Width, size.Height),
            new Rectangle(m, m, size.Width, size.Height),
            new Rectangle(m, Height - size.Height - m, size.Width, size.Height),
            new Rectangle(Width - size.Width - m, Height - size.Height - m, size.Width, size.Height)
        };
        var bar = Rectangle.Inflate(BarRect(), 8, 8);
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
        int pw = 340;
        var box = PreviewBox();
        // 拖某个角、而那个角还压在面板里：面板变淡，别把角点盖死（角点本身画在面板上面）
        bool faded = false;
        var watch = new List<PointF>();
        if (dragIndex >= 0) watch.Add(quad[dragIndex]);
        else watch.AddRange(quad);
        foreach (var q in watch)
        {
            var big = Rectangle.Inflate(box, 14, 14);
            if (big.Contains((int)q.X, (int)q.Y)) faded = true;
        }
        using (var bg = new SolidBrush(Color.FromArgb(faded ? 70 : 235, 20, 20, 22)))
            g.FillRectangle(bg, box);
        using var font = new Font("Microsoft YaHei UI", 11f, GraphicsUnit.Pixel);
        using var brush = new SolidBrush(Color.FromArgb(faded ? 110 : 200, 255, 255, 255));
        g.DrawString("校正预览（实时）", font, brush, box.X + 10, box.Y + 6);

        var area = new Rectangle(box.X + 8, box.Y + 24, pw - 16, box.Height - 26);
        if (preview != null)
        {
            float s = Math.Min((float)area.Width / preview.Width, (float)area.Height / preview.Height);
            int w = Math.Max(1, (int)(preview.Width * s));
            int h = Math.Max(1, (int)(preview.Height * s));
            var dest = new Rectangle(area.X + (area.Width - w) / 2, area.Y + (area.Height - h) / 2, w, h);
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.DrawImage(preview, dest);
        }
    }

    Size SourceSize()
    {
        double topW = Dist(quad[0], quad[1]);
        double bottomW = Dist(quad[3], quad[2]);
        double leftH = Dist(quad[0], quad[3]);
        double rightH = Dist(quad[1], quad[2]);
        return new Size(Math.Max(2, (int)Math.Round((topW + bottomW) / 2)),
                        Math.Max(2, (int)Math.Round((leftH + rightH) / 2)));
    }

    static double Dist(PointF a, PointF b)
    {
        double dx = a.X - b.X, dy = a.Y - b.Y;
        return Math.Sqrt(dx * dx + dy * dy);
    }

    void RenderPreview()
    {
        try
        {
            var size = SourceSize();
            int w = Math.Min(size.Width, 900);
            int h = Math.Max(2, (int)(size.Height * (double)w / size.Width));
            preview?.Dispose();
            preview = Warp.Rectify(shot, quad, new Size(w, h));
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
            RepaintNow();
            return;
        }
        if (dragWhole)
        {
            float dx = p.X - dragWholeFrom.X, dy = p.Y - dragWholeFrom.Y;
            for (int i = 0; i < 4; i++)
                quad[i] = new PointF(dragWholeBase[i].X + dx, dragWholeBase[i].Y + dy);
            RepaintNow();
            return;
        }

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
        if (HitCorner(p) >= 0 || HitEdge(p) >= 0)
        {
            DefaultQuad();
            selected = -1;
            hoverIndex = -1;
            hoverEdge = -1;
            RepaintNow();
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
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
        if (e.KeyCode == Keys.R)
        {
            DefaultQuad();
            selected = -1;
            RepaintNow();
            return;
        }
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
        var size = SourceSize();
        var warped = Warp.Rectify(shot, quad, size);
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