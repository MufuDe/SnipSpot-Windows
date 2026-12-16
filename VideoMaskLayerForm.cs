using System.Drawing;
using System.Windows.Forms;

namespace SnipSpot;

/// <summary>遮挡层编辑窗：位置/大小（百分比）、纯色或马赛克、不透明度、出现时间</summary>
sealed class VideoMaskLayerForm : Form
{
    readonly VideoMaskLayer layer;
    readonly double total;
    readonly NumericUpDown block, opacity;
    readonly Label blockLbl, opacityLbl;
    readonly ComboBox style;

    public VideoMaskLayerForm(VideoMaskLayer target, double totalSeconds)
    {
        layer = new VideoMaskLayer
        {
            X = target.X,
            Y = target.Y,
            W = target.W,
            H = target.H,
            Pixelate = target.Pixelate,
            Opacity = target.Opacity,
            Block = target.Block,
            StartSec = target.StartSec,
            EndSec = target.EndSec
        };
        total = Math.Max(0.2, totalSeconds);

        Text = "遮挡（隐私打码）";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(400, 316);
        Font = new Font("Microsoft YaHei UI", 9f);
        BackColor = Color.FromArgb(250, 250, 250);

        Controls.Add(new Label { Text = "方式", Location = new Point(18, 18), AutoSize = true });
        style = new ComboBox
        {
            Bounds = new Rectangle(70, 16, 150, 26),
            DropDownStyle = ComboBoxStyle.DropDownList
        };
        style.Items.AddRange(new object[] { "纯色块（盖死）", "马赛克" });
        style.SelectedIndex = layer.Pixelate ? 1 : 0;
        Controls.Add(style);
        Controls.Add(new Label
        {
            Text = "马赛克保留轮廓感，纯色块最保险",
            Location = new Point(228, 20),
            AutoSize = true,
            ForeColor = Color.DimGray
        });

        // 位置/大小
        Controls.Add(new Label { Text = "左上", Location = new Point(18, 60), AutoSize = true });
        var x = MakeNum(0, 100, (decimal)Math.Round(layer.X * 100), 66, 56, 56);
        Controls.Add(x);
        Controls.Add(new Label { Text = "%", Location = new Point(126, 60), AutoSize = true, ForeColor = Color.DimGray });
        var y = MakeNum(0, 100, (decimal)Math.Round(layer.Y * 100), 148, 56, 56);
        Controls.Add(y);
        Controls.Add(new Label { Text = "%", Location = new Point(208, 60), AutoSize = true, ForeColor = Color.DimGray });

        Controls.Add(new Label { Text = "大小", Location = new Point(18, 96), AutoSize = true });
        var w = MakeNum(1, 100, (decimal)Math.Round(layer.W * 100), 66, 92, 56);
        Controls.Add(w);
        Controls.Add(new Label { Text = "% 宽", Location = new Point(126, 96), AutoSize = true, ForeColor = Color.DimGray });
        var h = MakeNum(1, 100, (decimal)Math.Round(layer.H * 100), 190, 92, 56);
        Controls.Add(h);
        Controls.Add(new Label { Text = "% 高", Location = new Point(250, 96), AutoSize = true, ForeColor = Color.DimGray });

        // 马赛克块 / 不透明度
        blockLbl = new Label { Text = "马赛克块", Location = new Point(18, 134), AutoSize = true };
        Controls.Add(blockLbl);
        block = MakeNum(4, 80, Math.Clamp(layer.Block, 4, 80), 86, 130, 56);
        Controls.Add(block);
        Controls.Add(new Label
        {
            Text = "像素（越大越糊）",
            Location = new Point(148, 134),
            AutoSize = true,
            ForeColor = Color.DimGray
        });

        opacityLbl = new Label { Text = "不透明度", Location = new Point(18, 170), AutoSize = true };
        Controls.Add(opacityLbl);
        opacity = MakeNum(10, 100, (decimal)Math.Round(Math.Clamp(layer.Opacity, 0.1, 1) * 100), 86, 166, 56);
        Controls.Add(opacity);
        Controls.Add(new Label { Text = "%（只对纯色块有效）", Location = new Point(148, 170), AutoSize = true, ForeColor = Color.DimGray });

        // 时间
        Controls.Add(new Label { Text = "出现", Location = new Point(18, 204), AutoSize = true });
        var start = new NumericUpDown
        {
            Bounds = new Rectangle(70, 202, 76, 26),
            DecimalPlaces = 1,
            Increment = 0.5m,
            Minimum = 0,
            Maximum = (decimal)total,
            Value = (decimal)Math.Min(Math.Round(layer.StartSec, 1), total),
            TextAlign = HorizontalAlignment.Center
        };
        Controls.Add(start);
        Controls.Add(new Label { Text = "秒   到", Location = new Point(154, 206), AutoSize = true });
        var end = new NumericUpDown
        {
            Bounds = new Rectangle(214, 202, 76, 26),
            DecimalPlaces = 1,
            Increment = 0.5m,
            Minimum = 0,
            Maximum = (decimal)total,
            Value = (decimal)Math.Min(Math.Round(layer.EndSec > total ? total : layer.EndSec, 1), total),
            TextAlign = HorizontalAlignment.Center
        };
        Controls.Add(end);
        Controls.Add(new Label { Text = "秒", Location = new Point(296, 206), AutoSize = true, ForeColor = Color.DimGray });

        Controls.Add(new Label
        {
            Text = "百分比都相对画面：左上角 0%,0%，大小 50% = 画面一半宽。",
            Location = new Point(18, 240),
            AutoSize = true,
            ForeColor = Color.FromArgb(120, 120, 126)
        });

        var ok = new Button
        {
            Text = "确定",
            Bounds = new Rectangle(202, 268, 88, 32),
            DialogResult = DialogResult.OK
        };
        var cancel = new Button
        {
            Text = "取消",
            Bounds = new Rectangle(298, 268, 88, 32),
            DialogResult = DialogResult.Cancel
        };
        Controls.Add(ok);
        Controls.Add(cancel);
        AcceptButton = ok;
        CancelButton = cancel;
        DarkUi.Apply(this);

        void SyncStyle()
        {
            bool px = style.SelectedIndex == 1;
            block.Visible = blockLbl.Visible = px;
            opacity.Enabled = !px;
        }
        style.SelectedIndexChanged += (s, e) => SyncStyle();
        SyncStyle();

        ok.Click += (s, e) =>
        {
            layer.Pixelate = style.SelectedIndex == 1;
            layer.X = (double)x.Value / 100.0;
            layer.Y = (double)y.Value / 100.0;
            layer.W = (double)w.Value / 100.0;
            layer.H = (double)h.Value / 100.0;
            layer.Block = (int)block.Value;
            layer.Opacity = (double)opacity.Value / 100.0;
            layer.StartSec = (double)start.Value;
            layer.EndSec = (double)end.Value <= (double)start.Value + 0.1 ? total : (double)end.Value;

            target.Pixelate = layer.Pixelate;
            target.X = layer.X;
            target.Y = layer.Y;
            target.W = layer.W;
            target.H = layer.H;
            target.Block = layer.Block;
            target.Opacity = layer.Opacity;
            target.StartSec = layer.StartSec;
            target.EndSec = layer.EndSec;
        };
    }

    static NumericUpDown MakeNum(int min, int max, decimal value, int x, int y, int w)
    {
        return new NumericUpDown
        {
            Bounds = new Rectangle(x, y, w, 26),
            Minimum = min,
            Maximum = max,
            Value = Math.Clamp(value, min, max),
            TextAlign = HorizontalAlignment.Center
        };
    }
}