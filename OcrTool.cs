using System.Drawing.Imaging;
using System.Windows.Forms;
using System.Runtime.InteropServices;
using System.Text;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using ZXing;
using ZXing.Common;

namespace SnipSpot;

/// <summary>识别文字（Windows 自带 OCR）与二维码（ZXing 纯托管解码）</summary>
static class OcrTool
{
    /// <summary>模拟的入口：框一块区域，识别完弹结果窗</summary>
    public static void Start()
    {
        if (CaptureForm.Open.Count > 0) return;
        CaptureForm.PresetAbsolute = Rectangle.Empty;
        CaptureForm.OneShotCopy = false;
        CaptureForm.OneShotSave = false;
        CaptureForm.Toast = null;
        CaptureForm.HandoffHint = "单击高亮窗口即识别文字 / 二维码 · 按住拖动可自由框选 · Tab 切换模式 · Esc 取消";
        CaptureForm.OnCommit = (bmp, region) =>
        {
            try { Run(bmp); }
            catch (Exception ex)
            {
                MessageBox.Show("识别窗打不开：" + ex.Message, "SnipSpot OCR",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        };
        CaptureForm.BeginOnAllScreens();
    }

    static void Run(Bitmap bmp)
    {
        // 交给后台任务前先把像素拷一份：调用方随后可能把原图收掉
        Bitmap copy;
        try { copy = new Bitmap(bmp); }
        catch (Exception ex)
        {
            CrashLog.Report("OCR 复制图像", ex, true);
            return;
        }

        var form = new OcrResultForm();
        form.Show();
        form.SetStatus("正在识别…");

        Task.Run(async () =>
        {
            string qr = null;
            try { qr = DecodeQr(copy); } catch (Exception) { }

            string text = null;
            string error = null;
            try { text = await RecognizeAsync(copy); }
            catch (Exception ex) { error = ex.Message ?? "识别失败"; }
            finally { try { copy.Dispose(); } catch (Exception) { } }

            // 用户可能已经关掉结果窗，此时任何 UI 交互都会抛 ObjectDisposedException
            try
            {
                if (!form.IsDisposed && !form.Disposing) form.SetResult(qr, text, error);
            }
            catch (ObjectDisposedException) { }
            catch (InvalidOperationException) { }
        });
    }

    // ---------- 二维码 ----------

    static string DecodeQr(Bitmap bmp)
    {
        var bytes = ToRgb24(bmp);
        var source = new RGBLuminanceSource(bytes, bmp.Width, bmp.Height, RGBLuminanceSource.BitmapFormat.RGB24);
        var reader = new BarcodeReaderGeneric
        {
            Options = new DecodingOptions
            {
                TryHarder = true,
                PossibleFormats = new[] { BarcodeFormat.QR_CODE, BarcodeFormat.DATA_MATRIX, BarcodeFormat.AZTEC }
            }
        };
        var result = reader.Decode(source);
        return result?.Text;
    }

    static byte[] ToRgb24(Bitmap src)
    {
        using var tmp = new Bitmap(src.Width, src.Height, PixelFormat.Format24bppRgb);
        using (var g = Graphics.FromImage(tmp))
            g.DrawImage(src, new Rectangle(0, 0, src.Width, src.Height));
        var data = tmp.LockBits(new Rectangle(0, 0, tmp.Width, tmp.Height),
                                ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
        try
        {
            var bytes = new byte[data.Stride * tmp.Height];
            Marshal.Copy(data.Scan0, bytes, 0, bytes.Length);
            return bytes;
        }
        finally { tmp.UnlockBits(data); }
    }

    // ---------- 文字 ----------

    /// <summary>用系统自带的 Windows.Media.Ocr 识别，按行返回</summary>
    public static async Task<string> RecognizeAsync(Bitmap bmp)
    {
        // 送进引擎前统一「洗」一遍：去 alpha → 按需缩放 → 24bpp 白底。
        // 这一步很关键：GDI+ 的 32bppArgb 图直接转 PNG 会带 alpha，解码成 SoftwareBitmap 后
        // 是预乘 alpha 的 Bgra8，OCR 拿到半透明/预乘过的像素会认错字（中文尤其明显）。
        Bitmap prepared = null;
        try
        {
            prepared = Prepare(bmp);

            using var stream = new Windows.Storage.Streams.InMemoryRandomAccessStream();

            // 注意：AsStreamForWrite() 拿到的 Stream 一旦 Dispose，底层的 InMemoryRandomAccessStream
            // 也一起被关掉，后面再 Seek/建 decoder 就是 "Cannot access a disposed object."。
            // 所以这里自己写字节，全程只管一个 stream 的生命周期。
            byte[] png;
            using (var ms = new System.IO.MemoryStream())
            {
                prepared.Save(ms, ImageFormat.Png);
                png = ms.ToArray();
            }

            var writer = new Windows.Storage.Streams.DataWriter(stream);
            writer.WriteBytes(png);
            await writer.StoreAsync();
            writer.DetachStream();
            writer.Dispose();

            stream.Seek(0);
            var decoder = await BitmapDecoder.CreateAsync(stream);

            var engine = OcrEngine.TryCreateFromUserProfileLanguages();
            if (engine == null) engine = OcrEngine.TryCreateFromLanguage(new Windows.Globalization.Language("zh-Hans-CN"));
            if (engine == null) engine = OcrEngine.TryCreateFromLanguage(new Windows.Globalization.Language("en-US"));
            if (engine == null) throw new InvalidOperationException("系统里没有可用的 OCR 语言包（设置 → 时间和语言 → 语言 → 添加中文/英文的“光学字符识别”可选功能）");

            var sb = new StringBuilder();
            // 明确要 Bgra8 + IgnoreAlpha：OCR 只认这个组合最稳
            using (var soft = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore))
            {
                var result = await engine.RecognizeAsync(soft);
                foreach (var line in result.Lines)
                {
                    if (sb.Length > 0) sb.Append('\n');
                    sb.Append(Tidy(line.Text));
                }
            }
            return sb.ToString();
        }
        finally
        {
            prepared?.Dispose();
        }
    }

    /// <summary>
    /// 把截图整理成「OCR 友好的图」：
    /// · 拍平到不透明白底（去掉 alpha 通道）；
    /// · 宽或高超过 4000px 的缩小；
    /// · 小图按最多 3 倍放大到长边约 1600px —— Windows OCR 对 10~14px 的小字识别很差，放大后准确率明显提升。
    /// </summary>
    static Bitmap Prepare(Bitmap bmp)
    {
        int w = bmp.Width, h = bmp.Height;
        double k = 1.0;
        int longSide = Math.Max(w, h);

        if (longSide > 4000) k = 4000.0 / longSide;                 // 太大：缩
        else if (longSide < 1600) k = Math.Min(3.0, 1600.0 / Math.Max(1, longSide));   // 太小：放大

        int nw = Math.Max(1, (int)Math.Round(w * k));
        int nh = Math.Max(1, (int)Math.Round(h * k));

        var dst = new Bitmap(nw, nh, PixelFormat.Format24bppRgb);
        using (var g = Graphics.FromImage(dst))
        {
            // 先铺白：源图里若有透明区域，不铺白会变成黑块，OCR 直接认错
            g.Clear(Color.White);
            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.HighQuality;
            g.DrawImage(bmp, new Rectangle(0, 0, nw, nh));
        }
        return dst;
    }

    /// <summary>
    /// Windows OCR 会在中文之间插空格（"普惠 金融"），一行行读下来中文就被切碎了。
    /// 这里把「挨着中文的空格」去掉；英文单词之间的空格保留。
    /// </summary>
    static string Tidy(string text)
    {
        if (string.IsNullOrEmpty(text)) return text;
        var sb = new StringBuilder(text.Length);
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c == ' ')
            {
                char prev = i > 0 ? text[i - 1] : ' ';
                char next = i + 1 < text.Length ? text[i + 1] : ' ';
                if (IsCjk(prev) || IsCjk(next)) continue;   // 中文旁边的空格直接丢
            }
            sb.Append(c);
        }
        return sb.ToString().Trim();
    }

    static bool IsCjk(char c) =>
        (c >= 0x4E00 && c <= 0x9FFF) ||    // 常用汉字
        (c >= 0x3400 && c <= 0x4DBF) ||    // 扩展 A
        (c >= 0x3000 && c <= 0x303F) ||    // 中文标点
        (c >= 0xFF00 && c <= 0xFFEF);      // 全角字符
}

/// <summary>识别结果窗</summary>
/// <summary>文本拼装：识别结果是一行一条，粘到别处常常想要整段</summary>
static class OcrText
{
    static bool IsLatinAlnum(char c) =>
        (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9');

    /// <summary>宽字符（中日韩），用来判断中英交界</summary>
    static bool IsWide(char c) => c > 0x2E80;

    const string SentenceEnd = "。！？!?…．.";
    const string Trailing = "」』”’）)】》〉";

    /// <summary>这段文字是不是刚说完一句（跳过 ” 」 ） 之类的收尾符号）</summary>
    static bool EndsSentence(string text)
    {
        for (int i = text.Length - 1; i >= 0; i--)
        {
            char c = text[i];
            if (Trailing.IndexOf(c) >= 0 || c == ' ') continue;
            return SentenceEnd.IndexOf(c) >= 0;
        }
        return false;
    }

    /// <summary>行首是列表标记（- • · 1. 1、 (1) ①…）：这种行本来就该各占一行</summary>
    static bool StartsListItem(string line)
    {
        if (line.Length == 0) return false;
        char first = line[0];
        if ("-•·*●○▪".IndexOf(first) >= 0) return true;
        if (first >= '\u2460' && first <= '\u2473') return true;   // ①②③…
        int i = 0;
        if (first == '(' || first == '（') i = 1;
        int ds = i;
        while (i < line.Length && line[i] >= '0' && line[i] <= '9') i++;
        int digits = i - ds;
        if (digits == 0 || digits > 3) return false;
        if (i >= line.Length) return false;
        return ".、)）．".IndexOf(line[i]) >= 0;
    }

    /// <summary>keep=true 原样按行；false 时中文直接拼、西文之间补空格、空行当段落分隔</summary>
    public static string Join(IList<string> lines, bool keep)
    {
        if (keep) return string.Join("\n", lines);

        var sb = new StringBuilder();
        foreach (var raw in lines)
        {
            var line = (raw ?? "").Trim();
            if (line.Length == 0)
            {
                if (sb.Length > 0 && sb[sb.Length - 1] != '\n') sb.Append('\n');
                continue;
            }
            if (sb.Length == 0 || sb[sb.Length - 1] == '\n')
            {
                sb.Append(line);
                continue;
            }
            // 上一行把话说完（句末标点），或这一行本身是列表项：断行
            if (EndsSentence(sb.ToString()) || StartsListItem(line))
            {
                sb.Append('\n').Append(line);
                continue;
            }
            char a = sb[sb.Length - 1], b = line[0];
            bool al = IsLatinAlnum(a), bl = IsLatinAlnum(b);
            if ((al && bl) || (al && IsWide(b)) || (IsWide(a) && bl)) sb.Append(' ');
            sb.Append(line);
        }
        while (sb.ToString().Contains("\n\n\n")) sb.Replace("\n\n\n", "\n\n");
        return sb.ToString();
    }
}

class OcrResultForm : Form
{
    readonly Label status;
    readonly TextBox box;
    readonly Button copy;
    readonly CheckBox keep;
    readonly CheckBox autoCopy;
    string qr;
    string rawText = "";

    public OcrResultForm()
    {
        Text = "SnipSpot 识别结果";
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(600, 420);
        MinimumSize = new Size(520, 340);
        Font = new Font("Microsoft YaHei UI", 9f);
        TopMost = true;

        status = new Label
        {
            Location = new Point(14, 12),
            AutoSize = true,
            Text = "正在识别…",
            ForeColor = Color.DimGray,
            Anchor = AnchorStyles.Top | AnchorStyles.Left
        };
        Controls.Add(status);

        box = new TextBox
        {
            Location = new Point(14, 36),
            Size = new Size(572, 330),
            Multiline = true,
            ScrollBars = ScrollBars.Vertical,
            WordWrap = true,
            Font = new Font("Microsoft YaHei UI", 10.5f),
            BackColor = Color.White,
            // 窗口能拉大，内容框跟着长
            Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right
        };
        Controls.Add(box);

        keep = new CheckBox
        {
            Text = "保留换行",
            Location = new Point(14, 381),
            Size = new Size(100, 24),
            Checked = Config.OcrKeepLineBreaks,
            Anchor = AnchorStyles.Bottom | AnchorStyles.Left
        };
        keep.CheckedChanged += (s, e) =>
        {
            Config.OcrKeepLineBreaks = keep.Checked;
            Config.Save();
            Rebuild();
        };
        Controls.Add(keep);

        autoCopy = new CheckBox
        {
            Text = "自动复制",
            Location = new Point(120, 381),
            Size = new Size(100, 24),
            Checked = Config.OcrAutoCopy,
            Anchor = AnchorStyles.Bottom | AnchorStyles.Left
        };
        autoCopy.CheckedChanged += (s, e) =>
        {
            Config.OcrAutoCopy = autoCopy.Checked;
            Config.Save();
        };
        Controls.Add(autoCopy);

        // 错框了不用关掉重来：收掉窗口直接回到框选
        var retry = new Button
        {
            Text = "重选区域",
            Location = new Point(226, 376),
            Size = new Size(90, 30),
            Anchor = AnchorStyles.Bottom | AnchorStyles.Left
        };
        retry.Click += (s, e) =>
        {
            Close();
            BeginInvoke(new Action(() =>
            {
                try { OcrTool.Start(); }
                catch (Exception ex) { CrashLog.Report("OCR 重选", ex, true); }
            }));
        };
        Controls.Add(retry);

        copy = new Button
        {
            Text = "复制全文",
            Location = new Point(340, 376),
            Size = new Size(100, 30),
            Anchor = AnchorStyles.Bottom | AnchorStyles.Right
        };
        copy.Click += (s, e) => CopyAll();
        Controls.Add(copy);

        var close = new Button
        {
            Text = "关闭",
            Location = new Point(450, 376),
            Size = new Size(100, 30),
            DialogResult = DialogResult.OK,
            Anchor = AnchorStyles.Bottom | AnchorStyles.Right
        };
        close.Click += (s, e) => Close();
        Controls.Add(close);
        AcceptButton = close;
        KeyPreview = true;

        // 位置和大小记住上次的（越界或太小就回落居中）
        var saved = Config.OcrPanelRect;
        if (saved.Width >= 360 && saved.Height >= 260 &&
            Screen.AllScreens.Any(sc => sc.WorkingArea.IntersectsWith(saved)))
        {
            StartPosition = FormStartPosition.Manual;
            Bounds = saved;
        }
        FormClosed += (s2, e2) =>
        {
            if (WindowState != FormWindowState.Minimized)
            {
                Config.OcrPanelRect = Bounds;
                Config.Save();
            }
        };
        KeyDown += (s, e) =>
        {
            if (e.KeyCode == Keys.Escape) Close();
            else if (e.Control && e.KeyCode == Keys.C && box.SelectionLength == 0) { CopyAll(); e.SuppressKeyPress = true; }
        };
    }

    public void SetStatus(string text)
    {
        if (IsDisposed || Disposing || status.IsDisposed) return;
        try { status.Text = text; }
        catch (ObjectDisposedException) { }
    }

    public void SetResult(string qrText, string text, string error)
    {
        if (IsDisposed || Disposing) return;
        if (InvokeRequired)
        {
            try
            {
                if (!IsHandleCreated || IsDisposed) return;
                BeginInvoke(new Action(() => SetResult(qrText, text, error)));
            }
            catch (ObjectDisposedException) { }
            catch (InvalidOperationException) { }
            return;
        }

        qr = qrText;
        rawText = text ?? "";
        Rebuild();

        int lineCount = string.IsNullOrEmpty(text) ? 0 : text.Split('\n').Length;
        if (!string.IsNullOrEmpty(qr))
            status.Text = "找到二维码" + (lineCount > 0 ? " · 文字 " + lineCount + " 行" : "");
        else if (error != null)
            status.Text = "文字识别失败：" + error;
        else if (lineCount > 0)
            status.Text = "识别到 " + lineCount + " 行文字";
        else
            status.Text = "没识别到内容，换个框法（文字尽量占满区域、别歪太多）";

        status.ForeColor = error != null ? Color.Firebrick : Color.DimGray;
        copy.Text = string.IsNullOrEmpty(qr) ? "复制全文" : "复制（含二维码）";

        // 自动进剪贴板（可在面板上关掉，选择会记住）
        if (Config.OcrAutoCopy && !string.IsNullOrEmpty(box.Text))
        {
            try { Clipboard.SetText(box.Text); status.Text += " · 已复制"; }
            catch (Exception) { status.Text += " · 剪贴板被占用，未复制"; }
        }
    }

    /// <summary>勾选框一变就只重排文字，不重新识别</summary>
    void Rebuild()
    {
        if (IsDisposed || Disposing) return;
        var lines = new List<string>();
        if (!string.IsNullOrEmpty(qr))
        {
            lines.Add("【二维码 / 条形码】");
            lines.Add(qr);
            lines.Add("");
        }
        if (!string.IsNullOrEmpty(rawText))
        {
            lines.Add("【识别文字】");
            lines.Add(OcrText.Join(rawText.Split('\n'), keep.Checked));
        }
        box.Text = lines.Count > 0 ? string.Join("\n", lines) : "";
    }

    void CopyAll()
    {
        var payload = !string.IsNullOrEmpty(qr) && !box.Text.Contains("【识别文字】") ? qr : box.Text;
        if (string.IsNullOrEmpty(payload))
        {
            status.Text = "没有可复制的内容";
            return;
        }
        for (int i = 0; i < 5; i++)
        {
            try { Clipboard.SetText(payload); status.Text = "已复制到剪贴板"; return; }
            catch (Exception) { Thread.Sleep(30); }
        }
        status.Text = "剪贴板被占用，稍后再试或手动选中复制";
    }
}