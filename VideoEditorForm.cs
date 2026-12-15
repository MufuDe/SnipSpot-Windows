using System.Diagnostics;
using System.Drawing;
using System.Threading;

namespace SnipSpot;

/// <summary>录完之后的视频编辑窗：掐头去尾、倍速、导出 MP4 / GIF</summary>
sealed class VideoEditorForm : Form
{
    readonly string path;
    readonly double duration;
    readonly NumericUpDown startBox, endBox;
    readonly ComboBox speedBox;
    readonly ProgressBar bar;
    readonly Label status;
    readonly Button mp4Btn, gifBtn, closeBtn;
    volatile bool cancelling;
    bool busy;

    public VideoEditorForm(string path, TimeSpan duration)
    {
        this.path = path;
        this.duration = Math.Max(0.2, duration.TotalSeconds);

        Text = "SnipSpot 视频编辑 — " + Path.GetFileName(path);
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Color.FromArgb(30, 31, 35);
        ClientSize = new Size(520, 268);
        KeyPreview = true;
        TopMost = true;

        var head = new Label
        {
            Text = "原片 " + Fmt(this.duration) + "   ·   " + Path.GetFileName(path),
            ForeColor = Color.FromArgb(235, 235, 238),
            Font = new Font("Microsoft YaHei UI", 10f, FontStyle.Bold),
            Bounds = new Rectangle(20, 16, 480, 24)
        };
        Controls.Add(head);

        Controls.Add(MakeLabel("起点", 20, 60));
        startBox = MakeNum(this.duration, 0, 80);
        startBox.ValueChanged += (s, e) => { if (startBox.Value > endBox.Value - 0.2m) endBox.Value = Math.Min((decimal)this.duration, startBox.Value + 0.2m); UpdateInfo(); };
        Controls.Add(startBox);

        Controls.Add(MakeLabel("终点", 270, 60));
        endBox = MakeNum(this.duration, (decimal)this.duration, 330);
        endBox.ValueChanged += (s, e) => { if (endBox.Value < startBox.Value + 0.2m) startBox.Value = Math.Max(0, endBox.Value - 0.2m); UpdateInfo(); };
        Controls.Add(endBox);

        Controls.Add(MakeLabel("倍速", 20, 100));
        speedBox = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Bounds = new Rectangle(80, 98, 110, 28),
            Font = new Font("Microsoft YaHei UI", 9f),
            BackColor = Color.FromArgb(48, 50, 56),
            ForeColor = Color.FromArgb(235, 235, 238)
        };
        speedBox.Items.AddRange(new object[] { "0.5×", "1×", "1.5×", "2×" });
        speedBox.SelectedIndex = 1;
        speedBox.SelectedIndexChanged += (s, e) => UpdateInfo();
        Controls.Add(speedBox);

        var tip = new Label
        {
            Text = "倍速导出不带声音（避免变调、音画对不上）",
            ForeColor = Color.FromArgb(150, 152, 160),
            Font = new Font("Microsoft YaHei UI", 8.5f),
            Bounds = new Rectangle(200, 102, 300, 20)
        };
        Controls.Add(tip);

        status = new Label
        {
            Text = "导出后自动打开所在文件夹",
            ForeColor = Color.FromArgb(150, 152, 160),
            Font = new Font("Microsoft YaHei UI", 9f),
            Bounds = new Rectangle(20, 168, 480, 20)
        };
        Controls.Add(status);

        bar = new ProgressBar { Bounds = new Rectangle(20, 192, 480, 10), Minimum = 0, Maximum = 100 };
        Controls.Add(bar);

        mp4Btn = MakeButton("导出 MP4", 20, Color.FromArgb(10, 132, 255), 108, ExportMp4);
        gifBtn = MakeButton("导出 GIF", 136, Color.FromArgb(62, 64, 70), 108, ExportGif);
        closeBtn = MakeButton("关闭", 396, Color.FromArgb(62, 64, 70), 104, () => { });
        closeBtn.Click += (s, e) =>
        {
            if (busy) { cancelling = true; status.Text = "正在取消…"; return; }
            Close();
        };

        UpdateInfo();
        FormClosing += (s, e) => { if (busy) { cancelling = true; e.Cancel = true; status.Text = "正在收尾…"; } };
    }

    Label MakeLabel(string text, int x, int y)
    {
        return new Label
        {
            Text = text,
            ForeColor = Color.FromArgb(180, 182, 190),
            Font = new Font("Microsoft YaHei UI", 9f),
            Bounds = new Rectangle(x, y + 3, 56, 20)
        };
    }

    NumericUpDown MakeNum(double max, decimal value, int x)
    {
        var n = new NumericUpDown
        {
            Bounds = new Rectangle(x, 57, 96, 28),
            DecimalPlaces = 1,
            Increment = 0.5m,
            Minimum = 0,
            Maximum = (decimal)Math.Max(0.2, max),
            Value = Math.Min(value, (decimal)Math.Max(0.2, max)),
            Font = new Font("Microsoft YaHei UI", 9f),
            BackColor = Color.FromArgb(48, 50, 56),
            ForeColor = Color.FromArgb(235, 235, 238),
            TextAlign = HorizontalAlignment.Center
        };
        return n;
    }

    Button MakeButton(string text, int x, Color back, int w, Action onClick)
    {
        var b = new Button
        {
            Text = text,
            FlatStyle = FlatStyle.Flat,
            ForeColor = Color.White,
            BackColor = back,
            Font = new Font("Microsoft YaHei UI", 9f, FontStyle.Bold),
            Bounds = new Rectangle(x, 218, w, 32),
            Cursor = Cursors.Hand
        };
        b.FlatAppearance.BorderSize = 0;
        b.Click += (s, e) => onClick();
        Controls.Add(b);
        return b;
    }

    string Fmt(double s) => TimeSpan.FromSeconds(s).ToString(s >= 60 ? @"m\:ss\.f" : @"s\.f") + "s";

    double Speed
    {
        get
        {
            switch (speedBox.SelectedIndex)
            {
                case 0: return 0.5;
                case 2: return 1.5;
                case 3: return 2.0;
                default: return 1.0;
            }
        }
    }

    void UpdateInfo()
    {
        if (status == null || startBox == null || endBox == null) return;
        double a = (double)startBox.Value, b = (double)endBox.Value;
        double len = Math.Max(0, b - a);
        status.Text = "将导出 " + Fmt(len) + " → " + Fmt(len / Speed) + "（" + startBox.Value.ToString("0.0") + "s → " + endBox.Value.ToString("0.0") + "s）";
        if (Speed != 1.0 && busy == false) status.Text += "，无声音";
    }

    void ExportMp4()
    {
        if (busy) return;
        var dest = Path.Combine(Path.GetDirectoryName(path) ?? "", Path.GetFileNameWithoutExtension(path) + "-剪辑.mp4");
        Run(async () =>
        {
            await Task.Run(() => VideoExporter.ExportMp4(path, dest, (double)startBox.Value, (double)endBox.Value,
                                                         Speed, 30, p => Report(p, "正在导出 MP4"), () => cancelling));
            if (!cancelling) Done(dest);
        });
    }

    void ExportGif()
    {
        if (busy) return;
        var dest = Path.Combine(Path.GetDirectoryName(path) ?? "", Path.GetFileNameWithoutExtension(path) + ".gif");
        Run(async () =>
        {
            await Task.Run(() => VideoExporter.ExportGif(path, dest, (double)startBox.Value, (double)endBox.Value,
                                                         Speed, 10, p => Report(p, "正在导出 GIF"), () => cancelling));
            if (!cancelling) Done(dest);
        });
    }

    void Run(Func<Task> work)
    {
        busy = true;
        cancelling = false;
        SetEnabled(false);
        bar.Value = 0;
        _ = work().ContinueWith(t =>
        {
            if (t.IsFaulted)
            {
                var msg = t.Exception?.GetBaseException().Message ?? "未知错误";
                BeginInvoke(new Action(() =>
                {
                    status.Text = "导出失败：" + msg;
                    busy = false;
                    SetEnabled(true);
                }));
            }
            else if (cancelling)
            {
                BeginInvoke(new Action(() => { busy = false; SetEnabled(true); status.Text = "已取消"; }));
            }
        });
    }

    void SetEnabled(bool on)
    {
        startBox.Enabled = endBox.Enabled = speedBox.Enabled = on;
        mp4Btn.Enabled = gifBtn.Enabled = on;
        closeBtn.Text = on ? "关闭" : "取消";
    }

    void Report(double p, string prefix)
    {
        if (IsDisposed || !IsHandleCreated) return;
        try
        {
            BeginInvoke(new Action(() =>
            {
                bar.Value = (int)Math.Round(Math.Clamp(p, 0, 1) * 100);
                status.Text = prefix + " " + bar.Value + "%";
            }));
        }
        catch (Exception) { }
    }

    void Done(string dest)
    {
        BeginInvoke(new Action(() =>
        {
            busy = false;
            SetEnabled(true);
            bar.Value = 100;
            status.Text = "已导出：" + Path.GetFileName(dest);
            try { Process.Start(new ProcessStartInfo("explorer.exe", "/select,\"" + dest + "\"") { UseShellExecute = true }); }
            catch (Exception) { }
            if (Config.Hints) RecordingForm.Recorder_Toast?.Invoke("已导出 " + Path.GetFileName(dest));
        }));
    }
}