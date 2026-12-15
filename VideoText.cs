using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;

namespace SnipSpot;

/// <summary>视频上的文字图层。坐标、字号都按画面比例存，换分辨率不会跑位。</summary>
sealed class VideoTextLayer
{
    public string Text = "文字";
    /// <summary>文字中心点，0..1（相对画面宽/高）</summary>
    public double X = 0.5, Y = 0.8;
    /// <summary>字号 = 画面高度 × SizeRel</summary>
    public double SizeRel = 0.08;
    public Color Color = Color.White;
    /// <summary>原片时间轴上的可见区间（秒）</summary>
    public double StartSec = 0, EndSec = 1e9;
    public bool Shadow = true;

    public bool VisibleAt(double t) => t >= StartSec && t <= EndSec;

    public string Describe(double total)
    {
        var head = Text.Replace("\n", " ");
        if (head.Length > 14) head = head.Substring(0, 14) + "…";
        var tail = EndSec >= total ? total : EndSec;
        return head + "   " + StartSec.ToString("0.0") + "s–" + tail.ToString("0.0") + "s";
    }
}

static class VideoTextRenderer
{
    const string Family = "Microsoft YaHei UI";

    /// <summary>把文字画到一张自上而下的 Bitmap 上</summary>
    public static void DrawOnto(Bitmap bmp, List<VideoTextLayer> layers, double tSec)
    {
        if (layers == null || layers.Count == 0) return;
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;

        foreach (var l in layers)
        {
            if (!l.VisibleAt(tSec) || string.IsNullOrEmpty(l.Text)) continue;

            float px = (float)Math.Max(6, bmp.Height * l.SizeRel);
            using var font = new Font(Family, px, FontStyle.Bold, GraphicsUnit.Pixel);
            var lines = l.Text.Replace("\r\n", "\n").Split('\n');
            var sizes = new SizeF[lines.Length];
            float w = 0, h = 0;
            for (int i = 0; i < lines.Length; i++)
            {
                sizes[i] = g.MeasureString(lines[i], font, int.MaxValue, StringFormat.GenericTypographic);
                w = Math.Max(w, sizes[i].Width);
                h += sizes[i].Height * 0.98f;
            }

            float cx = (float)(bmp.Width * l.X);
            float cy = (float)(bmp.Height * l.Y);
            float left = cx - w / 2, top = cy - h / 2;

            float y = top;
            for (int i = 0; i < lines.Length; i++)
            {
                float x = cx - sizes[i].Width / 2;
                if (l.Shadow)
                {
                    using var shadow = new SolidBrush(Color.FromArgb(150, 0, 0, 0));
                    float o = Math.Max(2f, px * 0.055f);
                    g.DrawString(lines[i], font, shadow, x + o, y + o, StringFormat.GenericTypographic);
                    g.DrawString(lines[i], font, shadow, x, y + o, StringFormat.GenericTypographic);
                }
                using var brush = new SolidBrush(l.Color);
                g.DrawString(lines[i], font, brush, x, y, StringFormat.GenericTypographic);
                y += sizes[i].Height * 0.98f;
            }
        }
    }

    /// <summary>自下而上的 BGRA 帧 → 画上文字 → 再转回自下而上的 BGRA</summary>
    public static byte[] Overlay(byte[] bgra, int w, int h, List<VideoTextLayer> layers, double tSec)
    {
        bool any = false;
        if (layers != null)
            foreach (var l in layers)
                if (l.VisibleAt(tSec) && !string.IsNullOrEmpty(l.Text)) { any = true; break; }
        if (!any) return bgra;

        using var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        var rect = new Rectangle(0, 0, w, h);
        var data = bmp.LockBits(rect, ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        try
        {
            // 源自下而上、Bitmap 自上而下：逐行倒着拷
            for (int y = 0; y < h; y++)
                Marshal.Copy(bgra, (h - 1 - y) * w * 4, data.Scan0 + y * data.Stride, w * 4);
        }
        finally { bmp.UnlockBits(data); }

        DrawOnto(bmp, layers, tSec);

        var outBytes = new byte[w * h * 4];
        var od = bmp.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            for (int y = 0; y < h; y++)
                Marshal.Copy(od.Scan0 + y * od.Stride, outBytes, (h - 1 - y) * w * 4, w * 4);
        }
        finally { bmp.UnlockBits(od); }

        // 把 alpha 清成 255，避免某些写入路径把文字边缘当透明处理
        for (int i = 3; i < outBytes.Length; i += 4) outBytes[i] = 255;
        return outBytes;
    }

    /// <summary>预览用：取一张自上而下的 Bitmap</summary>
    public static Bitmap ToBitmap(byte[] bgraBottomUp, int w, int h)
    {
        var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        var data = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        try
        {
            for (int y = 0; y < h; y++)
                Marshal.Copy(bgraBottomUp, (h - 1 - y) * w * 4, data.Scan0 + y * data.Stride, w * 4);
        }
        finally { bmp.UnlockBits(data); }
        return bmp;
    }
}