using System.Collections.Specialized;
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
        // 框画在选区外侧 2px：录制只拷贝选区内部，所以这圈线不会被录进视频
        Bounds = new Rectangle(screenRect.X - 2, screenRect.Y - 2,
                               screenRect.Width + 4, screenRect.Height + 4);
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
        // 和 mac 的 RecordingFrameView 同一个紫：srgb 0.64/0.45/0.98，1.5px
        using var pen = new Pen(Color.FromArgb(242, 163, 115, 250), 1.5f);
        e.Graphics.DrawRectangle(pen, 0.75f, 0.75f, Width - 2.5f, Height - 2.5f);
    }
}

/// <summary>录制控制条：红点 + 时长 + 暂停/继续 + 停止</summary>
class RecordingForm : Form
{
    readonly RecordingSession session;
    readonly RecordBorderForm border;
    readonly Label time;
    readonly Button pauseBtn;
    readonly System.Windows.Forms.Timer tick = new System.Windows.Forms.Timer { Interval = 200 };
    readonly HotKeyWindow escKeys;

    public static Action<string> Recorder_Toast;
    /// <summary>托盘气泡文字（外面接 NotifyIcon.Text）</summary>
    public static Action<string> StatusSink;

    public RecordingForm(RecordingSession session)
    {
        this.session = session;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        BackColor = Color.FromArgb(30, 31, 35);
        DoubleBuffered = true;
        Size = new Size(344, 46);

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
            Bounds = new Rectangle(34, 0, 72, 46)
        };
        Controls.Add(time);

        pauseBtn = new Button
        {
            Text = "暂停",
            FlatStyle = FlatStyle.Flat,
            ForeColor = Color.FromArgb(235, 235, 238),
            BackColor = Color.FromArgb(62, 64, 70),
            Font = new Font("Microsoft YaHei UI", 9f, FontStyle.Bold),
            Bounds = new Rectangle(112, 9, 76, 28),
            Cursor = Cursors.Hand
        };
        pauseBtn.FlatAppearance.BorderSize = 0;
        pauseBtn.Click += (s, e) =>
        {
            session.TogglePause();
            pauseBtn.Text = session.Paused ? "继续" : "暂停";
            pauseBtn.BackColor = session.Paused ? Color.FromArgb(255, 190, 60) : Color.FromArgb(62, 64, 70);
            Invalidate();
        };
        Controls.Add(pauseBtn);

        var stop = new Button
        {
            Text = "停止",
            FlatStyle = FlatStyle.Flat,
            ForeColor = Color.White,
            BackColor = Color.FromArgb(255, 69, 58),
            Font = new Font("Microsoft YaHei UI", 9f, FontStyle.Bold),
            Bounds = new Rectangle(196, 9, 68, 28),
            Cursor = Cursors.Hand
        };
        stop.FlatAppearance.BorderSize = 0;
        stop.Click += (s, e) => Recorder.Stop();
        Controls.Add(stop);

        var escHint = new Label
        {
            Text = "ESC 停止",
            ForeColor = Color.FromArgb(170, 172, 180),
            Font = new Font("Microsoft YaHei UI", 8f),
            AutoSize = false,
            TextAlign = ContentAlignment.MiddleLeft,
            Bounds = new Rectangle(270, 0, 70, 46)
        };
        Controls.Add(escHint);

        border = new RecordBorderForm(r);
        border.Show();

        // 录制期间抢一下 ESC：不用点窗口也能停
        try
        {
            escKeys = new HotKeyWindow(id => { if (Recorder.IsRecording) Recorder.Stop(); });
            escKeys.Register(1, 0, Keys.Escape);
        }
        catch (Exception) { }

        SetStatus("SnipSpot · 录制中 00:00（ESC 停止）");

        session.TimeChanged += OnTime;
        session.Finished += OnFinished;
        session.Failed += OnFailed;

        tick.Tick += (s, e) => Invalidate();
        tick.Start();
    }

    protected override bool ShowWithoutActivation => true;

    static string Fmt(TimeSpan t) => t.TotalHours >= 1
        ? ((int)t.TotalHours) + ":" + t.ToString("mm\\:ss")
        : t.ToString("mm\\:ss");

    void OnTime(TimeSpan t)
    {
        if (IsDisposed) return;
        try
        {
            BeginInvoke(new Action(() =>
            {
                if (IsDisposed) return;
                time.Text = Fmt(t);
                SetStatus("SnipSpot · 录制中 " + Fmt(t) + "（ESC 停止）");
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
                var thumb = session.Thumbnail;
                var duration = session.Duration;
                var bytes = session.FileBytes;
                Close();
                new RecordResultForm(path, thumb, duration, bytes, session.HasAudio, session.Format).Show();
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
                // 拆成"结论 / 细节"两段：message 里可能带 · MP4：… · AVI：… 两行
                string head = "录制没能启动。";
                string detail = message ?? "";
                int cut = detail.IndexOf("：", StringComparison.Ordinal);
                if (detail.StartsWith("两种编码", StringComparison.Ordinal) || detail.Contains("0x8007"))
                    head = "这台机器上的视频编码器没能启动 —— 下面是两个编码器各自的原因。";
                else if (detail.Length > 0 && cut > 0 && cut < 24)
                    head = detail.Substring(0, cut) + "。";
                RecordFailForm.Show(head, detail);
            }));
        }
        catch (Exception) { }
    }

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

        // 红点：暂停时变灰
        using var dot = new SolidBrush(session.Paused ? Color.FromArgb(150, 152, 160) : Color.FromArgb(255, 69, 58));
        g.FillEllipse(dot, 14, Height / 2 - 5, 10, 10);
    }

    static void SetStatus(string msg)
    {
        try { StatusSink?.Invoke(msg); } catch (Exception) { }
    }

    internal static GraphicsPath Round(RectangleF r, float radius)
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
        try { escKeys?.Unregister(1); } catch (Exception) { }
        SetStatus("SnipSpot（F1 截屏 · F3 贴图）");
        try { border.Close(); } catch (Exception) { }
        session.TimeChanged -= OnTime;
        session.Finished -= OnFinished;
        session.Failed -= OnFailed;
        if (Recorder.IsRecording) Recorder.Stop();
    }
}

/// <summary>录完的小窗：预览 + 拷贝视频（可直接粘到微信）+ 定位文件 + 删除</summary>
class RecordResultForm : Form
{
    readonly string path;

    public RecordResultForm(string path, Bitmap thumb, TimeSpan duration, long bytes, bool hasAudio, string format = "H.264 MP4")
    {
        this.path = path;
        Text = "录制完成";
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Color.FromArgb(30, 31, 35);
        ClientSize = new Size(524, 302);
        TopMost = true;

        var preview = new PictureBox
        {
            Bounds = new Rectangle(16, 16, 492, 180),
            SizeMode = PictureBoxSizeMode.Zoom,
            BackColor = Color.FromArgb(18, 19, 22),
            Image = thumb != null ? new Bitmap(thumb) : null
        };
        Controls.Add(preview);

        var name = new Label
        {
            Text = Path.GetFileName(path),
            ForeColor = Color.FromArgb(235, 235, 238),
            Font = new Font("Microsoft YaHei UI", 9.5f),
            Bounds = new Rectangle(16, 204, 492, 22)
        };
        Controls.Add(name);

        var info = new Label
        {
            Text = "时长 " + (duration.TotalHours >= 1 ? ((int)duration.TotalHours) + ":" + duration.ToString("mm\\:ss") : duration.ToString("mm\\:ss"))
                 + "    ·    " + (bytes / 1024.0 / 1024.0).ToString("0.0") + " MB    ·    " + format
                 + (hasAudio ? (format.Contains("AVI") ? " + PCM 声音" : " + AAC 声音") : "（静音）"),
            ForeColor = Color.FromArgb(150, 152, 160),
            Font = new Font("Microsoft YaHei UI", 9f),
            Bounds = new Rectangle(16, 228, 492, 20)
        };
        Controls.Add(info);

        int bx = 16;
        // MJPEG AVI 是降级产物：视频编辑器靠 Media Foundation 解码，那台机器本来就是 MF 不全，
        // 所以不提供「编辑视频」，改成直接用系统播放器打开
        if (path.EndsWith(".avi", StringComparison.OrdinalIgnoreCase))
        {
            bx = AddButton("播放", bx, Color.FromArgb(88, 86, 214), () =>
            {
                try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true }); }
                catch (Exception ex) { MessageBox.Show("打不开播放器：" + ex.Message); }
            });
        }
        else
        {
            bx = AddButton("编辑视频", bx, Color.FromArgb(88, 86, 214), () =>
            {
                try { new VideoEditorForm(path, duration).Show(); }
                catch (Exception ex) { MessageBox.Show("打不开编辑器：" + ex.Message); }
            });
        }
        bx = AddButton("拷贝视频", bx, Color.FromArgb(10, 132, 255), () =>
        {
            try
            {
                var files = new StringCollection { path };
                Clipboard.SetFileDropList(files);
                RecordingForm.Recorder_Toast?.Invoke("视频已拷贝，去微信里 Ctrl+V 就能发");
            }
            catch (Exception ex) { MessageBox.Show("拷贝失败：" + ex.Message); }
        });
        bx = AddButton("显示文件", bx, Color.FromArgb(62, 64, 70), () =>
        {
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", "/select,\"" + path + "\"") { UseShellExecute = true }); }
            catch (Exception) { }
        });
        bx = AddButton("删除", bx, Color.FromArgb(62, 64, 70), () =>
        {
            try { File.Delete(path); } catch (Exception) { }
            Close();
        });
        AddButton("关闭", bx, Color.FromArgb(62, 64, 70), Close);

        AcceptButton = null;
        KeyPreview = true;
        KeyDown += (s, e) =>
        {
            if (e.KeyCode == Keys.Escape) Close();
            if (e.Control && e.KeyCode == Keys.C) Clipboard.SetFileDropList(new StringCollection { path });
        };
    }

    int AddButton(string text, int x, Color back, Action onClick)
    {
        var b = new Button
        {
            Text = text,
            FlatStyle = FlatStyle.Flat,
            ForeColor = Color.White,
            BackColor = back,
            Font = new Font("Microsoft YaHei UI", 9f, FontStyle.Bold),
            Bounds = new Rectangle(x, 258, 92, 30),
            Cursor = Cursors.Hand
        };
        b.FlatAppearance.BorderSize = 0;
        b.Click += (s, e) => onClick();
        Controls.Add(b);
        return x + 98;
    }
}