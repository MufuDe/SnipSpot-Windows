using System.Drawing;
using System.Drawing.Drawing2D;

namespace SnipSpot;

/// <summary>
/// 把多张图竖着拼成一张长图：每张上方一条 18px 说明（文件名 · 时间），张间留 8px 白边，
/// 单页超过 20000px 自动分页（第二页起说明栏加 (2/3)）。规则和 macOS 版一致。
/// </summary>
static class Stitch
{
    public const int Gap = 8;
    public const int Caption = 18;
    public const int MaxPageHeight = 20000;
    public const int MaxWidth = 2400;

    public static (int pages, int height) Plan(List<string> files)
    {
        var scaled = ScaledHeights(files, out _, out _);
        if (scaled.Count == 0) return (0, 0);
        int pages = 1, used = Gap;
        bool first = true;
        foreach (var h in scaled)
        {
            int need = Gap + Caption + h;
            if (!first && used + need > MaxPageHeight) { pages++; used = Gap; }
            used += need;
            first = false;
        }
        return (pages, used);
    }

    static List<int> ScaledHeights(List<string> files, out int targetW, out List<(string path, int w, int h)> info)
    {
        info = new List<(string, int, int)>();
        foreach (var f in files)
        {
            try
            {
                using (var fs = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (var img = Image.FromStream(fs))
                    info.Add((f, img.Width, img.Height));
            }
            catch (Exception) { }
        }
        targetW = 1;
        foreach (var t in info) targetW = Math.Max(targetW, t.w);
        targetW = Math.Min(MaxWidth, Math.Max(1, targetW));
        var heights = new List<int>();
        foreach (var t in info)
            heights.Add(Math.Max(1, (int)Math.Round(t.h * (double)targetW / t.w)));
        return heights;
    }

    public static List<Bitmap> Compose(List<string> files)
    {
        var heights = ScaledHeights(files, out int targetW, out var info);
        var pages = new List<Bitmap>();
        if (info.Count == 0) return pages;

        // 分页
        var pageIdx = new List<List<int>>();
        var cur = new List<int>();
        int used = Gap;
        for (int i = 0; i < info.Count; i++)
        {
            int need = Gap + Caption + heights[i];
            if (cur.Count > 0 && used + need > MaxPageHeight) { pageIdx.Add(cur); cur = new List<int>(); used = Gap; }
            cur.Add(i);
            used += need;
        }
        if (cur.Count > 0) pageIdx.Add(cur);

        using (var font = new Font("Microsoft YaHei UI", 9f))
        using (var brush = new SolidBrush(Color.FromArgb(110, 110, 110)))
        {
            for (int pi = 0; pi < pageIdx.Count; pi++)
            {
                var idx = pageIdx[pi];
                int pageH = Gap;
                foreach (var i in idx) pageH += Gap + Caption + heights[i];
                var bmp = new Bitmap(targetW, Math.Max(1, pageH));
                using (var g = Graphics.FromImage(bmp))
                {
                    g.Clear(Color.White);
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    int y = Gap;
                    foreach (var i in idx)
                    {
                        string when = "";
                        try { when = File.GetLastWriteTime(info[i].path).ToString("MM-dd HH:mm"); }
                        catch (Exception) { }
                        string label = Path.GetFileName(info[i].path) + "   " + when;
                        if (pageIdx.Count > 1) label += "   (" + (pi + 1) + "/" + pageIdx.Count + ")";
                        g.DrawString(label, font, brush, new PointF(6, y + 2));
                        y += Caption;
                        try
                        {
                            using (var fs = new FileStream(info[i].path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                            using (var src = Image.FromStream(fs))
                                g.DrawImage(src, new Rectangle(0, y, targetW, heights[i]));
                        }
                        catch (Exception) { }
                        y += heights[i] + Gap;
                    }
                }
                pages.Add(bmp);
            }
        }
        return pages;
    }
}
