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
        ClientSize = new Size(520, 800);
        Font = new Font("Microsoft YaHei UI", 9f);
        BackColor = DarkUi.WinBg;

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
            Text = "版本 0.13.40 · 作者 MufuDe · github.com/MufuDe/SnipSpot",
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
            Text = "贴图默认带阴影（单张贴图右键可单独改）",
            Location = new Point(20, 118),
            AutoSize = true,
            Checked = Config.PinShadow
        };
        cbShadow.CheckedChanged += (s2, e2) =>
        {
            Config.PinShadow = cbShadow.Checked;
            Config.Save();
            PinForm.RefreshGlobalShadow();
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

        Controls.Add(new Label
        {
            Text = "截屏前等待：",
            Location = new Point(250, 182),
            AutoSize = true
        });
        var delay = new ComboBox
        {
            Location = new Point(340, 178),
            Width = 100,
            DropDownStyle = ComboBoxStyle.DropDownList
        };
        delay.Items.AddRange(new object[] { "不等待", "3 秒", "5 秒", "10 秒", "30 秒" });
        var delayValues = new[] { 0, 3, 5, 10, 30 };
        int di = Array.IndexOf(delayValues, Config.CaptureDelay);
        delay.SelectedIndex = di >= 0 ? di : 0;
        delay.SelectedIndexChanged += (s2, e2) =>
        {
            Config.CaptureDelay = delayValues[Math.Max(0, delay.SelectedIndex)];
            Config.Save();
        };
        Controls.Add(delay);

        Controls.Add(new Label
        {
            Text = "截屏工具栏大小：",
            Location = new Point(20, 214),
            AutoSize = true
        });
        var scale = new ComboBox
        {
            Location = new Point(150, 210),
            Width = 120,
            DropDownStyle = ComboBoxStyle.DropDownList
        };
        var scaleValues = new[] { 0.85f, 1.0f, 1.15f, 1.3f };
        scale.Items.AddRange(new object[] { "小", "标准", "大", "特大" });
        int si = 1;
        float bs = 9f;
        for (int i = 0; i < scaleValues.Length; i++)
            if (Math.Abs(scaleValues[i] - Config.ToolbarScale) < bs) { si = i; bs = Math.Abs(scaleValues[i] - Config.ToolbarScale); }
        scale.SelectedIndex = si;
        scale.SelectedIndexChanged += (s2, e2) =>
        {
            Config.ToolbarScale = scaleValues[Math.Max(0, scale.SelectedIndex)];
            Config.Save();
        };
        Controls.Add(scale);
        Controls.Add(new Label
        {
            Text = "（高分屏上工具栏偏小时调大一级）",
            Location = new Point(276, 214),
            AutoSize = true,
            ForeColor = Color.DimGray
        });

        var btnClear = new Button
        {
            Text = "清空截屏历史",
            Location = new Point(20, 246),
            Size = new Size(130, 28)
        };
        btnClear.Click += (s2, e2) =>
        {
            if (MessageBox.Show("确定删除历史目录里的全部截图吗？", "清空截屏历史",
                    MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) != DialogResult.OK) return;
            int n = 0;
            try
            {
                foreach (var f in new DirectoryInfo(Config.HistoryDir).GetFiles("*.png"))
                {
                    try { f.Delete(); n++; } catch (Exception) { }
                }
            }
            catch (Exception) { }
            Config.ClearOriginals();
            Config.Recents.Clear();
            Config.Save();
            MessageBox.Show("已删除 " + n + " 张。", "SnipSpot", MessageBoxButtons.OK, MessageBoxIcon.Information);
        };
        Controls.Add(btnClear);

        var hotkeyBox = new GroupBox
        {
            Text = "全局快捷键",
            Location = new Point(20, 286),
            Size = new Size(430, 150)
        };
        hotkeyBox.Controls.Add(new Label
        {
            Text = "F1              截屏\nCtrl + F1       截屏并自动复制\nShift + F1      自定义截屏（直接另存为）\nAlt + F1        捕获上次区域\nF3              贴图（剪贴板）\nShift + F3      隐藏 / 显示所有贴图\nCtrl + F3       切换到另一贴图组\nCtrl+Shift+S    滚动截屏\nCtrl+Shift+P    四点透视校正\nCtrl+Shift+T    识别文字与二维码\nCtrl+Shift+R    录制区域",
            Location = new Point(12, 20),
            AutoSize = true,
            Font = new Font("Consolas", 9.5f)
        });
        Controls.Add(hotkeyBox);

        var cbNoHotkey = new CheckBox
        {
            Text = "禁用全部全局快捷键（别的软件冲突时临时用）",
            Location = new Point(28, 446),
            AutoSize = true,
            Checked = Config.DisableHotkeys
        };
        cbNoHotkey.CheckedChanged += (s2, e2) =>
        {
            Config.DisableHotkeys = cbNoHotkey.Checked;
            Config.Save();
            TrayContext.ApplyHotKeys();
        };
        Controls.Add(cbNoHotkey);

        // 录制分组
        var recBox = new GroupBox
        {
            Text = "录制",
            Location = new Point(20, 472),
            Size = new Size(430, 152)
        };
        var cbMic = new CheckBox
        {
            Text = "录麦克风声音",
            Location = new Point(14, 24),
            AutoSize = true,
            Checked = Config.RecordMic
        };
        cbMic.CheckedChanged += (s2, e2) => { Config.RecordMic = cbMic.Checked; Config.Save(); };
        recBox.Controls.Add(cbMic);

        var cbSys = new CheckBox
        {
            Text = "录系统声音（电脑里放的声音）",
            Location = new Point(14, 50),
            AutoSize = true,
            Checked = Config.RecordSystem
        };
        cbSys.CheckedChanged += (s2, e2) => { Config.RecordSystem = cbSys.Checked; Config.Save(); };
        recBox.Controls.Add(cbSys);

        var cbCd = new CheckBox
        {
            Text = "录制前 3 秒倒计时",
            Location = new Point(240, 24),
            AutoSize = true,
            Checked = Config.RecordCountdown
        };
        cbCd.CheckedChanged += (s2, e2) => { Config.RecordCountdown = cbCd.Checked; Config.Save(); };
        recBox.Controls.Add(cbCd);

        // 保存位置：默认 视频\SnipSpot，可以改成任意目录
        var lblDir = new Label
        {
            Text = "",
            Location = new Point(14, 80),
            Size = new Size(300, 20),
            AutoEllipsis = true
        };
        var btnPickDir = new Button
        {
            Text = "更改…",
            Location = new Point(320, 78),
            Size = new Size(56, 24)
        };
        var btnDirDefault = new Button
        {
            Text = "默认",
            Location = new Point(380, 78),
            Size = new Size(42, 24)
        };
        Action refreshDir = () =>
        {
            var custom = (Config.RecordDir ?? "").Trim();
            lblDir.Text = "保存到：" + (custom.Length > 0 ? custom : Recorder.DefaultVideosDir + "（默认）");
            btnDirDefault.Enabled = custom.Length > 0;
        };
        btnPickDir.Click += (s2, e2) =>
        {
            using var dlg = new FolderBrowserDialog
            {
                Description = "选择录屏保存到哪个文件夹",
                UseDescriptionForTitle = true,
                SelectedPath = Recorder.VideosDir,
                ShowNewFolderButton = true
            };
            if (dlg.ShowDialog(this) != DialogResult.OK) return;
            Config.RecordDir = dlg.SelectedPath;
            Config.Save();
            refreshDir();
        };
        btnDirDefault.Click += (s2, e2) =>
        {
            Config.RecordDir = "";
            Config.Save();
            refreshDir();
        };
        var btnOpenDir = new Button
        {
            Text = "打开",
            Location = new Point(14, 108),
            Size = new Size(56, 24)
        };
        btnOpenDir.Click += (s2, e2) =>
        {
            try { Process.Start(new ProcessStartInfo("explorer.exe", "\"" + Recorder.VideosDir + "\"") { UseShellExecute = true }); }
            catch (Exception) { }
        };
        refreshDir();
        recBox.Controls.Add(lblDir);
        recBox.Controls.Add(btnPickDir);
        recBox.Controls.Add(btnDirDefault);
        recBox.Controls.Add(btnOpenDir);
        Controls.Add(recBox);

        var cbSaveDir = new CheckBox
        {
            Text = "保存对话框记住上次的位置（关掉则每次从默认目录开始）",
            Location = new Point(20, 632),
            AutoSize = true,
            Checked = Config.RememberSaveDir
        };
        cbSaveDir.CheckedChanged += (s2, e2) => { Config.RememberSaveDir = cbSaveDir.Checked; Config.Save(); };
        Controls.Add(cbSaveDir);

        var cbKeepOriginals = new CheckBox
        {
            Text = "原图备份永久保留（不跟历史裁剪一起清）",
            Location = new Point(20, 658),
            AutoSize = true,
            Checked = Config.KeepOriginals
        };
        cbKeepOriginals.CheckedChanged += (s2, e2) => { Config.KeepOriginals = cbKeepOriginals.Checked; Config.Save(); };
        Controls.Add(cbKeepOriginals);
        var lblOriginalsNote = new Label
        {
            Text = "标注前的原图存在 history\\原始\\，默认跟历史条数一起裁剪",
            Location = new Point(38, 682),
            AutoSize = true,
            ForeColor = DarkUi.MutedFg
        };
        Controls.Add(lblOriginalsNote);

        var btnFolder = new Button
        {
            Text = "打开历史文件夹",
            Location = new Point(20, 730),
            Size = new Size(130, 30)
        };
        btnFolder.Click += (s, e) =>
        {
            try { Process.Start(new ProcessStartInfo("explorer.exe", "\"" + Config.HistoryDir + "\"") { UseShellExecute = true }); }
            catch (Exception) { }
        };
        Controls.Add(btnFolder);

        var btnOriginals = new Button
        {
            Text = "打开原图备份",
            Location = new Point(158, 730),
            Size = new Size(130, 30)
        };
        btnOriginals.Click += (s, e) =>
        {
            try
            {
                Directory.CreateDirectory(Config.OriginalsDir);
                Process.Start(new ProcessStartInfo("explorer.exe", "\"" + Config.OriginalsDir + "\"") { UseShellExecute = true });
            }
            catch (Exception) { }
        };
        Controls.Add(btnOriginals);

        var btnMenu = new Button
        {
            Text = "菜单显示…",
            Location = new Point(296, 730),
            Size = new Size(110, 30)
        };
        btnMenu.Click += (s, e) => { using var f = new MenuSettingsForm(); f.ShowDialog(this); };
        Controls.Add(btnMenu);

        var btnClose = new Button
        {
            Text = "关闭",
            Location = new Point(414, 730),
            Size = new Size(86, 30),
            DialogResult = DialogResult.OK
        };
        // 这个窗是 Show() 打开的（不是 ShowDialog），DialogResult 不会自己关窗，得显式 Close
        btnClose.Click += (s, e) => Close();
        Controls.Add(btnClose);
        AcceptButton = btnClose;

        DarkUi.Apply(this);
        title.ForeColor = DarkUi.TextFg;
    }
}