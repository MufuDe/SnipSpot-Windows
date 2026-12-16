using System.Drawing;
using System.Windows.Forms;

namespace SnipSpot;

/// <summary>镜头放大层的编辑窗：倍数 / 中心 / 出现时间 / 进出缓动</summary>
sealed class VideoZoomLayerForm : Form
{
    public VideoZoomLayerForm(VideoZoomLayer target, double totalSeconds)
    {
        double total = Math.Max(0.2, totalSeconds);

        Text = "镜头放大";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(400, 274);
        Font = new Font("Microsoft YaHei UI", 9f);
        BackColor = Color.FromArgb(250, 250, 250);

        Controls.Add(new Label { Text = "放大倍数", Location = new Point(18, 18), AutoSize = true });
        var scale = new NumericUpDown
        {
            Bounds = new Rectangle(96, 16, 74, 26),
            DecimalPlaces = 1,
            Increment = 0.2m,
            Minimum = 1.2m,
            Maximum = 6m,
            Value = (decimal)Math.Clamp(target.Scale, 1.2, 6),
            TextAlign = HorizontalAlignment.Center
        };
        Controls.Add(scale);
        Controls.Add(new Label
        {
            Text = "倍（2× = 画面放大两倍，中心不动）",
            Location = new Point(176, 20),
            AutoSize = true,
            ForeColor = Color.DimGray
        });

        Controls.Add(new Label { Text = "放大中心", Location = new Point(18, 56), AutoSize = true });
        var fx = new NumericUpDown
        {
            Bounds = new Rectangle(96, 54, 70, 26),
            Minimum = 0,
            Maximum = 100,
            Value = (decimal)Math.Round(Math.Clamp(target.FocusX, 0, 1) * 100),
            TextAlign = HorizontalAlignment.Center
        };
        Controls.Add(fx);
        Controls.Add(new Label { Text = "% 宽", Location = new Point(170, 58), AutoSize = true, ForeColor = Color.DimGray });
        var fy = new NumericUpDown
        {
            Bounds = new Rectangle(226, 54, 70, 26),
            Minimum = 0,
            Maximum = 100,
            Value = (decimal)Math.Round(Math.Clamp(target.FocusY, 0, 1) * 100),
            TextAlign = HorizontalAlignment.Center
        };
        Controls.Add(fy);
        Controls.Add(new Label { Text = "% 高", Location = new Point(300, 58), AutoSize = true, ForeColor = Color.DimGray });

        Controls.Add(new Label { Text = "出现", Location = new Point(18, 96), AutoSize = true });
        var start = new NumericUpDown
        {
            Bounds = new Rectangle(70, 94, 80, 26),
            DecimalPlaces = 1,
            Increment = 0.5m,
            Minimum = 0,
            Maximum = (decimal)total,
            Value = (decimal)Math.Min(Math.Round(target.StartSec, 1), total),
            TextAlign = HorizontalAlignment.Center
        };
        Controls.Add(start);
        Controls.Add(new Label { Text = "秒   到", Location = new Point(156, 98), AutoSize = true });
        var end = new NumericUpDown
        {
            Bounds = new Rectangle(220, 94, 80, 26),
            DecimalPlaces = 1,
            Increment = 0.5m,
            Minimum = 0,
            Maximum = (decimal)total,
            Value = (decimal)Math.Min(Math.Round(target.EndSec > total ? total : target.EndSec, 1), total),
            TextAlign = HorizontalAlignment.Center
        };
        Controls.Add(end);
        Controls.Add(new Label { Text = "秒", Location = new Point(306, 98), AutoSize = true, ForeColor = Color.DimGray });

        Controls.Add(new Label { Text = "进出缓动", Location = new Point(18, 136), AutoSize = true });
        var ramp = new NumericUpDown
        {
            Bounds = new Rectangle(96, 134, 74, 26),
            DecimalPlaces = 2,
            Increment = 0.05m,
            Minimum = 0,
            Maximum = 2,
            Value = (decimal)Math.Clamp(target.RampSec, 0, 2),
            TextAlign = HorizontalAlignment.Center
        };
        Controls.Add(ramp);
        Controls.Add(new Label
        {
            Text = "秒（这段里倍数平滑涨落，0 = 直接切）",
            Location = new Point(176, 138),
            AutoSize = true,
            ForeColor = Color.DimGray
        });

        Controls.Add(new Label
        {
            Text = "提示：想看放大哪里，把播放头拖到那一刻，先按当前画面调中心。",
            Location = new Point(18, 176),
            AutoSize = true,
            ForeColor = Color.FromArgb(120, 120, 126)
        });

        var ok = new Button
        {
            Text = "确定",
            Bounds = new Rectangle(202, 220, 88, 32),
            DialogResult = DialogResult.OK
        };
        var cancel = new Button
        {
            Text = "取消",
            Bounds = new Rectangle(298, 220, 88, 32),
            DialogResult = DialogResult.Cancel
        };
        Controls.Add(ok);
        Controls.Add(cancel);
        AcceptButton = ok;
        CancelButton = cancel;
        DarkUi.Apply(this);

        ok.Click += (s, e) =>
        {
            target.Scale = (double)scale.Value;
            target.FocusX = (double)fx.Value / 100.0;
            target.FocusY = (double)fy.Value / 100.0;
            target.StartSec = (double)start.Value;
            target.EndSec = (double)end.Value <= (double)start.Value + 0.1 ? total : (double)end.Value;
            target.RampSec = (double)ramp.Value;
        };
    }
}