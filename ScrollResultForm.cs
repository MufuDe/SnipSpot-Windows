using System.Drawing.Drawing2D;

namespace SnipSpot;

/// <summary>滚动截屏结果窗：预览长图 + 复制 / 保存 / 贴图</summary>
class ScrollResultForm : Form
{
    public static ScrollResultForm Last;

    readonly Bitmap img;
    readonly Bitmap preview;

    public ScrollResultForm(Bitmap stitched)
    {
        Last = this;
        img = stitched;

        Text = "滚动截屏结果 · " + img.Width + " × " + img.Height;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(900, 700);
        Font = new Font("Microsoft YaHei UI", 9f);
        KeyPreview = true;
        BackColor = DarkUi.WinBg;

        int maxW = 860, maxH = 600;
        double scale = Math.Min((double)maxW / img.Width, (double)maxH / img.Height);
        if (scale > 1) scale = 1;
        var pw = Math.Max(1, (int)(img.Width * scale));
        var ph = Math.Max(1, (int)(img.Height * scale));
        preview = new Bitmap(img, pw, ph);

        var panel = new Panel
        {
            Location = new Point(20, 20),
            Size = new Size(maxW + 20, maxH + 20),
            AutoScroll = true,
            BackColor = DarkUi.FieldBg
        };
        var pic = new PictureBox
        {
            Image = preview,
            Location = new Point(0, 0),
            Size = preview.Size,
            SizeMode = PictureBoxSizeMode.Normal
        };
        panel.Controls.Add(pic);
        // 图比面板高时把滚动条撑起来
        if (ph + 4 > panel.Height) pic.Height = ph;
        Controls.Add(panel);

        int y = 650;
        var btnCopy = MakeButton("复制到剪贴板（Enter）", 20, y, 180, () => DoCopy());
        var btnSave = MakeButton("保存为 PNG…", 210, y, 130, () => DoSave());
        var btnPin = MakeButton("贴到屏幕上", 350, y, 120, () => DoPin());
        var btnClose = MakeButton("关闭", 760, y, 120, () => Close());
        Controls.Add(btnCopy);
        Controls.Add(btnSave);
        Controls.Add(btnPin);
        Controls.Add(btnClose);

        var info = new Label
        {
            Text = img.Width + " × " + img.Height + " px · 已自动存进历史目录",
            Location = new Point(20, 622),
            AutoSize = true,
            ForeColor = Color.DimGray
        };
        Controls.Add(info);

        DarkUi.Apply(this);
        // 长图本身是浅色的，图片区保持深底只为了和窗外框连续
        panel.BackColor = DarkUi.FieldBg;

        KeyDown += (s, e) =>
        {
            if (e.KeyCode == Keys.Enter) DoCopy();
            else if (e.KeyCode == Keys.Escape) Close();
        };
    }

    static Button MakeButton(string text, int x, int y, int w, Action onClick)
    {
        var b = new Button
        {
            Text = text,
            Location = new Point(x, y),
            Size = new Size(w, 32)
        };
        b.Click += (s, e) => onClick();
        return b;
    }

    void DoCopy()
    {
        Native.SetClipboardImage(img);
        Close();
    }

    void DoSave()
    {
        using var dlg = new SaveFileDialog
        {
            Filter = "PNG 图片|*.png|JPEG 图片|*.jpg",
            FileName = "SnipSpot-scroll-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".png",
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures)
        };
        if (dlg.ShowDialog() != DialogResult.OK) return;
        var fmt = dlg.FileName.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase)
            ? System.Drawing.Imaging.ImageFormat.Jpeg
            : System.Drawing.Imaging.ImageFormat.Png;
        img.Save(dlg.FileName, fmt);
        Close();
    }

    void DoPin()
    {
        var work = Screen.FromPoint(Cursor.Position).WorkingArea;
        int x = Math.Max(work.Left, work.Left + (work.Width - Math.Min(img.Width, work.Width)) / 2);
        int y = Math.Max(work.Top, work.Top + (work.Height - Math.Min(img.Height, work.Height)) / 2);
        PinForm.Create((Bitmap)img.Clone(), new Point(x, y));
        Close();
    }

    protected override void OnClosed(EventArgs e)
    {
        if (Last == this) Last = null;
        base.OnClosed(e);
    }
}