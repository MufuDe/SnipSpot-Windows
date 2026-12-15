using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace SnipSpot;

/// <summary>滚动截屏：框一块区域，重复截图并按重叠行拼接成长图</summary>
class ScrollForm : Form
{
    public static readonly List<ScrollForm> Open = new List<ScrollForm>();
    public static Action<string> Toast;

    readonly Rectangle virtualBounds;
    readonly Bitmap screenShot;

    bool selecting = true;
    Point dragFrom;
    Rectangle sel;
    bool dragging;

    ScrollHud hud;
    System.Windows.Forms.Timer timer;
    Bitmap lastFrame;
    Bitmap result;
    int stalls;
    int steps;
    bool running;
    bool autoMode = true;
    string status = "";

    const int MaxHeight = 16000;
    /// <summary>手动模式下连续多少次 tick 没新内容就认为到底（420ms × 10 ≈ 4 秒）</summary>
    const int ManualIdleTicks = 10;

    [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] static extern void mouse_event(uint flags, uint dx, uint dy, int data, UIntPtr extra);
    const uint MOUSEEVENTF_WHEEL = 0x0800;

    public ScrollForm()
    {
        virtualBounds = Native.VirtualScreen;
        screenShot = new Bitmap(virtualBounds.Width, virtualBounds.Height);
        using (var g = Graphics.FromImage(screenShot))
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
        Open.Add(this);
    }

    protected override void OnClosed(EventArgs e)
    {
        timer?.Stop();
        timer?.Dispose();
        lastFrame?.Dispose();
        result?.Dispose();
        Open.Remove(this);
        base.OnClosed(e);
    }

    // ---------- 第一阶段：框选 ----------

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.InterpolationMode = InterpolationMode.NearestNeighbor;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        g.DrawImage(screenShot, ClientRectangle);
        using (var dim = new SolidBrush(Color.FromArgb(95, 0, 0, 0)))
            g.FillRectangle(dim, ClientRectangle);

        if (sel.Width > 1 && sel.Height > 1)
        {
            g.DrawImage(screenShot, sel, sel, GraphicsUnit.Pixel);
            using var pen = new Pen(Color.FromArgb(0, 150, 255), 1.5f);
            g.DrawRectangle(pen, sel);
            using var font = new Font("Consolas", 12f, GraphicsUnit.Pixel);
            using var fg = new SolidBrush(Color.White);
            using var bg = new SolidBrush(Color.FromArgb(205, 0, 0, 0));
            var text = sel.Width + " × " + sel.Height;
            var size = g.MeasureString(text, font);
            g.FillRectangle(bg, sel.Left, sel.Top - size.Height - 10, size.Width + 14, size.Height + 6);
            g.DrawString(text, font, fg, sel.Left + 7, sel.Top - size.Height - 8);
        }

        // 顶部说明
        using (var font = new Font("Microsoft YaHei UI", 12f, GraphicsUnit.Pixel))
        using (var fg = new SolidBrush(Color.White))
        using (var bg = new SolidBrush(Color.FromArgb(195, 0, 0, 0)))
        {
            var text = "滚动截屏：框住要滚动的内容（窗口内部，不要框标题栏） · 松开鼠标开始 · Esc 取消";
            var size = g.MeasureString(text, font);
            var r = new RectangleF((Width - size.Width) / 2f - 14, 30, size.Width + 28, size.Height + 12);
            g.FillRectangle(bg, r);
            g.DrawString(text, font, fg, r.X + 14, r.Y + 6);
        }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (!selecting) return;
        dragging = true;
        dragFrom = e.Location;
        sel = new Rectangle(e.Location, Size.Empty);
        Invalidate();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!dragging) return;
        sel = Renderer.Norm(dragFrom, e.Location);
        Invalidate();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (!dragging) return;
        dragging = false;
        sel = Rectangle.Intersect(Renderer.Norm(dragFrom, e.Location), ClientRectangle);
        if (sel.Width < 40 || sel.Height < 60)
        {
            sel = Rectangle.Empty;
            Invalidate();
            return;
        }
        selecting = false;
        StartCapture();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode == Keys.Escape)
        {
            if (running) Finish();
            else Close();
        }
    }

    // ---------- 第二阶段：滚动 + 截取 ----------

    Rectangle ScreenRegion => new Rectangle(virtualBounds.Left + sel.Left, virtualBounds.Top + sel.Top,
                                            sel.Width, sel.Height);

    void StartCapture()
    {
        Hide();                       // 覆盖层藏起来，滚轮才能落到下面那个窗口
        running = true;
        stalls = 0;
        steps = 0;

        hud = new ScrollHud(sel, virtualBounds, () => Finish(), mode =>
        {
            autoMode = mode;
            if (timer != null) timer.Interval = autoMode ? 720 : 420;
        });
        hud.Show();
        hud.SetAuto(autoMode);
        UpdateHud("准备中…");

        timer = new System.Windows.Forms.Timer { Interval = autoMode ? 720 : 420 };
        timer.Tick += (s, e) => Tick();
        timer.Start();
    }

    void UpdateHud(string text)
    {
        status = text;
        hud?.SetStatus(text);
    }

    string ProgressText
    {
        get
        {
            var head = autoMode
                ? "自动滚动中…滚到底会自动结束"
                : "用滚轮缓慢向下滚，滚到底停住（4 秒没变化自动结束）";
            return head + "\r\n已拼接 " + (result?.Height ?? sel.Height) + " px · " + steps + " 帧";
        }
    }

    /// <summary>一次 tick：先收上一轮滚动的结果，再发下一次滚动（流水线，不用嵌套计时器）</summary>
    void Tick()
    {
        if (!running) return;
        // 收上一帧（第一次 tick 只是建立基线）
        GrabAndStitch();
        if (!running) return;
        if (autoMode)
        {
            var r = ScreenRegion;
            SetCursorPos(r.Left + r.Width / 2, r.Top + r.Height / 2);
            mouse_event(MOUSEEVENTF_WHEEL, 0, 0, -120 * 3, UIntPtr.Zero);
        }
        UpdateHud(ProgressText);
    }

    Bitmap Grab()
    {
        var r = ScreenRegion;
        var bmp = new Bitmap(r.Width, r.Height);
        using (var g = Graphics.FromImage(bmp))
            g.CopyFromScreen(r.Location, Point.Empty, r.Size);
        return bmp;
    }

    void GrabAndStitch()
    {
        Bitmap frame = null;
        try
        {
            frame = Grab();
            if (lastFrame == null)
            {
                result = (Bitmap)frame.Clone();
                lastFrame = frame;
                frame = null;
                return;
            }

            // 画面几乎没变（到底了）——只看重叠行不够稳，闪烁的光标/滚动条会让重叠行对不上
            double diff = Stitcher.DiffRatio(lastFrame, frame);
            if (diff < 0.004) { Stall("已经到底了"); return; }

            int overlap = Stitcher.FindOverlap(lastFrame, frame);
            if (overlap >= frame.Height - 6) { Stall("已经到底了"); return; }

            // 自动模式每一下滚轮都该滚不少，重叠太多说明页面已经滚不动了
            int tooMuch = autoMode ? Math.Max(40, frame.Height / 8) : 8;
            if (overlap > 0 && overlap > frame.Height - tooMuch) { Stall("快到底了"); return; }
            if (overlap <= 0) { Stall("没匹配上上一帧"); return; }
            if (result.Height + (frame.Height - overlap) > MaxHeight)
            {
                Finish();
                return;
            }

            var merged = new Bitmap(result.Width, result.Height + frame.Height - overlap, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(merged))
            {
                g.DrawImage(result, 0, 0);
                var src = new Rectangle(0, overlap, frame.Width, frame.Height - overlap);
                var dst = new Rectangle(0, result.Height, frame.Width, frame.Height - overlap);
                g.DrawImage(frame, dst, src, GraphicsUnit.Pixel);
            }
            result.Dispose();
            result = merged;
            lastFrame.Dispose();
            lastFrame = frame;
            frame = null;
            stalls = 0;
            steps++;
        }
        catch (Exception) { }
        finally
        {
            frame?.Dispose();
        }
    }

    /// <summary>本次没拼出新内容：自动模式连 3 次就收工；手动模式宽限 10 次（约 4 秒）再自动收工</summary>
    void Stall(string reason)
    {
        stalls++;
        if (autoMode)
        {
            UpdateHud(reason + "（" + stalls + "/3），马上收工…");
            if (stalls >= 3) Finish();
            return;
        }
        if (stalls >= ManualIdleTicks)
        {
            UpdateHud("没再滚了，收工。");
            Finish();
            return;
        }
        if (stalls == 3)
            UpdateHud(reason + "——继续往下滚，停住 " + (ManualIdleTicks * 420 / 1000) + " 秒也会自动结束");
        else
            UpdateHud(ProgressText);
    }

    void Finish()
    {
        if (!running) return;
        running = false;
        timer?.Stop();
        hud?.Close();
        hud = null;
        Hide();

        if (result == null)
        {
            Close();
            return;
        }

        var stitched = (Bitmap)result.Clone();
        Config.SaveToHistory(stitched);
        Close();
        var win = new ScrollResultForm(stitched);
        win.Show();
        win.Activate();
    }

    public static void CloseAll()
    {
        foreach (var f in Open.ToList()) f.Close();
    }
}

/// <summary>滚动时浮在屏幕上的小控制条</summary>
class ScrollHud : Form
{
    readonly Label label;
    readonly Button btnAuto;
    readonly Button btnManual;
    readonly Button btnStop;
    bool auto = true;

    public ScrollHud(Rectangle sel, Rectangle virtualBounds, Action onStop, Action<bool> onMode)
    {
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
        ShowInTaskbar = false;
        BackColor = Color.FromArgb(32, 32, 34);
        Width = 470;
        Height = 92;

        int x = virtualBounds.Left + Math.Max(10, Math.Min(sel.Left + (sel.Width - Width) / 2,
                                                      virtualBounds.Width - Width - 10));
        int y = virtualBounds.Top + sel.Bottom + 12;
        if (y + Height > virtualBounds.Bottom - 10)
            y = virtualBounds.Top + Math.Max(10, sel.Top - Height - 12);
        Location = new Point(x, y);
        KeyPreview = true;
        KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) onStop(); };

        label = new Label
        {
            ForeColor = Color.White,
            BackColor = Color.Transparent,
            Font = new Font("Microsoft YaHei UI", 9.5f),
            Location = new Point(14, 10),
            AutoSize = false,
            Width = 440,
            Height = 36,
            Text = "准备中…"
        };
        Controls.Add(label);

        btnAuto = SmallButton("自动滚动", 14, 52, (s, e) => { auto = true; Style(); onMode(true); });
        btnManual = SmallButton("我手动滚", 110, 52, (s, e) => { auto = false; Style(); onMode(false); });
        btnStop = SmallButton("停止并编辑（Esc）", 206, 52, (s, e) => onStop());
        btnStop.Width = 150;
        Controls.Add(btnAuto);
        Controls.Add(btnManual);
        Controls.Add(btnStop);

        Style();
    }

    Button SmallButton(string text, int x, int y, EventHandler onClick)
    {
        var b = new Button
        {
            Text = text,
            Location = new Point(x, y),
            Size = new Size(90, 28),
            FlatStyle = FlatStyle.Flat,
            ForeColor = Color.White,
            BackColor = Color.FromArgb(60, 60, 64),
            Font = new Font("Microsoft YaHei UI", 9f)
        };
        b.FlatAppearance.BorderColor = Color.FromArgb(90, 90, 95);
        b.Click += onClick;
        return b;
    }

    void Style()
    {
        btnAuto.BackColor = auto ? Color.FromArgb(0, 120, 215) : Color.FromArgb(60, 60, 64);
        btnManual.BackColor = auto ? Color.FromArgb(60, 60, 64) : Color.FromArgb(0, 120, 215);
    }

    public void SetAuto(bool value) { auto = value; Style(); }

    public void SetStatus(string text)
    {
        if (label != null) label.Text = text;
    }
}

/// <summary>滚动截屏的拼接算法：找上下两帧的重叠行</summary>
static class Stitcher
{
    const int MinOverlap = 24;

    public static int FindOverlap(Bitmap prev, Bitmap next)
    {
        if (prev.Width != next.Width || prev.Height != next.Height) return -1;
        int w = prev.Width, h = prev.Height;
        if (h < MinOverlap * 2) return -1;

        var rect = new Rectangle(0, 0, w, h);
        BitmapData da = null, db = null;
        try
        {
            da = prev.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            db = next.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            int sa = da.Stride, sb = db.Stride;
            var pa = new byte[sa * h];
            var pb = new byte[sb * h];
            Marshal.Copy(da.Scan0, pa, 0, pa.Length);
            Marshal.Copy(db.Scan0, pb, 0, pb.Length);

            // 从上往下扫：重叠高度 k 从 h-2 递减，命中即返回最大重叠
            for (int k = h - 2; k >= MinOverlap; k--)
            {
                int sampleRows = Math.Min(12, Math.Max(3, k / 12));
                bool ok = true;
                for (int i = 0; i < sampleRows && ok; i++)
                {
                    int rowInNext = (int)((double)i / sampleRows * k);
                    int rowInPrev = h - k + rowInNext;
                    ok = RowEqual(pa, sa, rowInPrev, pb, sb, rowInNext, w);
                }
                if (ok) return k;
            }
            return 0;
        }
        catch (Exception)
        {
            return 0;
        }
        finally
        {
            if (da != null) prev.UnlockBits(da);
            if (db != null) next.UnlockBits(db);
        }
    }

    /// <summary>两帧的差异比例（0~1）：抽样比较，用来判断「画面根本没动」</summary>
    public static double DiffRatio(Bitmap a, Bitmap b)
    {
        if (a == null || b == null || a.Width != b.Width || a.Height != b.Height) return 1.0;
        var rect = new Rectangle(0, 0, a.Width, a.Height);
        BitmapData da = null, db = null;
        try
        {
            da = a.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            db = b.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            int sa = da.Stride, sb = db.Stride;
            int w = a.Width, h = a.Height;
            var pa = new byte[sa * h];
            var pb = new byte[sb * h];
            Marshal.Copy(da.Scan0, pa, 0, pa.Length);
            Marshal.Copy(db.Scan0, pb, 0, pb.Length);

            int stepX = Math.Max(1, w / 160);
            int stepY = Math.Max(1, h / 160);
            long changed = 0, total = 0;
            for (int y = 0; y < h; y += stepY)
            {
                int oa = y * sa, ob = y * sb;
                for (int x = 0; x < w; x += stepX)
                {
                    int ia = oa + x * 4, ib = ob + x * 4;
                    int d = Math.Abs(pa[ia] - pb[ib]) + Math.Abs(pa[ia + 1] - pb[ib + 1]) + Math.Abs(pa[ia + 2] - pb[ib + 2]);
                    if (d > 24) changed++;
                    total++;
                }
            }
            return total == 0 ? 1.0 : changed / (double)total;
        }
        catch (Exception)
        {
            return 1.0;
        }
        finally
        {
            if (da != null) a.UnlockBits(da);
            if (db != null) b.UnlockBits(db);
        }
    }

    static bool RowEqual(byte[] a, int strideA, int rowA, byte[] b, int strideB, int rowB, int width)
    {
        int oa = rowA * strideA, ob = rowB * strideB;
        int step = width > 400 ? 3 : 1;
        long diff = 0;
        int samples = 0;
        for (int x = 0; x < width; x += step)
        {
            int ia = oa + x * 4, ib = ob + x * 4;
            diff += Math.Abs(a[ia] - b[ib]) + Math.Abs(a[ia + 1] - b[ib + 1]) + Math.Abs(a[ia + 2] - b[ib + 2]);
            samples += 3;
            if (diff > 30L * samples) return false;
        }
        return true;
    }
}