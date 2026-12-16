using System.Drawing.Drawing2D;

namespace SnipSpot;

/// <summary>
/// 一条会自己消失的文字提示（对齐 macOS 版 Toast）：深色圆角小条，贴在指定位置，几秒后淡出。
/// 目前用于「第一次贴图」的用法提示。
/// </summary>
class TipChip : Form
{
    static TipChip one;
    static readonly System.Windows.Forms.Timer life = new System.Windows.Forms.Timer { Interval = 4000 };
    static readonly System.Windows.Forms.Timer fade = new System.Windows.Forms.Timer { Interval = 25 };

    string text = "";
    int padX = 12;

    TipChip()
    {
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        TopMost = true;
        BackColor = Color.FromArgb(26, 28, 33);
        DoubleBuffered = true;
        AutoScaleMode = AutoScaleMode.None;
        SetStyle(ControlStyles.Selectable, false);
        Height = 28;
        Enabled = false;   // 只是提示，不该抢焦点也不该被点
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= 0x08000000;   // WS_EX_NOACTIVATE
            cp.ExStyle |= 0x00000080;   // WS_EX_TOOLWINDOW：不占 Alt+Tab
            return cp;
        }
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        e.Graphics.Clear(Color.FromArgb(26, 28, 33));
        using var edge = new Pen(Color.FromArgb(31, 255, 255, 255), 1f);
        using var path = Round(new Rectangle(0, 0, Width - 1, Height - 1), 8);
        e.Graphics.DrawPath(edge, path);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        TextRenderer.DrawText(e.Graphics, text, Font, ClientRectangle, Color.White,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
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

    /// <param name="anchor">贴在谁的旁边（屏幕矩形）；默认挂在它下方，下面没地方就挂上方</param>
    public static void Show(string message, Rectangle anchor, int durationMs = 4000)
    {
        try
        {
            one ??= new TipChip();
            var w = one;
            w.text = message ?? "";
            w.Font = new Font("Microsoft YaHei UI", 9f, FontStyle.Regular, GraphicsUnit.Point);

            var size = TextRenderer.MeasureText(w.text, w.Font, new Size(int.MaxValue, 28),
                TextFormatFlags.NoPadding);
            int pw = size.Width + w.padX * 2;

            var sc = Screen.FromRectangle(anchor) ?? Screen.PrimaryScreen;
            var wa = sc.WorkingArea;

            int px = anchor.X + anchor.Width / 2 - pw / 2;
            int py = anchor.Bottom + 12;
            if (py + 28 > wa.Bottom - 8) py = anchor.Y - 28 - 12;   // 下面没空间就放上面
            px = Math.Max(wa.Left + 6, Math.Min(px, wa.Right - pw - 6));
            py = Math.Max(wa.Top + 6, Math.Min(py, wa.Bottom - 28 - 6));

            w.Bounds = new Rectangle(px, py, pw, 28);
            w.Opacity = 1;
            w.Visible = true;
            if (!w.IsHandleCreated) w.Show();

            fade.Stop();
            life.Stop();
            life.Interval = Math.Max(800, durationMs);
            life.Start();
        }
        catch (Exception) { }
    }

    public static void HideNow()
    {
        try
        {
            life.Stop();
            fade.Stop();
            if (one != null && !one.IsDisposed) one.Visible = false;
        }
        catch (Exception) { }
    }

    public static void Install()
    {
        life.Tick += (s, e) =>
        {
            life.Stop();
            fade.Start();
        };
        fade.Tick += (s, e) =>
        {
            var w = one;
            if (w == null || w.IsDisposed) { fade.Stop(); return; }
            double next = w.Opacity - 0.08;
            if (next <= 0.02)
            {
                fade.Stop();
                w.Visible = false;
                w.Opacity = 1;
                return;
            }
            w.Opacity = next;
        };
    }
}