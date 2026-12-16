using System.Drawing;
using System.Windows.Forms;

namespace SnipSpot;

/// <summary>视频标注层的属性窗：形状 / 颜色 / 线宽 / 出现与结束秒</summary>
sealed class VideoShapeLayerForm : Form
{
    readonly VideoDrawLayer layer;
    readonly SegRow shape, style, head;
    readonly ParamBar widthBar;
    readonly SwatchRow swatches;

    public VideoShapeLayerForm(VideoDrawLayer target, double totalSeconds)
    {
        layer = target;
        double total = Math.Max(0.2, totalSeconds);

        Text = "画面标注";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(420, 402);
        Font = new Font("Microsoft YaHei UI", 9f);

        Controls.Add(new Label { Text = "形状", Location = new Point(18, 22), AutoSize = true });
        shape = new SegRow
        {
            Items = new[] { "箭头", "矩形", "椭圆", "高亮" },
            Bounds = new Rectangle(96, 18, 300, 26),
            Font = new Font("Microsoft YaHei UI", 9f),
            SelectedIndex = (int)layer.Shape
        };
        Controls.Add(shape);

        Controls.Add(new Label { Text = "线型", Location = new Point(18, 58), AutoSize = true });
        style = new SegRow
        {
            Items = new[] { "实线", "虚线" },
            Bounds = new Rectangle(96, 54, 148, 26),
            Font = new Font("Microsoft YaHei UI", 9f),
            SelectedIndex = layer.Dashed ? 1 : 0
        };
        Controls.Add(style);

        Controls.Add(new Label { Text = "箭头", Location = new Point(258, 58), AutoSize = true });
        head = new SegRow
        {
            Items = new[] { "右", "左", "双", "无" },
            Bounds = new Rectangle(300, 54, 96, 26),
            Font = new Font("Microsoft YaHei UI", 9f),
            SelectedIndex = Math.Max(0, Math.Min(3, layer.Head))
        };
        Controls.Add(head);

        Controls.Add(new Label { Text = "颜色", Location = new Point(18, 96), AutoSize = true });
        swatches = new SwatchRow
        {
            Bounds = new Rectangle(96, 92, 300, 24),
            SelectedIndex = NearestPalette(layer.Color)
        };
        Controls.Add(swatches);

        Controls.Add(new Label { Text = "线宽", Location = new Point(18, 132), AutoSize = true });
        widthBar = new ParamBar
        {
            Bounds = new Rectangle(96, 128, 300, 34),
            Caption = "",
            Suffix = " px",
            Font = new Font("Microsoft YaHei UI", 9f)
        };
        widthBar.SetRange(2, 120, VideoDrawRenderer.PxAt1080(layer));
        Controls.Add(widthBar);

        Controls.Add(new Label { Text = "出现", Location = new Point(18, 181), AutoSize = true });
        var start = new NumericUpDown
        {
            Bounds = new Rectangle(70, 178, 80, 26),
            DecimalPlaces = 1,
            Increment = 0.5m,
            Minimum = 0,
            Maximum = (decimal)total,
            Value = Math.Clamp((decimal)Math.Round(layer.StartSec, 1), 0, (decimal)total),
            TextAlign = HorizontalAlignment.Center
        };
        Controls.Add(start);
        Controls.Add(new Label { Text = "秒   到", Location = new Point(156, 182), AutoSize = true });
        var end = new NumericUpDown
        {
            Bounds = new Rectangle(220, 178, 80, 26),
            DecimalPlaces = 1,
            Increment = 0.5m,
            Minimum = 0,
            Maximum = (decimal)total,
            Value = Math.Clamp((decimal)Math.Round(layer.EndSec > total ? total : layer.EndSec, 1), 0, (decimal)total),
            TextAlign = HorizontalAlignment.Center
        };
        Controls.Add(end);
        Controls.Add(new Label { Text = "秒", Location = new Point(306, 182), AutoSize = true, ForeColor = Color.DimGray });

        Controls.Add(new Label
        {
            Text = "位置在编辑窗的预览上直接拖，这里只调外观和时间。\r\n"
                 + "线宽按 1080p 画面折算，换分辨率不变形；高亮笔固定 31% 透明。",
            Location = new Point(18, 220),
            AutoSize = true,
            ForeColor = Color.FromArgb(120, 120, 126)
        });

        var ok = new Button
        {
            Text = "确定",
            Bounds = new Rectangle(222, 344, 88, 32),
            DialogResult = DialogResult.OK
        };
        var cancel = new Button
        {
            Text = "取消",
            Bounds = new Rectangle(318, 344, 88, 32),
            DialogResult = DialogResult.Cancel
        };
        Controls.Add(ok);
        Controls.Add(cancel);
        AcceptButton = ok;
        CancelButton = cancel;
        DarkUi.Apply(this);

        void SyncHeadVisible()
        {
            head.Enabled = (VShape)Math.Max(0, shape.SelectedIndex) == VShape.Arrow;
            bool hl = (VShape)Math.Max(0, shape.SelectedIndex) == VShape.Highlight;
            widthBar.Suffix = hl ? " px（半透明）" : " px";
            widthBar.Invalidate();
        }
        shape.SelectionChanged += i => SyncHeadVisible();
        SyncHeadVisible();

        ok.Click += (s, e) =>
        {
            layer.Shape = (VShape)Math.Max(0, shape.SelectedIndex);
            layer.Dashed = style.SelectedIndex == 1;
            layer.Head = Math.Max(0, Math.Min(3, head.SelectedIndex));
            layer.Color = swatches.SelectedColor;
            VideoDrawRenderer.SetPxAt1080(layer, widthBar.Value);
            layer.StartSec = (double)start.Value;
            layer.EndSec = (double)end.Value <= (double)start.Value + 0.1 ? total : (double)end.Value;
        };
    }

    static int NearestPalette(Color c)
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
}