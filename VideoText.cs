using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;

namespace SnipSpot;

enum VideoLayerKind
{
    /// <summary>普通文字，按 X/Y 居中贴</summary>
    Text,
    /// <summary>水印：贴四角、半透明、字号小</summary>
    Watermark
}

/// <summary>视频上的文字 / 水印图层。坐标、字号都按画面比例存，换分辨率不会跑位。</summary>
sealed class VideoTextLayer
{
    public VideoLayerKind Kind = VideoLayerKind.Text;
    public string Text = "文字";
    /// <summary>文字中心点，0..1（相对画面宽/高）；水印不用这个，用水印自己算角落</summary>
    public double X = 0.5, Y = 0.8;
    /// <summary>字号 = 画面高度 × SizeRel</summary>
    public double SizeRel = 0.08;
    public Color Color = Color.White;
    /// <summary>原片时间轴上的可见区间（秒）</summary>
    public double StartSec = 0, EndSec = 1e9;
    public bool Shadow = true;
    /// <summary>水印不透明度 0..1</summary>
    public double Opacity = 0.35;
    /// <summary>水印角落：0 左上 / 1 右上 / 2 左下 / 3 右下</summary>
    public int Corner = 3;

    public bool VisibleAt(double t) => t >= StartSec && t <= EndSec;

    public string Describe(double total)
    {
        var head = Text.Replace("\n", " ");
        if (head.Length > 14) head = head.Substring(0, 14) + "…";
        var tail = EndSec >= total ? total : EndSec;
        var tag = Kind == VideoLayerKind.Watermark ? "水印 · " : "";
        return tag + head + "   " + StartSec.ToString("0.0") + "s–" + tail.ToString("0.0") + "s";
    }
}

/// <summary>镜头放大（punch-in）：按倍数裁一块再放大铺满画面，进出带缓动</summary>
sealed class VideoZoomLayer
{
    public double Scale = 2.0;
    /// <summary>放大中心，0..1（相对画面宽/高）</summary>
    public double FocusX = 0.5, FocusY = 0.5;
    public double StartSec = 0, EndSec = 1e9;
    /// <summary>进入/退出缓动时长（秒）</summary>
    public double RampSec = 0.25;

    public bool VisibleAt(double t) => t >= StartSec && t <= EndSec;

    /// <summary>当前时刻的实际倍数（1 = 未放大）</summary>
    public double FactorAt(double t)
    {
        if (!VisibleAt(t)) return 1;
        double k = 1;
        if (RampSec > 0.01)
        {
            double a = (t - StartSec) / RampSec;
            double b = (EndSec - t) / RampSec;
            k = Math.Clamp(Math.Min(a, b), 0, 1);
            k = 0.5 - 0.5 * Math.Cos(Math.PI * k);   // ease in-out
        }
        return 1 + (Math.Max(1, Scale) - 1) * k;
    }

    public string Describe(double total)
    {
        var tail = EndSec >= total ? total : EndSec;
        return Scale.ToString("0.0") + "×   " + StartSec.ToString("0.0") + "s–" + tail.ToString("0.0") + "s";
    }
}

/// <summary>遮挡（隐私打码）层：盖住一块矩形区域，可以是纯色块或马赛克</summary>
sealed class VideoMaskLayer
{
    /// <summary>归一化矩形（左上原点）：X/Y 是左上角，W/H 是宽高</summary>
    public double X = 0.25, Y = 0.30, W = 0.50, H = 0.40;
    /// <summary>true = 马赛克，false = 纯色块</summary>
    public bool Pixelate = false;
    public double Opacity = 0.92;
    /// <summary>马赛克块边长（像素），越大越糊</summary>
    public int Block = 16;
    public double StartSec = 0, EndSec = 1e9;

    public bool VisibleAt(double t) => t >= StartSec && t <= EndSec;

    public string Describe(double total)
    {
        var tail = EndSec >= total ? total : EndSec;
        return (Pixelate ? "马赛克" : "纯色") + "   " + StartSec.ToString("0.0") + "s–" + tail.ToString("0.0") + "s";
    }
}

/// <summary>
/// 冻结（定格）：在某个时刻把画面停住若干秒。
/// 它不叠在画面上，而是**拉长时间轴**——所以只能在导出时生效，预览按原片时间走。
/// 音频对应位置补静音，保证音画不错位。
/// </summary>
sealed class VideoFreezeLayer
{
    /// <summary>定格哪一刻（原片时间，秒）</summary>
    public double SrcSec = 1.0;
    /// <summary>定格多久（秒）</summary>
    public double Duration = 2.0;

    public string Describe(double total)
    {
        var at = Math.Min(SrcSec, total);
        return "定格 " + Duration.ToString("0.0") + "s  @ " + at.ToString("0.0") + "s";
    }
}

/// <summary>把"输出时间"折回"原片时间"：定格段里输出在走、原片不动</summary>
sealed class FreezeMap
{
    readonly List<(double src, double dur)> items = new List<(double, double)>();
    /// <summary>定格总共多出来的时长（秒）</summary>
    public double Extra { get; private set; }

    public bool Any => items.Count > 0;

    public FreezeMap(List<VideoFreezeLayer> layers, double trimStart, double trimEnd)
    {
        if (layers == null) return;
        foreach (var l in layers.OrderBy(x => x.SrcSec))
        {
            double at = Math.Max(l.SrcSec, trimStart);
            if (at > trimEnd + 0.001) continue;
            double d = Math.Max(0, l.Duration);
            if (d < 0.04) continue;
            items.Add((at, d));
            Extra += d;
        }
    }

    /// <summary>输出时间（相对裁剪起点，秒）→ 原片绝对时间（秒）</summary>
    public double SrcAt(double outSec, double trimStart, double speed)
    {
        if (speed <= 0) speed = 1;
        double o = Math.Max(0, outSec);
        double advanced = 0;      // 已经"播过"的原片秒数
        foreach (var it in items)
        {
            double toFreeze = Math.Max(0, (it.src - trimStart) - advanced) / speed;
            if (o <= toFreeze) return trimStart + advanced + o * speed;
            o -= toFreeze;
            advanced = Math.Max(0, it.src - trimStart);
            if (o <= it.dur) return trimStart + advanced;    // 定格中：原片时间钉住
            o -= it.dur;
        }
        return trimStart + advanced + o * speed;
    }

    /// <summary>原片时间走到 srcSec 时，应该已经补了多少秒静音</summary>
    public double SilenceBefore(double srcSec)
    {
        double sum = 0;
        foreach (var it in items)
            if (it.src <= srcSec + 1e-6) sum += it.dur;
        return sum;
    }
}

static class VideoTextRenderer
{
    const string Family = "Microsoft YaHei UI";

    /// <summary>把文字/水印画到一张自上而下的 Bitmap 上</summary>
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
            if (l.Kind == VideoLayerKind.Watermark) DrawWatermark(g, bmp, l);
            else DrawText(g, bmp, l);
        }
    }

    static void DrawText(Graphics g, Bitmap bmp, VideoTextLayer l)
    {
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
        float y = cy - h / 2;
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

    static void DrawWatermark(Graphics g, Bitmap bmp, VideoTextLayer l)
    {
        float px = (float)Math.Max(6, bmp.Height * l.SizeRel);
        using var font = new Font(Family, px, FontStyle.Bold, GraphicsUnit.Pixel);
        var size = g.MeasureString(l.Text, font, int.MaxValue, StringFormat.GenericTypographic);
        float m = Math.Max(6f, bmp.Height * 0.028f);
        float x, y;
        switch (l.Corner)
        {
            case 0: x = m; y = m; break;
            case 1: x = bmp.Width - size.Width - m; y = m; break;
            case 2: x = m; y = bmp.Height - size.Height - m; break;
            default: x = bmp.Width - size.Width - m; y = bmp.Height - size.Height - m; break;
        }
        int alpha = (int)Math.Round(Math.Clamp(l.Opacity, 0.05, 1.0) * 255);
        using var shadow = new SolidBrush(Color.FromArgb(Math.Min(255, alpha / 2), 0, 0, 0));
        float o = Math.Max(1.5f, px * 0.05f);
        g.DrawString(l.Text, font, shadow, x + o, y + o, StringFormat.GenericTypographic);
        using var brush = new SolidBrush(Color.FromArgb(alpha, l.Color));
        g.DrawString(l.Text, font, brush, x, y, StringFormat.GenericTypographic);
    }

    /// <summary>画遮挡块：纯色或马赛克，圆角 8px</summary>
    public static void DrawMask(Graphics g, Bitmap bmp, VideoMaskLayer l)
    {
        var rect = MaskRect(bmp, l);
        if (rect.Width < 2 || rect.Height < 2) return;

        if (l.Pixelate)
        {
            int block = Math.Max(2, l.Block);
            int sw = Math.Max(1, rect.Width / block);
            int sh = Math.Max(1, rect.Height / block);
            using var small = new Bitmap(sw, sh, PixelFormat.Format32bppArgb);
            using (var sg = Graphics.FromImage(small))
            {
                sg.InterpolationMode = InterpolationMode.HighQualityBilinear;
                sg.PixelOffsetMode = PixelOffsetMode.HighQuality;
                sg.DrawImage(bmp, new Rectangle(0, 0, sw, sh), rect, GraphicsUnit.Pixel);
            }

            // 用圆角路径裁剪，边缘才和纯色块一样干净
            var state = g.Save();
            using (var path = RoundedRect(rect, 8))
            {
                g.SetClip(path);
                g.InterpolationMode = InterpolationMode.NearestNeighbor;
                g.PixelOffsetMode = PixelOffsetMode.Half;
                g.DrawImage(small, rect);
            }
            g.Restore(state);
        }
        else
        {
            int alpha = (int)Math.Round(Math.Clamp(l.Opacity, 0.1, 1.0) * 255);
            using var brush = new SolidBrush(Color.FromArgb(alpha, 10, 10, 12));
            using var path = RoundedRect(rect, 8);
            g.FillPath(brush, path);
        }
    }

    static Rectangle MaskRect(Bitmap bmp, VideoMaskLayer l)
    {
        double x = Math.Clamp(Math.Min(l.X, l.X + l.W), 0, 1) * bmp.Width;
        double y = Math.Clamp(Math.Min(l.Y, l.Y + l.H), 0, 1) * bmp.Height;
        double w = Math.Abs(l.W) * bmp.Width;
        double h = Math.Abs(l.H) * bmp.Height;
        w = Math.Min(w, bmp.Width - x);
        h = Math.Min(h, bmp.Height - y);
        return new Rectangle((int)Math.Round(x), (int)Math.Round(y),
                             Math.Max(0, (int)Math.Round(w)), Math.Max(0, (int)Math.Round(h)));
    }

    static GraphicsPath RoundedRect(Rectangle r, int radius)
    {
        int rad = Math.Max(0, Math.Min(radius, Math.Min(r.Width, r.Height) / 2));
        var path = new GraphicsPath();
        if (rad == 0) { path.AddRectangle(r); return path; }
        int d = rad * 2;
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    /// <summary>取一张自上而下的 Bitmap（自下而上的 BGRA 源）</summary>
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

    /// <summary>Bitmap → 自下而上的 BGRA</summary>
    public static byte[] ToBgra(Bitmap bmp)
    {
        int w = bmp.Width, h = bmp.Height;
        var outBytes = new byte[w * h * 4];
        var od = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            for (int y = 0; y < h; y++)
                Marshal.Copy(od.Scan0 + y * od.Stride, outBytes, (h - 1 - y) * w * 4, w * 4);
        }
        finally { bmp.UnlockBits(od); }

        // alpha 统一成不透明，避免某些写入路径把边缘当透明
        for (int i = 3; i < outBytes.Length; i += 4) outBytes[i] = 255;
        return outBytes;
    }
}

/// <summary>把「放大 → 文字 → 水印」合成到一帧上。预览和导出都走这里，保证看到什么就是导出什么。</summary>
static class VideoFx
{
    public static bool HasWork(List<VideoTextLayer> texts, List<VideoZoomLayer> zooms, List<VideoMaskLayer> masks,
                               List<VideoDrawLayer> draws, double t)
    {
        if (VideoDrawRenderer.HasWork(draws, t)) return true;
        if (masks != null)
            foreach (var m in masks)
                if (m.VisibleAt(t)) return true;
        if (zooms != null)
            foreach (var z in zooms)
                if (z.VisibleAt(t) && z.FactorAt(t) > 1.001) return true;
        if (texts != null)
            foreach (var l in texts)
                if (l.VisibleAt(t) && !string.IsNullOrEmpty(l.Text)) return true;
        return false;
    }

    /// <summary>按时间取当前生效的放大层（后添加的优先）</summary>
    public static VideoZoomLayer ActiveZoom(List<VideoZoomLayer> zooms, double t)
    {
        VideoZoomLayer active = null;
        if (zooms != null)
            foreach (var z in zooms)
                if (z.VisibleAt(t) && z.FactorAt(t) > 1.001) active = z;
        return active;
    }

    /// <summary>合成结果；什么都不用做时返回 null（调用方直接用原帧，省一次拷贝）</summary>
    public static Bitmap Compose(Bitmap src, List<VideoTextLayer> texts, List<VideoZoomLayer> zooms,
                                 List<VideoMaskLayer> masks, List<VideoDrawLayer> draws, double t)
    {
        if (!HasWork(texts, zooms, masks, draws, t)) return null;

        Bitmap result = null;
        var z = ActiveZoom(zooms, t);
        if (z != null)
        {
            double f = Math.Max(1.001, z.FactorAt(t));
            double cw = src.Width / f, ch = src.Height / f;
            double cx = Math.Clamp(z.FocusX, 0, 1) * src.Width;
            double cy = Math.Clamp(z.FocusY, 0, 1) * src.Height;
            double left = Math.Clamp(cx - cw / 2, 0, Math.Max(0, src.Width - cw));
            double top = Math.Clamp(cy - ch / 2, 0, Math.Max(0, src.Height - ch));

            result = new Bitmap(src.Width, src.Height, PixelFormat.Format32bppArgb);
            using var g = Graphics.FromImage(result);
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.DrawImage(src, new Rectangle(0, 0, src.Width, src.Height),
                        new RectangleF((float)left, (float)top, (float)cw, (float)ch), GraphicsUnit.Pixel);
        }
        else
        {
            // 只画文字也要一份自己的副本，别改到调用方的原帧
            result = new Bitmap(src.Width, src.Height, PixelFormat.Format32bppArgb);
            using var g = Graphics.FromImage(result);
            g.DrawImageUnscaled(src, 0, 0);
        }

        // 顺序：放大 → 遮挡 → 文字 → 水印（遮挡盖住原画面，但文字标签仍然清楚）
        if (masks != null && masks.Count > 0)
        {
            using var g = Graphics.FromImage(result);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            foreach (var m in masks)
                if (m.VisibleAt(t)) VideoTextRenderer.DrawMask(g, result, m);
        }

        // 标注（箭头/框/圈/高亮）盖在遮挡之上、文字之下
        if (draws != null && draws.Count > 0)
        {
            using var g2 = Graphics.FromImage(result);
            VideoDrawRenderer.DrawOnto(g2, new SizeF(result.Width, result.Height), draws, t);
        }

        VideoTextRenderer.DrawOnto(result, texts, t);
        return result;
    }

    /// <summary>自下而上的 BGRA 帧 → 合成 → 再转回自下而上的 BGRA</summary>
    public static byte[] Apply(byte[] bgra, int w, int h, List<VideoTextLayer> texts, List<VideoZoomLayer> zooms,
                               List<VideoMaskLayer> masks, List<VideoDrawLayer> draws, double t)
    {
        if (!HasWork(texts, zooms, masks, draws, t)) return bgra;
        using var src = VideoTextRenderer.ToBitmap(bgra, w, h);
        using var composed = Compose(src, texts, zooms, masks, draws, t);
        return VideoTextRenderer.ToBgra(composed);
    }
}