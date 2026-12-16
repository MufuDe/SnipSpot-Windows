using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Text;
using Windows.Media.Ocr;

namespace SnipSpot;

/// <summary>
/// 一键自检：录屏能不能出片、OCR 语言包在不在、麦克风/系统声有没有、屏幕和 DPI 什么样、
/// 最近有没有崩过。结果可以直接复制成文本发回来，不用再靠"我这儿好的"互相猜。
/// </summary>
static class Diagnostic
{
    public static void Run()
    {
        var form = new DiagnosticForm();
        form.Show();
        form.Begin();
    }

    /// <summary>在后台线程跑全部检查，每完成一条通过 sink 回报</summary>
    public static void RunAll(Action<string> sink, Action done)
    {
        Task.Run(() =>
        {
            void Line(string s) { try { sink(s); } catch (Exception) { } }

            try
            {
                Line("==== SnipSpot 自检 · " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " ====");
                Line("");

                Environment_(Line);
                Line("");
                Screens(Line);
                Line("");
                VideoEncode(Line);
                Line("");
                AudioDevices(Line);
                Line("");
                Ocr(Line);
                Line("");
                RecentCrash(Line);
                Line("");
                Line("==== 自检结束 ====");
            }
            catch (Exception ex)
            {
                Line("自检本身出错：" + ex.Message);
            }
            finally
            {
                try { done?.Invoke(); } catch (Exception) { }
            }
        });
    }

    // ---------- 1. 环境 ----------

    static void Environment_(Action<string> line)
    {
        line("【环境】");
        line("  版本：" + AppInfo.Version);
        line("  系统：" + RuntimeInformation.OSDescription);
        line("  架构：" + RuntimeInformation.ProcessArchitecture + "（系统 " + RuntimeInformation.OSArchitecture + "）");
        line("  运行时：" + RuntimeInformation.FrameworkDescription);
        line("  配置目录：" + Config.Dir);
        line("  崩溃日志：" + CrashLog.FilePath +
             (File.Exists(CrashLog.FilePath) ? "（已存在）" : "（还没有）"));
    }

    // ---------- 2. 屏幕与 DPI ----------

    [DllImport("shcore.dll")]
    static extern int GetDpiForMonitor(IntPtr hmonitor, int dpiType, out uint dpiX, out uint dpiY);

    [DllImport("user32.dll")]
    static extern IntPtr MonitorFromPoint(POINT pt, uint flags);

    [StructLayout(LayoutKind.Sequential)]
    struct POINT { public int X, Y; public POINT(int x, int y) { X = x; Y = y; } }

    static void Screens(Action<string> line)
    {
        line("【屏幕】");
        var vs = Native.VirtualScreen;
        line("  虚拟桌面：" + vs.X + "," + vs.Y + " · " + vs.Width + "×" + vs.Height);

        foreach (var s in Screen.AllScreens)
        {
            string dpi = "?";
            try
            {
                var mon = MonitorFromPoint(new POINT(s.Bounds.Left + s.Bounds.Width / 2,
                                                     s.Bounds.Top + s.Bounds.Height / 2), 2);
                if (GetDpiForMonitor(mon, 0, out var dx, out _) == 0)
                    dpi = (dx * 100 / 96) + "%（" + dx + " dpi）";
            }
            catch (Exception) { }
            line("  " + (s.Primary ? "主屏 " : "副屏 ") + s.Bounds.X + "," + s.Bounds.Y + " · " +
                 s.Bounds.Width + "×" + s.Bounds.Height + " · 工作区 " +
                 s.WorkingArea.Width + "×" + s.WorkingArea.Height + " · 缩放 " + dpi);
        }
    }

    // ---------- 3. 视频编码链路（真的去建一次 MP4 写入器） ----------

    static void VideoEncode(Action<string> line)
    {
        line("【录屏 · 视频编码】");
        string tmp = Path.Combine(Path.GetTempPath(), "snipspot-diag-" + Guid.NewGuid().ToString("N") + ".mp4");
        Mp4Writer w = null;
        try
        {
            w = new Mp4Writer(tmp, 320, 240, 30, false);
            var frame = new byte[320 * 240 * 4];
            for (int i = 0; i < 3; i++) w.WriteFrame(frame, i * 333_333L, 333_333L);
            w.Close();
            w.Dispose();
            w = null;
            long size = new FileInfo(tmp).Length;
            line("  结果：可用（H.264 编码器正常），试写 3 帧得到 " + size + " 字节");
        }
        catch (Exception ex)
        {
            line("  结果：不可用 —— " + ex.Message);
            line("  说明：Win10/11 正常自带 H.264 编码器；如果是 N 版系统，需要装「Media Feature Pack」");
        }
        finally
        {
            try { w?.Abort(); } catch (Exception) { }
            try { w?.Dispose(); } catch (Exception) { }
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch (Exception) { }
        }

        // 备用编码器（MJPEG AVI）也试一次：MF 挂了的话录制会自动走这条路
        string tmpAvi = Path.Combine(Path.GetTempPath(), "snipspot-diag-" + Guid.NewGuid().ToString("N") + ".avi");
        AviMjpegWriter a = null;
        try
        {
            a = new AviMjpegWriter(tmpAvi, 320, 240, 30, false);
            var frame2 = new byte[320 * 240 * 4];
            for (int i = 0; i < 3; i++) a.WriteFrame(frame2, i * 333_333L, 333_333L);
            a.Close();
            a.Dispose();
            a = null;
            line("  备用编码（MJPEG AVI）：可用，试写 3 帧得到 " + new FileInfo(tmpAvi).Length + " 字节");
        }
        catch (Exception ex)
        {
            line("  备用编码（MJPEG AVI）：不可用 —— " + ex.Message);
        }
        finally
        {
            try { a?.Abort(); } catch (Exception) { }
            try { a?.Dispose(); } catch (Exception) { }
            try { if (File.Exists(tmpAvi)) File.Delete(tmpAvi); } catch (Exception) { }
        }
    }

    // ---------- 4. 声音设备 ----------

    [DllImport("winmm.dll")]
    static extern int waveInGetNumDevs();

    static void AudioDevices(Action<string> line)
    {
        line("【录屏 · 声音】");
        int n = -1;
        try { n = waveInGetNumDevs(); } catch (Exception) { }
        line("  麦克风设备数：" + (n < 0 ? "查询失败" : n.ToString()) +
             (n == 0 ? "（系统里没有输入设备，或驱动没装）" : ""));

        // 系统声音（WASAPI 环回）：真起一次再立刻关掉
        SystemAudioCapture cap = null;
        try
        {
            cap = new SystemAudioCapture(() => true);
            if (cap.Start()) line("  系统声音（环回）：可用");
            else line("  系统声音（环回）：不可用 —— " + cap.Error);
        }
        catch (Exception ex)
        {
            line("  系统声音（环回）：不可用 —— " + ex.Message);
        }
        finally
        {
            try { cap?.Dispose(); } catch (Exception) { }
        }
    }

    // ---------- 5. OCR ----------

    static void Ocr(Action<string> line)
    {
        line("【OCR】");
        try
        {
            var langs = OcrEngine.AvailableRecognizerLanguages;
            var names = new List<string>();
            foreach (var l in langs) names.Add(l.LanguageTag);
            line("  可用语言包：" + (names.Count == 0 ? "（一个都没有）" : string.Join(", ", names)));
        }
        catch (Exception ex)
        {
            line("  可用语言包：查询失败 —— " + ex.Message);
        }

        try
        {
            var engine = OcrEngine.TryCreateFromUserProfileLanguages()
                         ?? OcrEngine.TryCreateFromLanguage(new Windows.Globalization.Language("zh-Hans-CN"))
                         ?? OcrEngine.TryCreateFromLanguage(new Windows.Globalization.Language("en-US"));
            line("  引擎：" + (engine == null ? "创建失败（缺「光学字符识别」可选功能）"
                                             : "OK · " + engine.RecognizerLanguage.LanguageTag));
        }
        catch (Exception ex)
        {
            line("  引擎：创建失败 —— " + ex.Message);
        }

        // 真跑一遍：画一张带字的白底图，走和用户完全相同的 RecognizeAsync
        try
        {
            using var bmp = new Bitmap(520, 140);
            using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.White);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using var f = new Font("Microsoft YaHei UI", 28f, FontStyle.Bold);
                g.DrawString("SnipSpot 自检 OCR 123", f, Brushes.Black, new PointF(16, 44));
            }
            var text = OcrTool.RecognizeAsync(bmp).GetAwaiter().GetResult();
            text = (text ?? "").Replace("\r", "").Replace("\n", " ").Trim();
            line(text.Length > 0 ? "  实测：识别到「" + text + "」"
                                 : "  实测：没识别出内容（引擎在，但认不出字）");
        }
        catch (Exception ex)
        {
            line("  实测：失败 —— " + ex.GetType().Name + "：" + ex.Message);
        }
    }

    // ---------- 6. 最近的崩溃 ----------

    static void RecentCrash(Action<string> line)
    {
        line("【崩溃记录】");
        try
        {
            if (!File.Exists(CrashLog.FilePath))
            {
                line("  没有崩溃日志（说明 0.13.9 之后没崩过）");
                return;
            }
            var all = File.ReadAllLines(CrashLog.FilePath);
            int start = -1;
            for (int i = all.Length - 1; i >= 0; i--)
                if (all[i].StartsWith("===")) { start = i; break; }
            if (start < 0) start = Math.Max(0, all.Length - 20);

            line("  日志大小：" + new FileInfo(CrashLog.FilePath).Length + " 字节，共 " + all.Length + " 行");
            line("  最近一条：");
            int take = 0;
            for (int i = start; i < all.Length && take < 12; i++, take++)
                line("    " + all[i]);
            if (all.Length - start > 12) line("    ……（更多内容见日志文件）");
        }
        catch (Exception ex)
        {
            line("  读取失败：" + ex.Message);
        }
    }
}

/// <summary>自检结果窗：边跑边出结果，能复制、能另存</summary>
class DiagnosticForm : Form
{
    readonly TextBox box;
    readonly Label status;
    readonly Button rerun;

    public DiagnosticForm()
    {
        Text = "SnipSpot 自检";
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(680, 520);
        Font = new Font("Microsoft YaHei UI", 9f);
        TopMost = true;
        BackColor = DarkUi.WinBg;

        status = new Label
        {
            Location = new Point(14, 12),
            AutoSize = true,
            Text = "正在自检…",
            ForeColor = DarkUi.MutedFg
        };
        Controls.Add(status);

        box = new TextBox
        {
            Location = new Point(14, 38),
            Size = new Size(652, 424),
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Both,
            WordWrap = false,
            Font = new Font("Consolas", 9.5f),
            BackColor = Color.FromArgb(22, 23, 27),
            ForeColor = DarkUi.TextFg,
            BorderStyle = BorderStyle.FixedSingle
        };
        Controls.Add(box);

        rerun = new Button
        {
            Text = "重新自检",
            Location = new Point(14, 474),
            Size = new Size(110, 32)
        };
        rerun.Click += (s, e) => Begin();
        Controls.Add(rerun);

        var copy = new Button
        {
            Text = "复制全部",
            Location = new Point(134, 474),
            Size = new Size(110, 32)
        };
        copy.Click += (s, e) => Copy();
        Controls.Add(copy);

        var save = new Button
        {
            Text = "另存为…",
            Location = new Point(254, 474),
            Size = new Size(110, 32)
        };
        save.Click += (s, e) => SaveAs();
        Controls.Add(save);

        var close = new Button
        {
            Text = "关闭",
            Location = new Point(556, 474),
            Size = new Size(110, 32)
        };
        close.Click += (s, e) => Close();
        Controls.Add(close);

        KeyPreview = true;
        KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) Close(); };

        DarkUi.Apply(this);
    }

    public void Begin()
    {
        box.Text = "";
        status.Text = "正在自检…（会真起一次编码器和系统声音，大约几秒）";
        rerun.Enabled = false;
        Diagnostic.RunAll(Append, () =>
        {
            try
            {
                if (IsDisposed) return;
                BeginInvoke(new Action(() =>
                {
                    status.Text = "自检完成 · 有问题就把上面的内容复制给我";
                    rerun.Enabled = true;
                }));
            }
            catch (Exception) { }
        });
    }

    void Append(string line)
    {
        try
        {
            if (IsDisposed) return;
            if (InvokeRequired)
            {
                try { BeginInvoke(new Action(() => Append(line))); } catch (Exception) { }
                return;
            }
            box.AppendText(line + "\r\n");
        }
        catch (Exception) { }
    }

    void Copy()
    {
        for (int i = 0; i < 5; i++)
        {
            try
            {
                Clipboard.SetText(box.Text);
                status.Text = "已复制到剪贴板";
                return;
            }
            catch (Exception) { Thread.Sleep(30); }
        }
        status.Text = "剪贴板被占用，稍后再试";
    }

    void SaveAs()
    {
        using var dlg = new SaveFileDialog
        {
            FileName = "snipspot-诊断-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".txt",
            Filter = "文本文件|*.txt|所有文件|*.*"
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            File.WriteAllText(dlg.FileName, box.Text, Encoding.UTF8);
            status.Text = "已保存：" + dlg.FileName;
        }
        catch (Exception ex)
        {
            status.Text = "保存失败：" + ex.Message;
        }
    }
}