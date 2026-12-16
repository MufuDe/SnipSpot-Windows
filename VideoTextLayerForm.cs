using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace SnipSpot;

/// <summary>一条文字 / 水印图层的编辑窗：内容、类型、字号、颜色、位置、出现时间</summary>
sealed class VideoTextLayerForm : Form
{
    static readonly Color WinBg = Color.FromArgb(30, 31, 35);
    static readonly Color LabelFg = Color.FromArgb(180, 182, 190);
    static readonly Color TextFg = Color.FromArgb(235, 235, 238);
    static readonly Color FieldBg = Color.FromArgb(48, 50, 56);

    readonly VideoTextLayer layer;
    readonly double total;
    readonly Label cornerLbl;
    readonly ComboBox corner;
    readonly ParamBar size, opacity;

    public VideoTextLayerForm(VideoTextLayer target, double totalSeconds)
    {
        // 拷贝一份编辑，取消时不影响原对象
        layer = new VideoTextLayer
        {
            Kind = target.Kind,
            Corner = target.Corner,
            Opacity = target.Opacity,
            Text = target.Text,
            X = target.X,
            Y = target.Y,
            SizeRel = target.SizeRel,
            Color = target.Color,
            StartSec = target.StartSec,
            EndSec = target.EndSec,
            Shadow = target.Shadow
        };
        total = Math.Max(0.2, totalSeconds);

        Text = layer.Kind == VideoLayerKind.Watermark ? "水印图层" : "文字图层";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(460, 486);
        Font = new Font("Microsoft YaHei UI", 9f);
        BackColor = WinBg;
        ForeColor = TextFg;

        Controls.Add(MakeLabel("文本（可以换行）", 18, 14));
        var text = new TextBox
        {
            Multiline = true,
            Bounds = new Rectangle(18, 36, 424, 86),
            Font = new Font("Microsoft YaHei UI", 10f),
            Text = layer.Text,
            ScrollBars = ScrollBars.Vertical,
            BackColor = FieldBg,
            ForeColor = TextFg,
            BorderStyle = BorderStyle.FixedSingle
        };
        Controls.Add(text);

        Controls.Add(MakeLabel("类型", 18, 134));
        var kind = new ComboBox
        {
            Bounds = new Rectangle(70, 132, 150, 26),
            DropDownStyle = ComboBoxStyle.DropDownList,
            BackColor = FieldBg,
            ForeColor = TextFg,
            FlatStyle = FlatStyle.Flat
        };
        kind.Items.AddRange(new object[] { "普通文字", "水印（贴角落）" });
        kind.SelectedIndex = layer.Kind == VideoLayerKind.Watermark ? 1 : 0;
        Controls.Add(kind);

        // 字号：和截图编辑同一种参数条（2.0% ~ 30.0% 画面高，0.1 步进）
        size = new ParamBar
        {
            Bounds = new Rectangle(18, 166, 424, 34),
            Caption = "字号",
            Suffix = "%",
            Decimals = 1,
            BackColor = WinBg
        };
        size.SetRange(20, 300, (int)Math.Round(Math.Clamp(layer.SizeRel, 0.02, 0.30) * 1000));
        Controls.Add(size);

        Controls.Add(MakeLabel("颜色", 18, 210));
        var color = new ComboBox
        {
            Bounds = new Rectangle(70, 206, 130, 26),
            DropDownStyle = ComboBoxStyle.DropDownList,
            BackColor = FieldBg,
            ForeColor = TextFg,
            FlatStyle = FlatStyle.Flat
        };
        var presets = new[]
        {
            ("白色", Color.White),
            ("黄色", Color.FromArgb(255, 214, 10)),
            ("红色", Color.FromArgb(255, 69, 58)),
            ("绿色", Color.FromArgb(50, 215, 75)),
            ("黑色", Color.Black)
        };
        foreach (var p in presets) color.Items.Add(p.Item1);
        color.SelectedIndex = 0;
        for (int i = 0; i < presets.Length; i++)
            if (presets[i].Item2.ToArgb() == layer.Color.ToArgb()) color.SelectedIndex = i;
        Controls.Add(color);

        cornerLbl = MakeLabel("水印角落", 240, 210);
        Controls.Add(cornerLbl);
        corner = new ComboBox
        {
            Bounds = new Rectangle(316, 206, 106, 26),
            DropDownStyle = ComboBoxStyle.DropDownList,
            BackColor = FieldBg,
            ForeColor = TextFg,
            FlatStyle = FlatStyle.Flat
        };
        corner.Items.AddRange(new object[] { "左上", "右上", "左下", "右下" });
        corner.SelectedIndex = Math.Clamp(layer.Corner, 0, 3);
        Controls.Add(corner);

        // 不透明度：同一根参数条，只对水印有效
        opacity = new ParamBar
        {
            Bounds = new Rectangle(18, 240, 424, 34),
            Caption = "不透明度",
            Suffix = "%",
            BackColor = WinBg
        };
        opacity.SetRange(5, 100, (int)Math.Round(Math.Clamp(layer.Opacity, 0.05, 1) * 100));
        Controls.Add(opacity);

        Controls.Add(MakeLabel("水平位置", 18, 288));
        var px = MakeNum(0, 100, 94, 286, Math.Round(layer.X * 100));
        Controls.Add(px);
        Controls.Add(MakeLabelTiny("%", 158, 290));

        Controls.Add(MakeLabel("垂直", 200, 288));
        var py = MakeNum(0, 100, 248, 286, Math.Round(layer.Y * 100));
        Controls.Add(py);
        Controls.Add(MakeLabelTiny("%（水印忽略）", 314, 290));

        Controls.Add(MakeLabel("出现", 18, 324));
        var start = new NumericUpDown
        {
            Bounds = new Rectangle(70, 322, 76, 26),
            DecimalPlaces = 1,
            Increment = 0.5m,
            Minimum = 0,
            Maximum = (decimal)total,
            Value = (decimal)Math.Min(Math.Round(layer.StartSec, 1), total),
            TextAlign = HorizontalAlignment.Center,
            BackColor = FieldBg,
            ForeColor = TextFg,
            BorderStyle = BorderStyle.FixedSingle
        };
        Controls.Add(start);
        Controls.Add(MakeLabelTiny("秒   到", 154, 326));
        var end = new NumericUpDown
        {
            Bounds = new Rectangle(214, 322, 76, 26),
            DecimalPlaces = 1,
            Increment = 0.5m,
            Minimum = 0,
            Maximum = (decimal)total,
            Value = (decimal)Math.Min(Math.Round(layer.EndSec > total ? total : layer.EndSec, 1), total),
            TextAlign = HorizontalAlignment.Center,
            BackColor = FieldBg,
            ForeColor = TextFg,
            BorderStyle = BorderStyle.FixedSingle
        };
        Controls.Add(end);
        Controls.Add(MakeLabelTiny("秒（到片尾 = 全程）", 296, 326));

        var shadow = new CheckBox
        {
            Text = "文字加阴影（深色画面上更清楚）",
            Location = new Point(18, 354),
            AutoSize = true,
            Checked = layer.Shadow,
            ForeColor = TextFg
        };
        Controls.Add(shadow);

        // 实时预览：字号 / 颜色 / 阴影一改就能看见
        Controls.Add(MakeLabel("预览（按画面高的比例缩）", 18, 380));
        var preview = new TextPreview
        {
            Bounds = new Rectangle(18, 402, 424, 56),
            Text = layer.Text,
            TextColor = layer.Color,
            SizeRel = layer.SizeRel,
            ShadowOn = layer.Shadow,
            OpacityPct = (int)Math.Round(Math.Clamp(layer.Opacity, 0.05, 1) * 100)
        };
        Controls.Add(preview);
        text.TextChanged += (s, e) => preview.Text = text.Text;
        color.SelectedIndexChanged += (s, e) => preview.TextColor = presets[Math.Max(0, color.SelectedIndex)].Item2;
        shadow.CheckedChanged += (s, e) => preview.ShadowOn = shadow.Checked;
        size.ValueChanged += v =>
        {
            preview.SizeRel = v / 1000.0;
            Adjust();   // 字号变大时预览条跟着变高（最多到 120）
        };
        opacity.ValueChanged += v => { preview.OpacityPct = v; };

        var ok = MakeDialogButton("确定", 240, DialogResult.OK);
        var cancel = MakeDialogButton("取消", 336, DialogResult.Cancel);
        ok.Click += (s, e) =>
        {
            if (text.Text.Trim().Length == 0) { DialogResult = DialogResult.None; text.Focus(); return; }
            layer.Kind = kind.SelectedIndex == 1 ? VideoLayerKind.Watermark : VideoLayerKind.Text;
            layer.Text = text.Text;
            layer.SizeRel = size.Value / 1000.0;
            layer.Color = presets[Math.Max(0, color.SelectedIndex)].Item2;
            layer.Corner = corner.SelectedIndex;
            layer.Opacity = opacity.Value / 100.0;
            layer.X = (double)px.Value / 100.0;
            layer.Y = (double)py.Value / 100.0;
            layer.StartSec = (double)start.Value;
            layer.EndSec = (double)end.Value <= (double)start.Value + 0.1 ? total : (double)end.Value;
            layer.Shadow = shadow.Checked;

            target.Kind = layer.Kind;
            target.Text = layer.Text;
            target.SizeRel = layer.SizeRel;
            target.Color = layer.Color;
            target.Corner = layer.Corner;
            target.Opacity = layer.Opacity;
            target.X = layer.X;
            target.Y = layer.Y;
            target.StartSec = layer.StartSec;
            target.EndSec = layer.EndSec;
            target.Shadow = layer.Shadow;
        };
        AcceptButton = ok;
        CancelButton = cancel;

        void SyncWatermarkUi()
        {
            bool wm = kind.SelectedIndex == 1;
            cornerLbl.Visible = corner.Visible = wm;
        }
        kind.SelectedIndexChanged += (s, e) => SyncWatermarkUi();
        SyncWatermarkUi();
        Adjust();
    }

    /// <summary>字号越大，预览条越高（最高 120），省得大白字被裁掉一半</summary>
    void Adjust()
    {
        int h = (int)Math.Round(Math.Max(56, Math.Min(120, size.Value / 1000.0 * 560)));
        var preview = Controls.OfType<TextPreview>().FirstOrDefault();
        if (preview == null) return;
        int dy = h - preview.Height;
        preview.Height = h;
        int y = preview.Bottom + 12;
        foreach (var b in Controls.OfType<Button>()) b.Top = y;
        ClientSize = new Size(ClientSize.Width, y + 44);
    }

    Label MakeLabel(string t, int x, int y) => new Label
    {
        Text = t,
        Location = new Point(x, y),
        AutoSize = true,
        ForeColor = LabelFg
    };

    Label MakeLabelTiny(string t, int x, int y) => new Label
    {
        Text = t,
        Location = new Point(x, y),
        AutoSize = true,
        ForeColor = Color.FromArgb(140, 142, 150)
    };

    NumericUpDown MakeNum(decimal min, decimal max, int x, int y, double value) => new NumericUpDown
    {
        Bounds = new Rectangle(x, y, 60, 26),
        Minimum = min,
        Maximum = max,
        Value = Math.Max(min, Math.Min(max, (decimal)value)),
        TextAlign = HorizontalAlignment.Center,
        BackColor = FieldBg,
        ForeColor = TextFg,
        BorderStyle = BorderStyle.FixedSingle
    };

    Button MakeDialogButton(string t, int x, DialogResult r)
    {
        var b = new Button
        {
            Text = t,
            Bounds = new Rectangle(x, 420, 88, 32),
            FlatStyle = FlatStyle.Flat,
            DialogResult = r,
            ForeColor = TextFg,
            BackColor = r == DialogResult.OK ? Color.FromArgb(10, 132, 255) : Color.FromArgb(62, 64, 70),
            Font = new Font("Microsoft YaHei UI", 9f, FontStyle.Bold),
            Cursor = Cursors.Hand
        };
        b.FlatAppearance.BorderSize = 0;
        Controls.Add(b);
        return b;
    }

    /// <summary>预览条：深底 + 按画面高比例缩放的示例文字</summary>
    sealed class TextPreview : Control
    {
        public new string Text = "";
        public Color TextColor = Color.White;
        public double SizeRel = 0.08;
        public bool ShadowOn = true;
        public int OpacityPct = 100;

        public TextPreview()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint
                     | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Color.FromArgb(30, 31, 35);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var bg = new SolidBrush(Color.FromArgb(18, 19, 22)))
                g.FillRectangle(bg, ClientRectangle);

            float px = (float)Math.Max(6, Math.Min(Height * 0.82, SizeRel * 320));
            using var font = new Font("Microsoft YaHei UI", px, FontStyle.Bold, GraphicsUnit.Pixel);
            var col = Color.FromArgb(Math.Max(20, Math.Min(255, OpacityPct * 255 / 100)), TextColor);
            var display = string.IsNullOrWhiteSpace(Text) ? "示例文字 Sample" : Text.Replace("\r", "").Replace("\n", " ");
            var size = g.MeasureString(display, font);
            float x = 12;
            float y = (Height - size.Height) / 2f;
            if (ShadowOn)
            {
                using var sh = new SolidBrush(Color.FromArgb(150, 0, 0, 0));
                g.DrawString(display, font, sh, x + 1.5f, y + 1.5f);
            }
            using var brush = new SolidBrush(col);
            g.DrawString(display, font, brush, x, y);
        }
    }
}