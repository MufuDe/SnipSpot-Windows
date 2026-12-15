using System.Drawing.Drawing2D;

namespace SnipSpot;

/// <summary>录制时的红框（点不到、不进任务栏，只是一圈提示线）</summary>
class RecordBorderForm : Form
{
    public RecordBorderForm(Rectangle screenRect)
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        BackColor = Color.Magenta;
        TransparencyKey = Color.Magenta;
        Bounds = new Rectangle(screenRect.X - 3, screenRect.Y - 3,
                               screenRect.Width + 6, screenRect.Height + 6);
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= 0x20;          // WS_EX_TRANSPARENT：鼠标穿过去
            cp.ExStyle |= 0x80;          // WS_EX_TOOLWINDOW
            cp.ExStyle |= 0x08000000;    // WS_EX_NOACTIVATE
            return cp;
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using var pen = new Pen(Color.FromArgb(255, 69, 58), 2f);
        e.Graphics.DrawRectangle(pen, 1, 1, Width - 3, Height - 3);
    }
}

/// <summary>录制控制条：红点 + 时长 + 停止</summary>
class RecordingForm : Form
{
    readonly RecordingSession session;
    readonly RecordBorderForm border;
    readonly Label time;
    readonly System.Windows.Forms.Timer tick = new System.Windows.Forms.Timer { Interval = 250 };
    DateTime startedAt = DateTime.Now;

    public RecordingForm(RecordingSession session)
    {
        this.session = session;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        BackColor = Color.FromArgb(30, 31, 35);
        DoubleBuffered = true;
        Size = new Size(196, 46);

        var r = session.Rect;
        int x = r.Left + (r.Width - Width) / 2;
        int y = r.Bottom + 10;
        var screen = Screen.FromRectangle(r).WorkingArea;
        if (y + Height > screen.Bottom) y = Math.Max(screen.Top + 4, r.Bottom - Height - 10);
        x = Math.Max(screen.Left + 4, Math.Min(x, screen.Right - Width - 4));
        Location = new Point(x, y);

        time = new Label
        {
            Text = "00:00",
            ForeColor = Color.White,
            Font = new Font("Microsoft YaHei UI", 10.5f, FontStyle.Bold),
            AutoSize = false,
            TextAlign = ContentAlignment.MiddleLeft,
            Bounds = new Rectangle(34, 0, 74, 46)
        };
        Controls.Add(time);

        var stop = new Button
        {
            Text = "停止",
            FlatStyle = FlatStyle.Flat,
            ForeColor = Color.White,
            BackColor = Color.FromArgb(255, 69, 58),
            Font = new Font("Microsoft YaHei UI", 9f, FontStyle.Bold),
            Bounds = new Rectangle(112, 9, 72, 28),
            Cursor = Cursors.Hand
        };
        stop.FlatAppearance.BorderSize = 0;
        stop.Click += (s, e) => Recorder.Stop();
        Controls.Add(stop);

        border = new RecordBorderForm(r);
        border.Show();

        session.TimeChanged += OnTime;
        session.Finished += OnFinished;
        session.Failed += OnFailed;

        tick.Tick += (s, e) =>
        {
            var t = DateTime.Now - startedAt;
            time.Text = t.TotalHours >= 1
                ? ((int)t.TotalHours) + ":" + t.ToString("mm\\:ss")
                : t.ToString("mm\\:ss");
            time.ForeColor = Color.FromArgb(255, 69, 58);
            Invalidate();
        };
        tick.Start();
    }

    protected override bool ShowWithoutActivation => true;

    void OnTime(TimeSpan t)
    {
        if (IsDisposed) return;
        try
        {
            BeginInvoke(new Action(() =>
            {
                if (IsDisposed) return;
                time.Text = t.TotalHours >= 1
                    ? ((int)t.TotalHours) + ":" + t.ToString("mm\\:ss")
                    : t.ToString("mm\\:ss");
            }));
        }
        catch (Exception) { }
    }

    void OnFinished(string path)
    {
        if (IsDisposed) return;
        try
        {
            BeginInvoke(new Action(() =>
            {
                Close();
                Recorder_Toast?.Invoke("录制完成：" + path);
                try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", "/select,\"" + path + "\"") { UseShellExecute = true }); }
                catch (Exception) { }
            }));
        }
        catch (Exception) { }
    }

    void OnFailed(string message)
    {
        if (IsDisposed) return;
        try
        {
            BeginInvoke(new Action(() =>
            {
                Close();
                MessageBox.Show("录制失败：" + message, "SnipSpot 录制", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }));
        }
        catch (Exception) { }
    }

    public static Action<string> Recorder_Toast;

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var path = Round(new RectangleF(0, 0, Width, Height), 10f))
        using (var bg = new SolidBrush(Color.FromArgb(242, 30, 31, 35)))
            g.FillPath(bg, path);
        using (var path = Round(new RectangleF(0.5f, 0.5f, Width - 1, Height - 1), 10f))
        using (var pen = new Pen(Color.FromArgb(38, 255, 255, 255)))
            g.DrawPath(pen, path);

        // 红点
        using (var dot = new SolidBrush(Color.FromArgb(255, 69, 58)))
            g.FillEllipse(dot, 14, Height / 2 - 5, 10, 10);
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

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        base.OnFormClosed(e);
        tick.Stop();
        try { border.Close(); } catch (Exception) { }
        session.TimeChanged -= OnTime;
        session.Finished -= OnFinished;
        session.Failed -= OnFailed;
        if (Recorder.IsRecording) Recorder.Stop();
    }
}