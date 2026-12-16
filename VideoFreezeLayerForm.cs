using System.Drawing;
using System.Windows.Forms;

namespace SnipSpot;

/// <summary>定格编辑窗：在哪一刻定格、定格多久</summary>
sealed class VideoFreezeLayerForm : Form
{
    readonly VideoFreezeLayer layer;

    public VideoFreezeLayerForm(VideoFreezeLayer target, double totalSeconds)
    {
        layer = target;
        double total = Math.Max(0.2, totalSeconds);

        Text = "定格（画面停住）";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(400, 236);
        Font = new Font("Microsoft YaHei UI", 9f);
        BackColor = Color.FromArgb(250, 250, 250);

        Controls.Add(new Label { Text = "定格哪一刻", Location = new Point(18, 22), AutoSize = true });
        var at = new NumericUpDown
        {
            Bounds = new Rectangle(104, 20, 84, 26),
            DecimalPlaces = 1,
            Increment = 0.1m,
            Minimum = 0,
            Maximum = (decimal)Math.Round(total, 1),
            Value = Math.Clamp((decimal)Math.Round(layer.SrcSec, 1), 0, (decimal)Math.Round(total, 1)),
            TextAlign = HorizontalAlignment.Center
        };
        Controls.Add(at);
        Controls.Add(new Label
        {
            Text = "秒（原片时间）",
            Location = new Point(194, 24),
            AutoSize = true,
            ForeColor = Color.DimGray
        });

        Controls.Add(new Label { Text = "停住多久", Location = new Point(18, 62), AutoSize = true });
        var dur = new NumericUpDown
        {
            Bounds = new Rectangle(104, 60, 84, 26),
            DecimalPlaces = 1,
            Increment = 0.5m,
            Minimum = 0.2m,
            Maximum = 30,
            Value = Math.Clamp((decimal)Math.Round(layer.Duration, 1), 0.2m, 30m),
            TextAlign = HorizontalAlignment.Center
        };
        Controls.Add(dur);
        Controls.Add(new Label
        {
            Text = "秒",
            Location = new Point(194, 64),
            AutoSize = true,
            ForeColor = Color.DimGray
        });

        Controls.Add(new Label
        {
            Text = "定格会让成片变长，声音在那一段是静音。\r\n预览按原片时间走，导出后才看得到停住的效果。",
            Location = new Point(18, 106),
            AutoSize = true,
            ForeColor = Color.FromArgb(110, 112, 120)
        });

        var ok = new Button
        {
            Text = "确定",
            Bounds = new Rectangle(202, 176, 88, 32),
            DialogResult = DialogResult.OK
        };
        var cancel = new Button
        {
            Text = "取消",
            Bounds = new Rectangle(298, 176, 88, 32),
            DialogResult = DialogResult.Cancel
        };
        Controls.Add(ok);
        Controls.Add(cancel);
        AcceptButton = ok;
        CancelButton = cancel;
        DarkUi.Apply(this);

        ok.Click += (s, e) =>
        {
            layer.SrcSec = (double)at.Value;
            layer.Duration = (double)dur.Value;
        };
    }
}