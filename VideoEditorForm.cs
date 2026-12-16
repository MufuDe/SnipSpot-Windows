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
    readonly List<VideoDrawLayer> draws = new List<VideoDrawLayer>();
    readonly ListBox drawList;
    readonly SegRow shapeRow, styleRow, headRow;
    readonly SwatchRow drawSwatches;
    readonly ParamBar drawWidth;
    VShape currentShape = VShape.Arrow;
    Color currentColor = Color.FromArgb(255, 59, 48);
    int currentWidthPx = 9;
    bool currentDashed;
    int currentHead;
    int penWidthPx = 9, hlWidthPx = 24;
    VideoDrawLayer ghost;
    bool drawing, movingDraw;
    double dragX, dragY, fromX1, fromY1, fromX2, fromY2;
    int selDraw = -1;
    bool syncingDraw;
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
        ClientSize = new Size(820, 668);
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
        preview.Cursor = Cursors.Cross;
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

        // ---- 左：画标注的工具 ----
        Controls.Add(new Label
        {
            Text = "在预览上拖一下就能画；点中已有标注可以拖着挪位置；改线型/颜色只影响选中的那一笔",
            ForeColor = Color.FromArgb(146, 148, 156),
            Font = new Font("Microsoft YaHei UI", 8.5f),
            Bounds = new Rectangle(20, 366, 480, 20)
        });

        shapeRow = new SegRow
        {
            Items = new[] { "箭头", "矩形", "椭圆", "高亮" },
            Caption = "形状",
            Font = new Font("Microsoft YaHei UI", 9f),
            Bounds = new Rectangle(20, 388, 480, 26),
            SelectedIndex = 0
        };
        shapeRow.SelectionChanged += i =>
        {
            var next = (VShape)i;
            if (next == VShape.Highlight && currentShape != VShape.Highlight) { penWidthPx = currentWidthPx; currentWidthPx = hlWidthPx; }
            else if (next != VShape.Highlight && currentShape == VShape.Highlight) { hlWidthPx = currentWidthPx; currentWidthPx = penWidthPx; }
            currentShape = next;
            headRow.Visible = currentShape == VShape.Arrow;
            drawWidth.SetRange(2, 120, currentWidthPx);
            // 形状只决定「下一笔画什么」，不回头改已经画好的那一笔（和 macOS 一致）
            UpdateDrawHint();
        };
        Controls.Add(shapeRow);

        styleRow = new SegRow
        {
            Items = new[] { "实线", "虚线" },
            Caption = "线型",
            Font = new Font("Microsoft YaHei UI", 9f),
            Bounds = new Rectangle(20, 420, 232, 26),
            SelectedIndex = 0
        };
        styleRow.SelectionChanged += i =>
        {
            currentDashed = i == 1;
            ApplyDrawStyleToSelection();
        };
        Controls.Add(styleRow);

        headRow = new SegRow
        {
            Items = new[] { "右", "左", "双", "无" },
            Caption = "箭头",
            Font = new Font("Microsoft YaHei UI", 9f),
            Bounds = new Rectangle(264, 420, 236, 26),
            SelectedIndex = 0
        };
        headRow.SelectionChanged += i =>
        {
            currentHead = i;
            ApplyDrawStyleToSelection();
        };
        Controls.Add(headRow);

        drawSwatches = new SwatchRow
        {
            Bounds = new Rectangle(20, 452, 480, 24),
            SelectedIndex = SwatchRow.Palette.Length > 0 ? 0 : 0
        };
        drawSwatches.Picked += c =>
        {
            currentColor = c;
            ApplyDrawStyleToSelection();
        };

        currentColor = drawSwatches.SelectedColor;
        Controls.Add(drawSwatches);

        drawWidth = new ParamBar
        {
            Bounds = new Rectangle(20, 482, 480, 34),
            Caption = "线宽",
            Suffix = " px",
            Font = new Font("Microsoft YaHei UI", 9f)
        };
        drawWidth.SetRange(2, 120, currentWidthPx);
        drawWidth.ValueChanged += v =>
        {
            currentWidthPx = v;
            if (currentShape == VShape.Highlight) hlWidthPx = v; else penWidthPx = v;
            ApplyDrawStyleToSelection();
        };
        Controls.Add(drawWidth);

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

        // ---- 画面标注（箭头/矩形/椭圆/高亮）----
        Controls.Add(new Label
        {
            Text = "画面标注（在预览上拖着画）",
            ForeColor = Color.FromArgb(180, 182, 190),
            Font = new Font("Microsoft YaHei UI", 9f, FontStyle.Bold),
            Bounds = new Rectangle(516, 562, 280, 20)
        });

        drawList = new ListBox
        {
            Bounds = new Rectangle(516, 582, 284, 56),
            Font = new Font("Microsoft YaHei UI", 9f),
            BackColor = Color.FromArgb(44, 46, 52),
            ForeColor = Color.FromArgb(235, 235, 238),
            BorderStyle = BorderStyle.None,
            IntegralHeight = false
        };
        drawList.SelectedIndexChanged += (s, e) => SyncFromDrawSelection();
        drawList.DoubleClick += (s, e) => EditDraw();
        Controls.Add(drawList);

        AddSmallButton("编辑", 516, 642, 92, EditDraw);
        AddSmallButton("删除", 612, 642, 92, DeleteDraw);
        AddSmallButton("清空标注", 708, 642, 92, ClearDraws);

        // ---- 下：区间 / 倍速 / 进度 ----
        Controls.Add(MakeLabel("起点", 20, 506));
        startBox = MakeNum(this.duration, 0, 80, 506);
        startBox.ValueChanged += (s, e) =>
        {
            if (startBox.Value > endBox.Value - 0.2m) endBox.Value = Math.Min((decimal)this.duration, startBox.Value + 0.2m);
            UpdateInfo();
        };
        Controls.Add(startBox);

        Controls.Add(MakeLabel("终点", 210, 506));
        endBox = MakeNum(this.duration, (decimal)this.duration, 270, 506);
        endBox.ValueChanged += (s, e) =>
        {
            if (endBox.Value < startBox.Value + 0.2m) startBox.Value = Math.Max(0, endBox.Value - 0.2m);
            UpdateInfo();
        };
        Controls.Add(endBox);

        Controls.Add(MakeLabel("倍速", 400, 506));
        speedBox = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Bounds = new Rectangle(460, 504, 100, 28),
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
            Bounds = new Rectangle(20, 570, 780, 20)
        };
        Controls.Add(status);

        bar = new ProgressBar { Bounds = new Rectangle(20, 596, 780, 10), Minimum = 0, Maximum = 100 };
        Controls.Add(bar);

        mp4Btn = MakeButton("导出 MP4", 20, Color.FromArgb(10, 132, 255), 110, ExportMp4);
        gifBtn = MakeButton("导出 GIF", 140, Color.FromArgb(62, 64, 70), 110, ExportGif);
        closeBtn = MakeButton("关闭", 696, Color.FromArgb(62, 64, 70), 104, () => { });
        closeBtn.Click += (s, e) =>
        {
            if (busy) { cancelling = true; status.Text = "正在取消…"; return; }
            Close();
        };

        preview.MouseDown += PreviewDown;
        preview.MouseMove += PreviewMove;
        preview.MouseUp += PreviewUp;
        preview.Paint += PreviewPaint;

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
            Bounds = new Rectangle(x, 620, w, 32),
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
        var drawSnapshot = new List<VideoDrawLayer>(draws);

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
                bmp = VideoFx.Compose(raw, snapshot, zoomSnapshot, maskSnapshot, drawSnapshot,
                                      lastTs / 10_000_000.0) ?? new Bitmap(raw);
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
                    preview.Invalidate();
                    RefreshLayerHint();
                }));
            }
            catch (Exception) { bmp.Dispose(); }
        });
    }

    void RefreshLayerHint()
    {
        if (status == null || busy) return;
        status.Text = layers.Count == 0 && zooms.Count == 0 && masks.Count == 0 && freezes.Count == 0 && draws.Count == 0
            ? "还没有图层；右侧可以加文字 / 放大 / 遮挡 / 定格，预览上可以直接画箭头和框"
            : "文字 " + layers.Count + " · 放大 " + zooms.Count + " · 遮挡 " + masks.Count +
              (freezes.Count > 0 ? " · 定格 " + freezes.Count : "") +
              (draws.Count > 0 ? " · 标注 " + draws.Count : "") +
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

    // ---------- 画面标注 ----------

    void RebuildDrawList(int select = -1)
    {
        syncingDraw = true;
        drawList.BeginUpdate();
        drawList.Items.Clear();
        foreach (var d in draws) drawList.Items.Add(d.Describe(duration));
        drawList.EndUpdate();
        if (select >= 0 && select < drawList.Items.Count) drawList.SelectedIndex = select;
        else if (draws.Count == 0) drawList.SelectedIndex = -1;
        syncingDraw = false;
        selDraw = drawList.SelectedIndex;
        preview.Invalidate();
        SchedulePreview();
        RefreshLayerHint();
    }

    void UpdateDrawHint()
    {
        string how;
        switch (currentShape)
        {
            case VShape.Rect: how = "拖出一个矩形"; break;
            case VShape.Ellipse: how = "拖出一个椭圆"; break;
            case VShape.Highlight: how = "拖一道高亮"; break;
            default: how = "从尾巴拖到箭头尖"; break;
        }
        status.Text = "当前工具：" + currentShape.Title() + "（" + how + "，" + currentWidthPx + " px，"
                      + (currentDashed ? "虚线" : "实线") + "）";
    }

    void SyncFromDrawSelection()
    {
        if (syncingDraw) return;
        selDraw = drawList.SelectedIndex;
        if (selDraw >= 0 && selDraw < draws.Count)
        {
            var d = draws[selDraw];
            currentShape = d.Shape;
            currentColor = d.Color;
            currentWidthPx = VideoDrawRenderer.PxAt1080(d);
            if (d.Shape == VShape.Highlight) hlWidthPx = currentWidthPx; else penWidthPx = currentWidthPx;
            currentDashed = d.Dashed;
            currentHead = d.Head;
            headRow.Visible = currentShape == VShape.Arrow;
            syncingDraw = true;
            shapeRow.SelectedIndex = (int)currentShape;
            styleRow.SelectedIndex = currentDashed ? 1 : 0;
            headRow.SelectedIndex = currentHead;
            drawSwatches.SelectedIndex = NearestSwatch(d.Color);
            drawWidth.SetRange(2, 120, currentWidthPx);
            syncingDraw = false;
        }
        preview.Invalidate();
    }

    static int NearestSwatch(Color c)
    {
        int best = 0;
        double bd = double.MaxValue;
        for (int i = 0; i < SwatchRow.Palette.Length; i++)
        {
            var p = SwatchRow.Palette[i];
            double d = Math.Pow(p.R - c.R, 2) + Math.Pow(p.G - c.G, 2) + Math.Pow(p.B - c.B, 2);
            if (d < bd) { bd = d; best = i; }
        }
        return best;
    }

    /// <summary>改颜色/线宽：选中了就改选中的那条，没选就只影响下一笔</summary>
    void ApplyDrawStyleToSelection()
    {
        if (syncingDraw) return;
        if (selDraw >= 0 && selDraw < draws.Count)
        {
            var d = draws[selDraw];
            d.Color = currentColor;
            d.Dashed = currentDashed;
            d.Head = currentHead;
            VideoDrawRenderer.SetPxAt1080(d, currentWidthPx);
            RebuildDrawList(selDraw);
        }
        else
        {
            UpdateDrawHint();
        }
        preview.Invalidate();
    }

    void EditDraw()
    {
        int i = drawList.SelectedIndex;
        if (i < 0 || i >= draws.Count) return;
        using var dlg = new VideoShapeLayerForm(draws[i], duration);
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        RebuildDrawList(i);
        SyncFromDrawSelection();
    }

    void DeleteDraw()
    {
        int i = drawList.SelectedIndex;
        if (i < 0 || i >= draws.Count) return;
        draws.RemoveAt(i);
        selDraw = -1;
        RebuildDrawList(Math.Min(i, draws.Count - 1));
    }

    void ClearDraws()
    {
        if (draws.Count == 0) return;
        draws.Clear();
        selDraw = -1;
        RebuildDrawList();
    }

    // ---------- 预览上的坐标换算 ----------

    bool ImageGeometry(out float scale, out float ox, out float oy, out float iw, out float ih)
    {
        scale = 0; ox = oy = iw = ih = 0;
        var img = preview.Image;
        if (img == null || preview.ClientSize.Width < 4 || preview.ClientSize.Height < 4) return false;
        iw = img.Width; ih = img.Height;
        scale = Math.Min(preview.ClientSize.Width / iw, preview.ClientSize.Height / ih);
        ox = (preview.ClientSize.Width - iw * scale) / 2;
        oy = (preview.ClientSize.Height - ih * scale) / 2;
        return scale > 0;
    }

    bool ToNorm(Point pt, out double nx, out double ny)
    {
        nx = ny = 0;
        if (!ImageGeometry(out var sc, out var ox, out var oy, out var iw, out var ih)) return false;
        double rx = (pt.X - ox) / (iw * sc), ry = (pt.Y - oy) / (ih * sc);
        // 点在黑边（letterbox）上不算，免得在画面外拖出奇怪的东西
        if (rx < -0.01 || ry < -0.01 || rx > 1.01 || ry > 1.01) return false;
        nx = Math.Clamp(rx, 0, 1);
        ny = Math.Clamp(ry, 0, 1);
        return true;
    }

    int HitDraw(double nx, double ny)
    {
        for (int i = draws.Count - 1; i >= 0; i--)
        {
            var d = draws[i];
            if (!d.VisibleAt(CurrentTime)) continue;
            if (d.HitTest(nx, ny, d.HotWidthRel + 0.02)) return i;
        }
        return -1;
    }

    void PreviewDown(object s, MouseEventArgs e)
    {
        if (busy || e.Button != MouseButtons.Left) return;
        if (!ToNorm(e.Location, out var nx, out var ny)) return;

        int hit = HitDraw(nx, ny);
        if (hit >= 0)
        {
            // 点中已有的标注：拖它挪位置
            selDraw = hit;
            syncingDraw = true;
            drawList.SelectedIndex = hit;
            syncingDraw = false;
            SyncFromDrawSelection();
            var d = draws[hit];
            movingDraw = true;
            dragX = nx; dragY = ny;
            fromX1 = d.X1; fromY1 = d.Y1; fromX2 = d.X2; fromY2 = d.Y2;
            return;
        }

        drawing = true;
        ghost = new VideoDrawLayer
        {
            Shape = currentShape,
            Color = currentColor,
            X1 = nx, Y1 = ny, X2 = nx, Y2 = ny,
            Dashed = currentDashed,
            Head = currentHead,
            StartSec = Math.Round(Math.Max(0, Math.Min(CurrentTime, Math.Max(0, duration - 0.1))), 1),
            EndSec = duration
        };
        VideoDrawRenderer.SetPxAt1080(ghost, currentWidthPx);
    }

    void PreviewMove(object s, MouseEventArgs e)
    {
        if (!drawing && !movingDraw) return;
        if (!ToNorm(e.Location, out var nx, out var ny)) return;

        if (drawing && ghost != null)
        {
            ghost.X2 = nx;
            ghost.Y2 = ny;
        }
        else if (movingDraw && selDraw >= 0 && selDraw < draws.Count)
        {
            double dx = nx - dragX, dy = ny - dragY;
            var d = draws[selDraw];
            d.X1 = Math.Clamp(fromX1 + dx, 0, 1);
            d.Y1 = Math.Clamp(fromY1 + dy, 0, 1);
            d.X2 = Math.Clamp(fromX2 + dx, 0, 1);
            d.Y2 = Math.Clamp(fromY2 + dy, 0, 1);
        }
        preview.Invalidate();
    }

    void PreviewUp(object s, MouseEventArgs e)
    {
        if (drawing && ghost != null)
        {
            drawing = false;
            bool tiny = Math.Abs(ghost.X2 - ghost.X1) < 0.012 && Math.Abs(ghost.Y2 - ghost.Y1) < 0.012;
            if (!tiny)
            {
                draws.Add(ghost);
                ghost = null;
                RebuildDrawList(draws.Count - 1);
                SyncFromDrawSelection();
            }
            else
            {
                ghost = null;
                preview.Invalidate();
            }
        }
        else if (movingDraw)
        {
            movingDraw = false;
            RebuildDrawList(selDraw);
        }
    }

    void PreviewPaint(object s, PaintEventArgs e)
    {
        if (!ImageGeometry(out var sc, out var ox, out var oy, out var iw, out var ih)) return;
        var g = e.Graphics;
        var state = g.Save();
        g.TranslateTransform(ox, oy);
        var frame = new SizeF(iw * sc, ih * sc);

        if (ghost != null) VideoDrawRenderer.DrawOne(g, frame, ghost);

        if (selDraw >= 0 && selDraw < draws.Count && draws[selDraw].VisibleAt(CurrentTime))
        {
            var d = draws[selDraw];
            var b = d.BoundsNorm(d.HotWidthRel);
            var r = new RectangleF(b.X * frame.Width, b.Y * frame.Height,
                                   b.Width * frame.Width, b.Height * frame.Height);
            using var pen = new Pen(Color.FromArgb(200, 255, 255, 255), 1f) { DashStyle = System.Drawing.Drawing2D.DashStyle.Dash };
            g.DrawRectangle(pen, r.X, r.Y, r.Width, r.Height);
            using var hb = new SolidBrush(Color.FromArgb(10, 132, 255));
            foreach (var p in new[] { new PointF(r.X, r.Y), new PointF(r.Right, r.Y),
                                      new PointF(r.X, r.Bottom), new PointF(r.Right, r.Bottom) })
                g.FillRectangle(hb, p.X - 3, p.Y - 3, 6, 6);
        }

        g.Restore(state);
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
        var ds = new List<VideoDrawLayer>(draws);
        Run(async () =>
        {
            await Task.Run(() => VideoExporter.ExportMp4(path, dest, (double)startBox.Value, (double)endBox.Value,
                                                         Speed, 30, p => Report(p, "正在导出 MP4"), () => cancelling, ls, zs, ms, fs, ds));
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
        var ds = new List<VideoDrawLayer>(draws);
        Run(async () =>
        {
            await Task.Run(() => VideoExporter.ExportGif(path, dest, (double)startBox.Value, (double)endBox.Value,
                                                         Speed, 10, p => Report(p, "正在导出 GIF"), () => cancelling, ls, zs, ms, fs, ds));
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
        drawList.Enabled = on;
        drawWidth.Enabled = on;
        drawSwatches.Enabled = on;
        shapeRow.Enabled = styleRow.Enabled = headRow.Enabled = on;
        preview.Cursor = on ? Cursors.Cross : Cursors.Default;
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