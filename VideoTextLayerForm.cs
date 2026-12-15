using System.Drawing;
using System.Windows.Forms;

namespace SnipSpot;

/// <summary>一条文字 / 水印图层的编辑窗：内容、类型、字号、颜色、位置、出现时间</summary>
sealed class VideoTextLayerForm : Form
{
    readonly VideoTextLayer layer;
    readonly double total;
    readonly Label cornerLbl, opacityLbl;
    readonly ComboBox corner;
    readonly NumericUpDown opacity;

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
        ClientSize = new Size(440, 420);
        Font = new Font("Microsoft YaHei UI", 9f);
        BackColor = Color.FromArgb(250, 250, 250);

        Controls.Add(new Label { Text = "文本（可以换行）", Location = new Point(18, 14), AutoSize = true });
        var text = new TextBox
        {
            Multiline = true,
            Bounds = new Rectangle(18, 36, 404, 86),
            Font = new Font("Microsoft YaHei UI", 10f),
            Text = layer.Text,
            ScrollBars = ScrollBars.Vertical
        };
        Controls.Add(text);

        Controls.Add(new Label { Text = "类型", Location = new Point(18, 134), AutoSize = true });
        var kind = new ComboBox
        {
            Bounds = new Rectangle(70, 132, 150, 26),
            DropDownStyle = ComboBoxStyle.DropDownList
        };
        kind.Items.AddRange(new object[] { "普通文字", "水印（贴角落）" });
        kind.SelectedIndex = layer.Kind == VideoLayerKind.Watermark ? 1 : 0;
        Controls.Add(kind);

        Controls.Add(new Label { Text = "字号", Location = new Point(240, 134), AutoSize = true });
        var size = new NumericUpDown
        {
            Bounds = new Rectangle(292, 132, 58, 26),
            DecimalPlaces = 1,
            Increment = 0.5m,
            Minimum = 2,
            Maximum = 30,
            Value = (decimal)Math.Round(Math.Clamp(layer.SizeRel * 100, 2, 30), 1),
            TextAlign = HorizontalAlignment.Center
        };
        Controls.Add(size);
        Controls.Add(new Label { Text = "% 画面高", Location = new Point(356, 136), AutoSize = true, ForeColor = Color.DimGray });

        Controls.Add(new Label { Text = "颜色", Location = new Point(18, 170), AutoSize = true });
        var color = new ComboBox
        {
            Bounds = new Rectangle(70, 168, 130, 26),
            DropDownStyle = ComboBoxStyle.DropDownList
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

        cornerLbl = new Label { Text = "水印角落", Location = new Point(240, 170), AutoSize = true };
        Controls.Add(cornerLbl);
        corner = new ComboBox
        {
            Bounds = new Rectangle(316, 168, 106, 26),
            DropDownStyle = ComboBoxStyle.DropDownList
        };
        corner.Items.AddRange(new object[] { "左上", "右上", "左下", "右下" });
        corner.SelectedIndex = Math.Clamp(layer.Corner, 0, 3);
        Controls.Add(corner);

        opacityLbl = new Label { Text = "不透明度", Location = new Point(18, 206), AutoSize = true };
        Controls.Add(opacityLbl);
        opacity = new NumericUpDown
        {
            Bounds = new Rectangle(94, 204, 60, 26),
            Minimum = 5,
            Maximum = 100,
            Increment = 5,
            Value = (decimal)Math.Round(Math.Clamp(layer.Opacity, 0.05, 1) * 100),
            TextAlign = HorizontalAlignment.Center
        };
        Controls.Add(opacity);
        Controls.Add(new Label
        {
            Text = "%（只对水印有效）",
            Location = new Point(160, 208),
            AutoSize = true,
            ForeColor = Color.DimGray
        });

        Controls.Add(new Label { Text = "水平位置", Location = new Point(18, 242), AutoSize = true });
        var px = new NumericUpDown
        {
            Bounds = new Rectangle(94, 240, 60, 26),
            Minimum = 0,
            Maximum = 100,
            Value = (decimal)Math.Round(layer.X * 100),
            TextAlign = HorizontalAlignment.Center
        };
        Controls.Add(px);
        Controls.Add(new Label { Text = "%", Location = new Point(158, 244), AutoSize = true, ForeColor = Color.DimGray });

        Controls.Add(new Label { Text = "垂直", Location = new Point(200, 242), AutoSize = true });
        var py = new NumericUpDown
        {
            Bounds = new Rectangle(248, 240, 60, 26),
            Minimum = 0,
            Maximum = 100,
            Value = (decimal)Math.Round(layer.Y * 100),
            TextAlign = HorizontalAlignment.Center
        };
        Controls.Add(py);
        Controls.Add(new Label
        {
            Text = "%（水印忽略）",
            Location = new Point(314, 244),
            AutoSize = true,
            ForeColor = Color.DimGray
        });

        Controls.Add(new Label { Text = "出现", Location = new Point(18, 278), AutoSize = true });
        var start = new NumericUpDown
        {
            Bounds = new Rectangle(70, 276, 76, 26),
            DecimalPlaces = 1,
            Increment = 0.5m,
            Minimum = 0,
            Maximum = (decimal)total,
            Value = (decimal)Math.Min(Math.Round(layer.StartSec, 1), total),
            TextAlign = HorizontalAlignment.Center
        };
        Controls.Add(start);
        Controls.Add(new Label { Text = "秒   到", Location = new Point(154, 280), AutoSize = true });
        var end = new NumericUpDown
        {
            Bounds = new Rectangle(214, 276, 76, 26),
            DecimalPlaces = 1,
            Increment = 0.5m,
            Minimum = 0,
            Maximum = (decimal)total,
            Value = (decimal)Math.Min(Math.Round(layer.EndSec > total ? total : layer.EndSec, 1), total),
            TextAlign = HorizontalAlignment.Center
        };
        Controls.Add(end);
        Controls.Add(new Label
        {
            Text = "秒（到片尾 = 全程）",
            Location = new Point(296, 280),
            AutoSize = true,
            ForeColor = Color.DimGray
        });

        var shadow = new CheckBox
        {
            Text = "文字加阴影（深色画面上更清楚）",
            Location = new Point(18, 316),
            AutoSize = true,
            Checked = layer.Shadow
        };
        Controls.Add(shadow);

        var ok = new Button
        {
            Text = "确定",
            Bounds = new Rectangle(242, 366, 88, 32),
            DialogResult = DialogResult.OK
        };
        var cancel = new Button
        {
            Text = "取消",
            Bounds = new Rectangle(338, 366, 88, 32),
            DialogResult = DialogResult.Cancel
        };
        Controls.Add(ok);
        Controls.Add(cancel);
        AcceptButton = ok;
        CancelButton = cancel;

        void SyncWatermarkUi()
        {
            bool wm = kind.SelectedIndex == 1;
            cornerLbl.Visible = corner.Visible = wm;
            opacityLbl.Visible = opacity.Visible = wm;
        }
        kind.SelectedIndexChanged += (s, e) => SyncWatermarkUi();
        SyncWatermarkUi();

        ok.Click += (s, e) =>
        {
            if (text.Text.Trim().Length == 0) { DialogResult = DialogResult.None; text.Focus(); return; }
            layer.Kind = kind.SelectedIndex == 1 ? VideoLayerKind.Watermark : VideoLayerKind.Text;
            layer.Text = text.Text;
            layer.SizeRel = (double)size.Value / 100.0;
            layer.Color = presets[Math.Max(0, color.SelectedIndex)].Item2;
            layer.Corner = corner.SelectedIndex;
            layer.Opacity = (double)opacity.Value / 100.0;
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
    }
}