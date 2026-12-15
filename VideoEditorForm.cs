using System.Diagnostics;
using System.Drawing;
using System.Threading;

namespace SnipSpot;

/// <summary>录完之后的视频编辑窗：预览 + 文字图层 + 掐头去尾 / 倍速 / 导出 MP4·GIF</summary>
sealed class VideoEditorForm : Form
{
    readonly string path;
    readonly double duration;
    readonly NumericUpDown startBox, endBox;
    readonly ComboBox speedBox;
    readonly ProgressBar bar;
    readonly Label status, timeLbl;
    readonly Button mp4Btn, gifBtn, closeBtn;
    readonly PictureBox preview;
    readonly TrackBar playhead;
    readonly ListBox layerList, zoomList, maskList, freezeList;
    readonly List<VideoTextLayer> layers = new List<VideoTextLayer>();
    readonly List<VideoZoomLayer> zooms = new List<VideoZoomLayer>();
    readonly List<VideoMaskLayer> masks = new List<VideoMaskLayer>();
    readonly List<VideoFreezeLayer> freezes = new List<VideoFreezeLayer>();
    readonly System.Windows.Forms.Timer previewTimer;
    int previewGeneration;
    Bitmap previewBmp;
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
        ClientSize = new Size(820, 630);
        KeyPreview = true;
        TopMost = true;

        var head = new Label
        {
            Text = "原片 " + Fmt(this.duration) + "   ·   " + Path.GetFileName(path),
            ForeColor = Color.FromArgb(235, 235, 238),
            Font = new Font("Microsoft YaHei UI", 10f, FontStyle.Bold),
            Bounds = new Rectangle(20, 12, 780, 24)
        };
        Controls.Add(head);

        // ---- 左：预览 ----
        preview = new PictureBox
        {
            Bounds = new Rectangle(20, 42, 480, 270),
            BackColor = Color.Black,
            BorderStyle = BorderStyle.FixedSingle,
            SizeMode = PictureBoxSizeMode.Zoom
        };
        Controls.Add(preview);

        playhead = new TrackBar
        {
            Bounds = new Rectangle(18, 314, 484, 34),
            Minimum = 0,
            Maximum = Math.Max(1, (int)Math.Round(this.duration * 100)),
            TickStyle = TickStyle.None
        };
        playhead.Scroll += (s, e) => { UpdateTimeLabel(); SchedulePreview(); };
        Controls.Add(playhead);

        timeLbl = new Label
        {
            Text = "0.0s",
            ForeColor = Color.FromArgb(150, 152, 160),
            Font = new Font("Microsoft YaHei UI", 8.5f),
            Bounds = new Rectangle(20, 348, 480, 18)
        };
        Controls.Add(timeLbl);

        // ---- 右：文字图层 ----
        Controls.Add(new Label
        {
            Text = "文字图层（导出时烧进画面）",
            ForeColor = Color.FromArgb(180, 182, 190),
            Font = new Font("Microsoft YaHei UI", 9f, FontStyle.Bold),
            Bounds = new Rectangle(516, 42, 280, 20)
        });

        layerList = new ListBox
        {
            Bounds = new Rectangle(516, 62, 284, 72),
            Font = new Font("Microsoft YaHei UI", 9f),
            BackColor = Color.FromArgb(44, 46, 52),
            ForeColor = Color.FromArgb(235, 235, 238),
            BorderStyle = BorderStyle.None,
            IntegralHeight = false
        };
        layerList.SelectedIndexChanged += (s, e) => SchedulePreview();
        layerList.DoubleClick += (s, e) => EditLayer();
        Controls.Add(layerList);

        AddSmallButton("＋ 加文字", 516, 138, 92, AddLayer);
        AddSmallButton("编辑", 612, 138, 92, EditLayer);
        AddSmallButton("删除", 708, 138, 92, DeleteLayer);

        Controls.Add(new Label
        {
            Text = "镜头放大（punch-in）",
            ForeColor = Color.FromArgb(180, 182, 190),
            Font = new Font("Microsoft YaHei UI", 9f, FontStyle.Bold),
            Bounds = new Rectangle(516, 172, 280, 20)
        });

        zoomList = new ListBox
        {
            Bounds = new Rectangle(516, 192, 284, 72),
            Font = new Font("Microsoft YaHei UI", 9f),
            BackColor = Color.FromArgb(44, 46, 52),
            ForeColor = Color.FromArgb(235, 235, 238),
            BorderStyle = BorderStyle.None,
            IntegralHeight = false
        };
        zoomList.SelectedIndexChanged += (s, e) => SchedulePreview();
        zoomList.DoubleClick += (s, e) => EditZoom();
        Controls.Add(zoomList);

        AddSmallButton("＋ 加放大", 516, 268, 92, AddZoom);
        AddSmallButton("编辑", 612, 268, 92, EditZoom);
        AddSmallButton("删除", 708, 268, 92, DeleteZoom);

        // ---- 遮挡 ----
        Controls.Add(new Label
        {
            Text = "遮挡（隐私打码）",
            ForeColor = Color.FromArgb(180, 182, 190),
            Font = new Font("Microsoft YaHei UI", 9f, FontStyle.Bold),
            Bounds = new Rectangle(516, 302, 280, 20)
        });

        maskList = new ListBox
        {
            Bounds = new Rectangle(516, 322, 284, 72),
            Font = new Font("Microsoft YaHei UI", 9f),
            BackColor = Color.FromArgb(44, 46, 52),
            ForeColor = Color.FromArgb(235, 235, 238),
            BorderStyle = BorderStyle.None,
            IntegralHeight = false
        };
        maskList.SelectedIndexChanged += (s, e) => SchedulePreview();
        maskList.DoubleClick += (s, e) => EditMask();
        Controls.Add(maskList);

        AddSmallButton("＋ 加遮挡", 516, 398, 92, AddMask);
        AddSmallButton("编辑", 612, 398, 92, EditMask);
        AddSmallButton("删除", 708, 398, 92, DeleteMask);

        // ---- 定格（拉长时间轴，只在导出时生效）----
        Controls.Add(new Label
        {
            Text = "定格（画面停住几秒，导出时生效）",
            ForeColor = Color.FromArgb(180, 182, 190),
            Font = new Font("Microsoft YaHei UI", 9f, FontStyle.Bold),
            Bounds = new Rectangle(516, 432, 280, 20)
        });

        freezeList = new ListBox
        {
            Bounds = new Rectangle(516, 452, 284, 72),
            Font = new Font("Microsoft YaHei UI", 9f),
            BackColor = Color.FromArgb(44, 46, 52),
            ForeColor = Color.FromArgb(235, 235, 238),
            BorderStyle = BorderStyle.None,
            IntegralHeight = false
        };
        freezeList.SelectedIndexChanged += (s, e) => UpdateInfo();
        freezeList.DoubleClick += (s, e) => EditFreeze();
        Controls.Add(freezeList);

        AddSmallButton("＋ 加定格", 516, 528, 92, AddFreeze);
        AddSmallButton("编辑", 612, 528, 92, EditFreeze);
        AddSmallButton("删除", 708, 528, 92, DeleteFreeze);

        // ---- 下：区间 / 倍速 / 进度 ----
        Controls.Add(MakeLabel("起点", 20, 372));
        startBox = MakeNum(this.duration, 0, 80, 372);
        startBox.ValueChanged += (s, e) =>
        {
            if (startBox.Value > endBox.Value - 0.2m) endBox.Value = Math.Min((decimal)this.duration, startBox.Value + 0.2m);
            UpdateInfo();
        };
        Controls.Add(startBox);

        Controls.Add(MakeLabel("终点", 210, 372));
        endBox = MakeNum(this.duration, (decimal)this.duration, 270, 372);
        endBox.ValueChanged += (s, e) =>
        {
            if (endBox.Value < startBox.Value + 0.2m) startBox.Value = Math.Max(0, endBox.Value - 0.2m);
            UpdateInfo();
        };
        Controls.Add(endBox);

        Controls.Add(MakeLabel("倍速", 400, 372));
        speedBox = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Bounds = new Rectangle(460, 370, 100, 28),
            Font = new Font("Microsoft YaHei UI", 9f),
            BackColor = Color.FromArgb(48, 50, 56),
            ForeColor = Color.FromArgb(235, 235, 238)
        };
        speedBox.Items.AddRange(new object[] { "0.5×", "1×", "1.5×", "2×" });
        speedBox.SelectedIndex = 1;
        speedBox.SelectedIndexChanged += (s, e) => UpdateInfo();
        Controls.Add(speedBox);

        status = new Label
        {
            Text = "",
            ForeColor = Color.FromArgb(150, 152, 160),
            Font = new Font("Microsoft YaHei UI", 9f),
            Bounds = new Rectangle(20, 566, 780, 20)
        };
        Controls.Add(status);

        bar = new ProgressBar { Bounds = new Rectangle(20, 590, 780, 10), Minimum = 0, Maximum = 100 };
        Controls.Add(bar);

        mp4Btn = MakeButton("导出 MP4", 20, Color.FromArgb(10, 132, 255), 110, ExportMp4);
        gifBtn = MakeButton("导出 GIF", 140, Color.FromArgb(62, 64, 70), 110, ExportGif);
        closeBtn = MakeButton("关闭", 696, Color.FromArgb(62, 64, 70), 104, () => { });
        closeBtn.Click += (s, e) =>
        {
            if (busy) { cancelling = true; status.Text = "正在取消…"; return; }
            Close();
        };

        previewTimer = new System.Windows.Forms.Timer { Interval = 120 };
        previewTimer.Tick += (s, e) => { previewTimer.Stop(); RenderPreview(); };

        UpdateInfo();
        UpdateTimeLabel();
        SchedulePreview();

        FormClosing += (s, e) =>
        {
            if (busy) { cancelling = true; e.Cancel = true; status.Text = "正在收尾…"; return; }
            previewTimer.Stop();
            previewBmp?.Dispose();
            previewBmp = null;
        };
    }

    // ---------- 小控件 ----------

    void AddSmallButton(string text, int x, int y, int w, Action onClick)
    {
        var b = new Button
        {
            Text = text,
            FlatStyle = FlatStyle.Flat,
            ForeColor = Color.FromArgb(235, 235, 238),
            BackColor = Color.FromArgb(52, 54, 60),
            Font = new Font("Microsoft YaHei UI", 9f),
            Bounds = new Rectangle(x, y, w, 28),
            Cursor = Cursors.Hand
        };
        b.FlatAppearance.BorderSize = 0;
        b.Click += (s, e) => onClick();
        Controls.Add(b);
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

    NumericUpDown MakeNum(double max, decimal value, int x, int y)
    {
        return new NumericUpDown
        {
            Bounds = new Rectangle(x, y, 96, 28),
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
            Bounds = new Rectangle(x, 612, w, 32),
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

    double CurrentTime => playhead.Value / 100.0;

    // ---------- 预览 ----------

    void UpdateTimeLabel()
    {
        if (timeLbl != null) timeLbl.Text = CurrentTime.ToString("0.0") + "s / " + duration.ToString("0.0") + "s";
    }

    void SchedulePreview()
    {
        if (previewTimer == null) return;
        previewTimer.Stop();
        previewTimer.Start();
    }

    void RenderPreview()
    {
        int gen = ++previewGeneration;
        double t = CurrentTime;
        var snapshot = new List<VideoTextLayer>(layers);
        var zoomSnapshot = new List<VideoZoomLayer>(zooms);
        var maskSnapshot = new List<VideoMaskLayer>(masks);

        Task.Run(() =>
        {
            Bitmap bmp = null;
            try
            {
                using var src = new VideoSource(path, videoOnly: true);
                long want = (long)(t * 10_000_000);
                byte[] last = null;
                long lastTs = 0;
                while (src.ReadFrame(out var frame, out var ts))
                {
                    last = frame;
                    lastTs = ts;
                    if (ts >= want) break;
                }
                if (last == null) return;
                using var raw = VideoTextRenderer.ToBitmap(last, src.Width, src.Height);
                bmp = VideoFx.Compose(raw, snapshot, zoomSnapshot, maskSnapshot, lastTs / 10_000_000.0) ?? new Bitmap(raw);
            }
            catch (Exception)
            {
                bmp?.Dispose();
                bmp = null;
            }

            if (bmp == null) return;
            try
            {
                BeginInvoke(new Action(() =>
                {
                    if (gen != previewGeneration) { bmp.Dispose(); return; }
                    previewBmp?.Dispose();
                    previewBmp = bmp;
                    preview.Image = bmp;
                    RefreshLayerHint();
                }));
            }
            catch (Exception) { bmp.Dispose(); }
        });
    }

    void RefreshLayerHint()
    {
        if (status == null || busy) return;
        status.Text = layers.Count == 0 && zooms.Count == 0 && masks.Count == 0 && freezes.Count == 0
            ? "还没有图层；右侧可以加文字 / 水印 / 放大 / 遮挡 / 定格"
            : "文字 " + layers.Count + " · 放大 " + zooms.Count + " · 遮挡 " + masks.Count +
              (freezes.Count > 0 ? " · 定格 " + freezes.Count : "") +
              " · 当前预览 " + CurrentTime.ToString("0.0") + "s";
    }

    // ---------- 图层操作 ----------

    void RebuildLayerList(int select = -1)
    {
        layerList.BeginUpdate();
        layerList.Items.Clear();
        foreach (var l in layers) layerList.Items.Add(l.Describe(duration));
        layerList.EndUpdate();
        if (select >= 0 && select < layerList.Items.Count) layerList.SelectedIndex = select;
        SchedulePreview();
        RefreshLayerHint();
    }

    void AddLayer()
    {
        var layer = new VideoTextLayer
        {
            Text = "文字",
            StartSec = Math.Round(Math.Min(CurrentTime, Math.Max(0, duration - 0.5)), 1),
            EndSec = duration,
            Y = 0.82
        };
        using var dlg = new VideoTextLayerForm(layer, duration);
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        layers.Add(layer);
        RebuildLayerList(layers.Count - 1);
    }

    void EditLayer()
    {
        int i = layerList.SelectedIndex;
        if (i < 0 || i >= layers.Count) return;
        using var dlg = new VideoTextLayerForm(layers[i], duration);
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        RebuildLayerList(i);
    }

    void DeleteLayer()
    {
        int i = layerList.SelectedIndex;
        if (i < 0 || i >= layers.Count) return;
        layers.RemoveAt(i);
        RebuildLayerList(Math.Min(i, layers.Count - 1));
    }

    // ---------- 放大层 ----------

    void RebuildZoomList(int select = -1)
    {
        zoomList.BeginUpdate();
        zoomList.Items.Clear();
        foreach (var z in zooms) zoomList.Items.Add(z.Describe(duration));
        zoomList.EndUpdate();
        if (select >= 0 && select < zoomList.Items.Count) zoomList.SelectedIndex = select;
        SchedulePreview();
        RefreshLayerHint();
    }

    void AddZoom()
    {
        var z = new VideoZoomLayer
        {
            Scale = 2.0,
            StartSec = Math.Round(Math.Min(CurrentTime, Math.Max(0, duration - 0.5)), 1),
            EndSec = Math.Min(duration, Math.Round(Math.Min(CurrentTime, Math.Max(0, duration - 0.5)) + 3, 1))
        };
        using var dlg = new VideoZoomLayerForm(z, duration);
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        zooms.Add(z);
        RebuildZoomList(zooms.Count - 1);
    }

    void EditZoom()
    {
        int i = zoomList.SelectedIndex;
        if (i < 0 || i >= zooms.Count) return;
        using var dlg = new VideoZoomLayerForm(zooms[i], duration);
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        RebuildZoomList(i);
    }

    void DeleteZoom()
    {
        int i = zoomList.SelectedIndex;
        if (i < 0 || i >= zooms.Count) return;
        zooms.RemoveAt(i);
        RebuildZoomList(Math.Min(i, zooms.Count - 1));
    }

    // ---------- 遮挡层 ----------

    void RebuildMaskList(int select = -1)
    {
        maskList.BeginUpdate();
        maskList.Items.Clear();
        foreach (var m in masks) maskList.Items.Add(m.Describe(duration));
        maskList.EndUpdate();
        if (select >= 0 && select < maskList.Items.Count) maskList.SelectedIndex = select;
        SchedulePreview();
        RefreshLayerHint();
    }

    void AddMask()
    {
        var m = new VideoMaskLayer
        {
            StartSec = Math.Round(Math.Min(CurrentTime, Math.Max(0, duration - 0.5)), 1),
            EndSec = duration
        };
        using var dlg = new VideoMaskLayerForm(m, duration);
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        masks.Add(m);
        RebuildMaskList(masks.Count - 1);
    }

    void EditMask()
    {
        int i = maskList.SelectedIndex;
        if (i < 0 || i >= masks.Count) return;
        using var dlg = new VideoMaskLayerForm(masks[i], duration);
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        RebuildMaskList(i);
    }

    void DeleteMask()
    {
        int i = maskList.SelectedIndex;
        if (i < 0 || i >= masks.Count) return;
        masks.RemoveAt(i);
        RebuildMaskList(Math.Min(i, masks.Count - 1));
    }

    // ---------- 定格 ----------

    void RebuildFreezeList(int select = -1)
    {
        freezeList.BeginUpdate();
        freezeList.Items.Clear();
        foreach (var f in freezes) freezeList.Items.Add(f.Describe(duration));
        freezeList.EndUpdate();
        if (select >= 0 && select < freezeList.Items.Count) freezeList.SelectedIndex = select;
        UpdateInfo();
    }

    void AddFreeze()
    {
        var f = new VideoFreezeLayer
        {
            SrcSec = Math.Round(Math.Min(CurrentTime, Math.Max(0, duration - 0.2)), 1),
            Duration = 2.0
        };
        using var dlg = new VideoFreezeLayerForm(f, duration);
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        freezes.Add(f);
        RebuildFreezeList(freezes.Count - 1);
    }

    void EditFreeze()
    {
        int i = freezeList.SelectedIndex;
        if (i < 0 || i >= freezes.Count) return;
        using var dlg = new VideoFreezeLayerForm(freezes[i], duration);
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        RebuildFreezeList(i);
    }

    void DeleteFreeze()
    {
        int i = freezeList.SelectedIndex;
        if (i < 0 || i >= freezes.Count) return;
        freezes.RemoveAt(i);
        RebuildFreezeList(Math.Min(i, freezes.Count - 1));
    }

    // ---------- 导出 ----------

    void UpdateInfo()
    {
        if (startBox == null || endBox == null || status == null) return;
        if (busy) return;
        double a = (double)startBox.Value, b = (double)endBox.Value;
        double len = Math.Max(0, b - a);
        status.Text = "将导出 " + Fmt(len) + " → " + Fmt(len / Speed) +
                      "（" + startBox.Value.ToString("0.0") + "s → " + endBox.Value.ToString("0.0") + "s）" +
                      (Speed != 1.0 ? "，无声音" : "");
    }

    void ExportMp4()
    {
        if (busy) return;
        var dest = Path.Combine(Path.GetDirectoryName(path) ?? "", Path.GetFileNameWithoutExtension(path) + "-剪辑.mp4");
        var ls = new List<VideoTextLayer>(layers);
        var zs = new List<VideoZoomLayer>(zooms);
        var ms = new List<VideoMaskLayer>(masks);
        var fs = new List<VideoFreezeLayer>(freezes);
        Run(async () =>
        {
            await Task.Run(() => VideoExporter.ExportMp4(path, dest, (double)startBox.Value, (double)endBox.Value,
                                                         Speed, 30, p => Report(p, "正在导出 MP4"), () => cancelling, ls, zs, ms, fs));
            if (!cancelling) Done(dest);
        });
    }

    void ExportGif()
    {
        if (busy) return;
        var dest = Path.Combine(Path.GetDirectoryName(path) ?? "", Path.GetFileNameWithoutExtension(path) + ".gif");
        var ls = new List<VideoTextLayer>(layers);
        var zs = new List<VideoZoomLayer>(zooms);
        var ms = new List<VideoMaskLayer>(masks);
        var fs = new List<VideoFreezeLayer>(freezes);
        Run(async () =>
        {
            await Task.Run(() => VideoExporter.ExportGif(path, dest, (double)startBox.Value, (double)endBox.Value,
                                                         Speed, 10, p => Report(p, "正在导出 GIF"), () => cancelling, ls, zs, ms, fs));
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
        layerList.Enabled = zoomList.Enabled = maskList.Enabled = freezeList.Enabled = on;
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