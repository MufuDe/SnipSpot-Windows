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
        // OCR 引擎对超大图不友好，超过 4000 px 先等比缩小
        var src = bmp;
        Bitmap scaled = null;
        if (bmp.Width > 4000 || bmp.Height > 4000)
        {
            double k = 4000.0 / Math.Max(bmp.Width, bmp.Height);
            scaled = new Bitmap(Math.Max(1, (int)(bmp.Width * k)), Math.Max(1, (int)(bmp.Height * k)));
            using var sg = Graphics.FromImage(scaled);
            sg.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
            sg.DrawImage(bmp, new Rectangle(0, 0, scaled.Width, scaled.Height));
            src = scaled;
        }

        try
        {
            using var stream = new Windows.Storage.Streams.InMemoryRandomAccessStream();

            // 注意：AsStreamForWrite() 拿到的 Stream 一旦 Dispose，底层的 InMemoryRandomAccessStream
            // 也一起被关掉，后面再 Seek/建 decoder 就是 "Cannot access a disposed object."。
            // 所以这里自己写字节，全程只管一个 stream 的生命周期。
            byte[] png;
            using (var ms = new System.IO.MemoryStream())
            {
                src.Save(ms, ImageFormat.Png);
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
            using (var soft = await decoder.GetSoftwareBitmapAsync())
            {
                var result = await engine.RecognizeAsync(soft);
                foreach (var line in result.Lines)
                {
                    if (sb.Length > 0) sb.Append('\n');
                    sb.Append(line.Text);
                }
            }
            return sb.ToString();
        }
        finally
        {
            scaled?.Dispose();
        }
    }
}

/// <summary>识别结果窗</summary>
class OcrResultForm : Form
{
    readonly Label status;
    readonly TextBox box;
    readonly Button copy;
    string qr;

    public OcrResultForm()
    {
        Text = "SnipSpot 识别结果";
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(520, 420);
        Font = new Font("Microsoft YaHei UI", 9f);
        TopMost = true;

        status = new Label
        {
            Location = new Point(14, 12),
            AutoSize = true,
            Text = "正在识别…",
            ForeColor = Color.DimGray
        };
        Controls.Add(status);

        box = new TextBox
        {
            Location = new Point(14, 36),
            Size = new Size(492, 330),
            Multiline = true,
            ScrollBars = ScrollBars.Vertical,
            WordWrap = true,
            Font = new Font("Microsoft YaHei UI", 10.5f),
            BackColor = Color.White
        };
        Controls.Add(box);

        copy = new Button
        {
            Text = "复制全文",
            Location = new Point(14, 376),
            Size = new Size(110, 30)
        };
        copy.Click += (s, e) => CopyAll();
        Controls.Add(copy);

        var close = new Button
        {
            Text = "关闭",
            Location = new Point(396, 376),
            Size = new Size(110, 30),
            DialogResult = DialogResult.OK
        };
        close.Click += (s, e) => Close();
        Controls.Add(close);
        AcceptButton = close;
        KeyPreview = true;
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
        var lines = new List<string>();
        if (!string.IsNullOrEmpty(qr))
        {
            lines.Add("【二维码 / 条形码】");
            lines.Add(qr);
            lines.Add("");
        }
        if (!string.IsNullOrEmpty(text))
        {
            lines.Add("【识别文字】");
            lines.Add(text);
        }
        box.Text = lines.Count > 0 ? string.Join("\n", lines) : "";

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