using System.Diagnostics;

namespace SnipSpot;

/// <summary>设置窗口</summary>
class SettingsForm : Form
{
    public SettingsForm()
    {
        Text = "SnipSpot 设置";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(460, 420);
        Font = new Font("Microsoft YaHei UI", 9f);
        BackColor = Color.FromArgb(250, 250, 250);

        var title = new Label
        {
            Text = "SnipSpot for Windows",
            Font = new Font("Microsoft YaHei UI", 15f, FontStyle.Bold),
            Location = new Point(20, 16),
            AutoSize = true
        };
        Controls.Add(title);
        Controls.Add(new Label
        {
            Text = "版本 0.1.0 · 作者 MufuDe · github.com/MufuDe/SnipSpot",
            Location = new Point(20, 48),
            AutoSize = true,
            ForeColor = Color.DimGray
        });

        var cbDirect = new CheckBox
        {
            Text = "框完直接复制到剪贴板（不弹工具栏）",
            Location = new Point(20, 88),
            AutoSize = true,
            Checked = Config.DirectCopy
        };
        cbDirect.CheckedChanged += (s, e) => { Config.DirectCopy = cbDirect.Checked; Config.Save(); };
        Controls.Add(cbDirect);

        var cbShadow = new CheckBox
        {
            Text = "贴图带阴影（0.1 版先留位，实际不画）",
            Location = new Point(20, 118),
            AutoSize = true,
            Checked = Config.PinShadow,
            Enabled = false
        };
        Controls.Add(cbShadow);

        var cbHints = new CheckBox
        {
            Text = "显示气泡提示",
            Location = new Point(20, 148),
            AutoSize = true,
            Checked = Config.Hints
        };
        cbHints.CheckedChanged += (s, e) => { Config.Hints = cbHints.Checked; Config.Save(); };
        Controls.Add(cbHints);

        Controls.Add(new Label
        {
            Text = "最近捕获保留张数：",
            Location = new Point(20, 182),
            AutoSize = true
        });
        var num = new NumericUpDown
        {
            Location = new Point(150, 178),
            Width = 70,
            Minimum = 10,
            Maximum = 500,
            Value = Math.Clamp(Config.HistoryMax, 10, 500)
        };
        num.ValueChanged += (s, e) => { Config.HistoryMax = (int)num.Value; Config.Save(); Config.Prune(); };
        Controls.Add(num);

        var hotkeyBox = new GroupBox
        {
            Text = "全局快捷键",
            Location = new Point(20, 212),
            Size = new Size(420, 110)
        };
        hotkeyBox.Controls.Add(new Label
        {
            Text = "F1            截屏\nCtrl + F1     截屏并自动复制\nF3            贴图（剪贴板）\nCtrl+Shift+P  四点透视校正",
            Location = new Point(12, 20),
            AutoSize = true,
            Font = new Font("Consolas", 9.5f)
        });
        Controls.Add(hotkeyBox);

        var btnFolder = new Button
        {
            Text = "打开历史文件夹",
            Location = new Point(20, 336),
            Size = new Size(140, 30)
        };
        btnFolder.Click += (s, e) =>
        {
            try { Process.Start(new ProcessStartInfo("explorer.exe", "\"" + Config.HistoryDir + "\"") { UseShellExecute = true }); }
            catch (Exception) { }
        };
        Controls.Add(btnFolder);

        var btnClose = new Button
        {
            Text = "关闭",
            Location = new Point(360, 336),
            Size = new Size(80, 30),
            DialogResult = DialogResult.OK
        };
        Controls.Add(btnClose);
        AcceptButton = btnClose;
    }
}