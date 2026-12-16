using System.Drawing.Drawing2D;

namespace SnipSpot;

/// <summary>
/// 倒计时。
/// · 带 rect：直接盖在要录的那块区域上，压暗 25% + 正中深色圆盘和大数字（和 macOS 版一致）；
/// · 不带 rect：旧的小窗样式，用在"延时截图"上，居中偏上飘一个小方块。
/// 归零后会先把自己隐藏，避免被截进画面。
/// </summary>
class CountdownForm : Form
{
    readonly Label label;
    readonly Action onDone;
    readonly Action onCancel;
    readonly Rectangle? region;
    int remaining;
    System.Windows.Forms.Timer timer;
    HotKeyWindow escKeys;

    public CountdownForm(int seconds, Action done, Rectangle? rect = null, Action cancel = null)
    {
        onDone = done;
        onCancel = cancel;
        region = rect;
        remaining = Math.Max(1, seconds);

        FormBorderStyle = FormBorderStyle.None;
        TopMost = true;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;

        if (region != null)
        {
            // 盖住选区：分层窗口，alpha 自己画
            BackColor = Color.Fuchsia;
            Bounds = region.Value;
            DoubleBuffered = false;
            SetStyle(ControlStyles.Selectable, false);
        }
        else
        {
            BackColor = Color.FromArgb(28, 28, 30);
            ClientSize = new Size(150, 110);
            var screen = Screen.FromPoint(Cursor.Position);
            var area = screen.WorkingArea;
            Location = new Point(area.Left + (area.Width - Width) / 2, area.Top + area.Height / 3);

            label = new Label
            {
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleCenter,
                ForeColor = Color.White,
                Font = new Font("Segoe UI", 34f, FontStyle.Bold),
                Text = remaining.ToString()
            };
            Controls.Add(label);

            var hint = new Label
            {
                Dock = DockStyle.Bottom,
                Height = 26,
                TextAlign = ContentAlignment.MiddleCenter,
                ForeColor = Color.FromArgb(170, 255, 255, 255),
                Font = new Font("Microsoft YaHei UI", 9f),
                Text = "ESC 取消"
            };
            Controls.Add(hint);
        }

        KeyPreview = true;
        KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) Cancel(); };

        // 盖在录制区域上时窗口不一定拿得到焦点，ESC 用全局热键兜住（和录制控制条同一套）
        if (region != null)
        {
            try
            {
                escKeys = new HotKeyWindow(id => Cancel());
                escKeys.Register(1, 0, Keys.Escape);
            }
            catch (Exception) { }
        }

        timer = new System.Windows.Forms.Timer { Interval = 1000 };
        timer.Tick += (s, e) => Tick();
        timer.Start();
    }

    RenderCache cache;

    protected override bool ShowWithoutActivation => region == null;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            if (region != null)
            {
                cp.ExStyle |= 0x00080000;   // WS_EX_LAYERED
                cp.ExStyle |= 0x00000080;   // WS_EX_TOOLWINDOW
            }
            return cp;
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Render();
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        if (region != null) { Render(); Activate(); }
        else { Activate(); Focus(); }
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        if (region == null) base.OnPaintBackground(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (region == null) base.OnPaint(e);
    }

    void Tick()
    {
        remaining--;
        if (remaining > 0)
        {
            if (region != null) Render();
            else if (label != null) label.Text = remaining.ToString();
            return;
        }
        timer.Stop();
        Hide();
        // 等窗口真的从屏幕上消失，再开始录/截
        var t = new System.Windows.Forms.Timer { Interval = 160 };
        t.Tick += (s, e) =>
        {
            t.Stop();
            t.Dispose();
            Close();
            try { onDone?.Invoke(); }
            catch (Exception ex) { CrashLog.Report("倒计时结束", ex, true); }
        };
        t.Start();
    }

    void Cancel()
    {
        try { timer?.Stop(); } catch (Exception) { }
        try { Close(); } catch (Exception) { }
        try { onCancel?.Invoke(); } catch (Exception) { }
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        base.OnFormClosed(e);
        try { escKeys?.ReleaseHandle(); } catch (Exception) { }
        cache?.Dispose();
        cache = null;
    }

    // ---------- 盖在选区上的遮罩 ----------

    void Render()
    {
        if (region == null || !IsHandleCreated) return;
        int w = Width, h = Height;
        if (w <= 0 || h <= 0) return;

        var key = w + "x" + h + "x" + remaining;
        if (cache != null && cache.Key == key && cache.Surface != null)
        {
            Native.UpdateLayered(Handle, cache.Surface, Location);
            return;
        }

        try
        {
            var bmp = new Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
                g.Clear(Color.Transparent);

                // 选区整体压暗 25%（和 mac 的 NSColor.black.withAlphaComponent(0.25) 对齐）
                using (var dim = new SolidBrush(Color.FromArgb(64, 0, 0, 0)))
                    g.FillRectangle(dim, 0, 0, w, h);

                int d = Math.Min(104, Math.Max(56, Math.Min(w, h) / 2));
                var circle = new Rectangle(w / 2 - d / 2, h / 2 - d / 2 - (int)(d * 0.06), d, d);

                using (var fill = new SolidBrush(Color.FromArgb(210, 26, 28, 33)))
                    g.FillEllipse(fill, circle);
                using (var ring = new Pen(Color.FromArgb(40, 255, 255, 255), 1f))
                    g.DrawEllipse(ring, circle);

                using (var numFont = new Font("Segoe UI", Math.Max(20f, d * 0.52f), FontStyle.Bold, GraphicsUnit.Pixel))
                using (var numBrush = new SolidBrush(Color.White))
                using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                    g.DrawString(remaining.ToString(), numFont, numBrush, circle, sf);

                var tip = "开始录制倒计时 · Esc 取消";
                using (var tipFont = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Regular, GraphicsUnit.Point))
                {
                    var size = g.MeasureString(tip, tipFont);
                    int cw = (int)size.Width + 20, ch = 24;
                    var chip = new Rectangle(circle.X + circle.Width / 2 - cw / 2, circle.Bottom + 10, cw, ch);
                    if (chip.Right > w - 6) chip.X = w - 6 - cw;
                    if (chip.X < 6) chip.X = 6;

                    using (var chipPath = Round(chip, 7))
                    using (var chipFill = new SolidBrush(Color.FromArgb(184, 26, 28, 33)))
                        g.FillPath(chipFill, chipPath);
                    using (var tipBrush = new SolidBrush(Color.FromArgb(235, 255, 255, 255)))
                    using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                        g.DrawString(tip, tipFont, tipBrush, chip, sf);
                }
            }

            cache?.Dispose();
            cache = new RenderCache { Key = key, Surface = bmp };
            Native.UpdateLayered(Handle, bmp, Location);
        }
        catch (Exception) { }
    }

    class RenderCache : IDisposable
    {
        public string Key;
        public Bitmap Surface;
        public void Dispose()
        {
            try { Surface?.Dispose(); } catch (Exception) { }
            Surface = null;
        }
    }

    static GraphicsPath Round(Rectangle r, int radius)
    {
        var p = new GraphicsPath();
        int d = radius * 2;
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }
}