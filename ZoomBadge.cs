using System.Drawing.Drawing2D;

namespace SnipSpot;

/// <summary>
/// 缩放百分比角标（对齐 macOS 版 ZoomBadge）：滚轮缩放时在贴图上沿中间浮出「124%」，1.2 秒后淡出。
/// 全局只有一个窗口，连续滚动时同一块角标只换字，不会一堆窗口闪。
/// </summary>
class ZoomBadge : Form
{
    static ZoomBadge one;
    static readonly System.Windows.Forms.Timer life = new System.Windows.Forms.Timer { Interval = 1200 };
    static readonly System.Windows.Forms.Timer fade = new System.Windows.Forms.Timer { Interval = 25 };

    string text = "100%";
    int textW = 40;

    ZoomBadge()
    {
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        TopMost = true;
        BackColor = Color.FromArgb(26, 28, 33);
        DoubleBuffered = true;
        AutoScaleMode = AutoScaleMode.None;
        SetStyle(ControlStyles.Selectable, false);
        Height = 26;
        // 角标只是提示，不该抢焦点也不该被点
        Enabled = false;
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
        var r = new Rectangle(0, 0, Width - 1, Height - 1);
        using var path = Round(r, 7);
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

    /// <param name="anchor">正在缩放的那张图在屏幕上的矩形；角标贴在它上沿中间</param>
    public static void Show(int percent, Rectangle anchor)
    {
        try
        {
            one ??= new ZoomBadge();
            var w = one;
            w.text = percent + "%";
            w.Font = new Font("Consolas", 9.5f, FontStyle.Bold, GraphicsUnit.Point);
            w.textW = TextRenderer.MeasureText(w.text, w.Font, new Size(int.MaxValue, 26),
                TextFormatFlags.NoPadding).Width;

            int pw = Math.Max(48, w.textW + 22);
            int px = anchor.X + anchor.Width / 2 - pw / 2;
            int py = anchor.Y - 26 - 10;

            var sc = Screen.FromRectangle(anchor) ?? Screen.PrimaryScreen;
            var wa = sc.WorkingArea;
            px = Math.Max(wa.Left + 6, Math.Min(px, wa.Right - pw - 6));
            py = Math.Max(wa.Top + 6, Math.Min(py, wa.Bottom - 26 - 6));
            if (anchor.Y - 26 - 10 < wa.Top + 6) py = Math.Min(wa.Bottom - 26 - 6, anchor.Y + anchor.Height + 10);

            w.Bounds = new Rectangle(px, py, pw, 26);
            w.Opacity = 1;
            w.Visible = true;
            if (!w.IsHandleCreated) w.Show();

            fade.Stop();
            life.Stop();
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