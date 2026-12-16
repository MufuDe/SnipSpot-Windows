namespace SnipSpot;

/// <summary>
/// 录制启动失败的对话框。
/// 之前是一句 MessageBox「录制失败：xxx」，用户既看不到原因全貌，也拿不到日志，
/// 只能再回来说「录不了」——来回好几轮。这里把三段东西一次摆出来：
///   ① 结论（能看懂的一句话）② 细节（哪个阶段失败、HRESULT）③ 日志尾巴
/// 并且给「复制诊断信息」，一条消息就能把该给的信息给全。
/// </summary>
class RecordFailForm : Form
{
    readonly string headline;
    readonly string detail;
    readonly string all;
    readonly Label tips;

    public RecordFailForm(string headline, string detail, string logTail)
    {
        this.headline = headline;
        this.detail = detail;

        Text = "SnipSpot 录制";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(660, 470);
        Font = new Font("Microsoft YaHei UI", 9f);
        BackColor = DarkUi.WinBg;
        KeyPreview = true;

        var ico = new Label
        {
            Text = "!",
            Location = new Point(20, 16),
            Size = new Size(26, 26),
            TextAlign = ContentAlignment.MiddleCenter,
            Font = new Font("Microsoft YaHei UI", 13f, FontStyle.Bold),
            ForeColor = Color.FromArgb(255, 196, 84)
        };
        Controls.Add(ico);

        var title = new Label
        {
            Text = "录制没能启动",
            Location = new Point(52, 18),
            AutoSize = true,
            Font = new Font("Microsoft YaHei UI", 12f, FontStyle.Bold)
        };
        Controls.Add(title);

        var sub = new Label
        {
            Text = headline,
            Location = new Point(52, 48),
            Size = new Size(586, 40),
            ForeColor = DarkUi.LabelFg
        };
        Controls.Add(sub);

        var box = new TextBox
        {
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Vertical,
            WordWrap = false,
            Location = new Point(20, 96),
            Size = new Size(620, 300),
            Font = new Font("Consolas", 9.5f),
            BackColor = Color.FromArgb(24, 25, 29),
            ForeColor = DarkUi.MutedFg,
            BorderStyle = BorderStyle.FixedSingle,
            Text = Build()
        };
        all = box.Text;
        Controls.Add(box);

        tips = new Label
        {
            Text = "这段内容可以直接复制给作者   ·   日志：" + CrashLog.FilePath,
            Location = new Point(20, 402),
            Size = new Size(620, 20),
            AutoEllipsis = true,
            ForeColor = Color.FromArgb(120, 122, 130)
        };
        Controls.Add(tips);

        var bx = 20;
        bx = AddButton("复制诊断信息", bx, Color.FromArgb(10, 132, 255), () =>
        {
            try
            {
                Clipboard.SetText(all);
                tips.Text = "已复制到剪贴板";
            }
            catch (Exception) { }
        });
        bx = AddButton("打开日志", bx, Color.FromArgb(62, 64, 70), () =>
        {
            try
            {
                if (File.Exists(CrashLog.FilePath))
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(CrashLog.FilePath) { UseShellExecute = true });
                else
                    tips.Text = "还没有日志文件（说明不是异常崩的，是主动报的错）";
            }
            catch (Exception) { }
        });
        bx = AddButton("跑一次自检", bx, Color.FromArgb(62, 64, 70), () =>
        {
            // 自检会真起一次编码器和系统声音，跑完那个窗里有「复制诊断包」，
            // 打包出来的内容比这个框更全（连编码器/OCR/声音设备都一起验过）
            try
            {
                Diagnostic.Run();
                tips.Text = "自检窗已打开，跑完点它底部的「复制诊断包」";
            }
            catch (Exception) { }
        });
        bx = AddButton("打开保存目录", bx, Color.FromArgb(62, 64, 70), () =>
        {
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
                    "explorer.exe", "\"" + Recorder.VideosDir + "\"") { UseShellExecute = true });
            }
            catch (Exception) { }
        });
        AddButton("关闭", Math.Max(bx, 560), Color.FromArgb(62, 64, 70), Close);

        AcceptButton = null;
        KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) Close(); };

        DarkUi.Apply(this);
        title.ForeColor = DarkUi.TextFg;
    }

    string Build()
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine("【结论】");
        sb.AppendLine(headline);
        sb.AppendLine();
        sb.AppendLine("【细节】");
        sb.AppendLine(detail);
        sb.AppendLine();
        sb.AppendLine("【环境】");
        sb.Append(CrashLog.Env());
        var tail = CrashLog.Tail(30);
        if (!string.IsNullOrWhiteSpace(tail))
        {
            sb.AppendLine();
            sb.AppendLine("【日志最后 30 行】");
            sb.Append(tail);
        }
        return sb.ToString();
    }

    int AddButton(string text, int x, Color back, Action onClick)
    {
        var b = new Button
        {
            Text = text,
            Location = new Point(x, 428),
            Size = new Size(text.Length > 5 ? 108 : 84, 28),
            BackColor = back,
            ForeColor = Color.White,
            FlatStyle = FlatStyle.Flat
        };
        b.FlatAppearance.BorderSize = 0;
        b.Click += (s, e) => onClick();
        Controls.Add(b);
        return x + b.Width + 8;
    }

    /// <summary>静态入口：任何地方报录制失败都走这里</summary>
    public static void Show(string headline, string detail)
    {
        try { new RecordFailForm(headline, detail, CrashLog.Tail(30)).ShowDialog(); }
        catch (Exception)
        {
            MessageBox.Show("录制失败：" + headline + "\r\n\r\n" + detail, "SnipSpot 录制");
        }
    }
}