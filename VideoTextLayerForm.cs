using System.Drawing;
using System.Windows.Forms;

namespace SnipSpot;

/// <summary>一条文字图层的编辑窗：内容 / 字号 / 颜色 / 位置 / 出现时间</summary>
sealed class VideoTextLayerForm : Form
{
    readonly VideoTextLayer layer;
    readonly double total;

    public VideoTextLayerForm(VideoTextLayer target, double totalSeconds)
    {
        // 拷贝一份编辑，取消时不影响原对象
        layer = new VideoTextLayer
        {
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

        Text = "文字图层";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(420, 366);
        Font = new Font("Microsoft YaHei UI", 9f);
        BackColor = Color.FromArgb(250, 250, 250);

        Controls.Add(new Label { Text = "文字（可以换行）", Location = new Point(18, 14), AutoSize = true });
        var text = new TextBox
        {
            Multiline = true,
            Bounds = new Rectangle(18, 36, 384, 92),
            Font = new Font("Microsoft YaHei UI", 10f),
            Text = layer.Text,
            ScrollBars = ScrollBars.Vertical
        };
        Controls.Add(text);

        Controls.Add(new Label { Text = "字号", Location = new Point(18, 142), AutoSize = true });
        var size = new NumericUpDown
        {
            Bounds = new Rectangle(70, 140, 70, 26),
            DecimalPlaces = 1,
            Increment = 0.5m,
            Minimum = 2,
            Maximum = 30,
            Value = (decimal)Math.Round(layer.SizeRel * 100, 1),
            TextAlign = HorizontalAlignment.Center
        };
        Controls.Add(size);
        Controls.Add(new Label
        {
            Text = "% 画面高度",
            Location = new Point(146, 144),
            AutoSize = true,
            ForeColor = Color.DimGray
        });

        Controls.Add(new Label { Text = "颜色", Location = new Point(240, 142), AutoSize = true });
        var color = new ComboBox
        {
            Bounds = new Rectangle(284, 140, 118, 26),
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

        Controls.Add(new Label { Text = "水平位置", Location = new Point(18, 182), AutoSize = true });
        var px = new NumericUpDown
        {
            Bounds = new Rectangle(100, 180, 70, 26),
            Minimum = 0,
            Maximum = 100,
            Value = (decimal)Math.Round(layer.X * 100),
            TextAlign = HorizontalAlignment.Center
        };
        Controls.Add(px);
        Controls.Add(new Label { Text = "%", Location = new Point(174, 184), AutoSize = true, ForeColor = Color.DimGray });

        Controls.Add(new Label { Text = "垂直", Location = new Point(220, 182), AutoSize = true });
        var py = new NumericUpDown
        {
            Bounds = new Rectangle(268, 180, 70, 26),
            Minimum = 0,
            Maximum = 100,
            Value = (decimal)Math.Round(layer.Y * 100),
            TextAlign = HorizontalAlignment.Center
        };
        Controls.Add(py);
        Controls.Add(new Label { Text = "%", Location = new Point(342, 184), AutoSize = true, ForeColor = Color.DimGray });

        Controls.Add(new Label { Text = "出现", Location = new Point(18, 222), AutoSize = true });
        var start = new NumericUpDown
        {
            Bounds = new Rectangle(70, 220, 80, 26),
            DecimalPlaces = 1,
            Increment = 0.5m,
            Minimum = 0,
            Maximum = (decimal)total,
            Value = (decimal)Math.Min(Math.Round(layer.StartSec, 1), total),
            TextAlign = HorizontalAlignment.Center
        };
        Controls.Add(start);
        Controls.Add(new Label { Text = "秒   到", Location = new Point(156, 224), AutoSize = true });
        var end = new NumericUpDown
        {
            Bounds = new Rectangle(220, 220, 80, 26),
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
            Text = "秒（留到片尾就是全程出现）",
            Location = new Point(306, 224),
            AutoSize = true,
            ForeColor = Color.DimGray
        });

        var shadow = new CheckBox
        {
            Text = "文字加阴影（深色画面上更清楚）",
            Location = new Point(18, 258),
            AutoSize = true,
            Checked = layer.Shadow
        };
        Controls.Add(shadow);

        var ok = new Button
        {
            Text = "确定",
            Bounds = new Rectangle(222, 310, 88, 32),
            DialogResult = DialogResult.OK
        };
        var cancel = new Button
        {
            Text = "取消",
            Bounds = new Rectangle(318, 310, 88, 32),
            DialogResult = DialogResult.Cancel
        };
        Controls.Add(ok);
        Controls.Add(cancel);
        AcceptButton = ok;
        CancelButton = cancel;

        ok.Click += (s, e) =>
        {
            var t = text.Text.Trim();
            if (t.Length == 0) { DialogResult = DialogResult.None; text.Focus(); return; }
            layer.Text = text.Text;
            layer.SizeRel = (double)size.Value / 100.0;
            layer.Color = presets[Math.Max(0, color.SelectedIndex)].Item2;
            layer.X = (double)px.Value / 100.0;
            layer.Y = (double)py.Value / 100.0;
            layer.StartSec = (double)start.Value;
            layer.EndSec = (double)end.Value <= (double)start.Value + 0.1 ? total : (double)end.Value;
            layer.Shadow = shadow.Checked;

            // 写回目标对象
            target.Text = layer.Text;
            target.SizeRel = layer.SizeRel;
            target.Color = layer.Color;
            target.X = layer.X;
            target.Y = layer.Y;
            target.StartSec = layer.StartSec;
            target.EndSec = layer.EndSec;
            target.Shadow = layer.Shadow;
        };
    }
}