namespace SnipSpot;

/// <summary>延时捕获的倒计时小窗（截屏前它会先消失，避免被截进去）</summary>
class CountdownForm : Form
{
    readonly Label label;
    readonly Action onDone;
    int remaining;
    System.Windows.Forms.Timer timer;

    public CountdownForm(int seconds, Action done)
    {
        onDone = done;
        remaining = Math.Max(1, seconds);

        FormBorderStyle = FormBorderStyle.None;
        TopMost = true;
        ShowInTaskbar = false;
        BackColor = Color.FromArgb(28, 28, 30);
        ClientSize = new Size(150, 110);
        StartPosition = FormStartPosition.Manual;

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

        KeyPreview = true;
        KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) { timer?.Stop(); Close(); } };

        timer = new System.Windows.Forms.Timer { Interval = 1000 };
        timer.Tick += (s, e) => Tick();
        timer.Start();
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        Activate();
        Focus();
    }

    void Tick()
    {
        remaining--;
        if (remaining > 0)
        {
            label.Text = remaining.ToString();
            return;
        }
        timer.Stop();
        Hide();
        // 等窗口真的从屏幕上消失，再开始截屏
        var t = new System.Windows.Forms.Timer { Interval = 160 };
        t.Tick += (s, e) =>
        {
            t.Stop();
            t.Dispose();
            Close();
            onDone();
        };
        t.Start();
    }
}
