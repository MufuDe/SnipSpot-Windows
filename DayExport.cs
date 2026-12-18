using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;

namespace SnipSpot;

/// <summary>
/// 按天归档：一天一个 PDF（一页一张图），或者一整天打包成一个 zip。
/// PDF 是自己拼的（/DCTDecode 直接塞 JPEG），不依赖第三方库；
/// 页脚只写 ASCII（日期 + 页码），避免中文字体嵌入的麻烦。
/// </summary>
static class DayExport
{
    public const float PageW = 595f;   // A4 @72dpi
    public const float PageH = 842f;
    public const float Margin = 36f;
    public const float Footer = 28f;

    public class Day
    {
        public string Key;             // 2026-12-18
        public List<string> Files = new List<string>();
    }

    /// <summary>按天分组（组内保持传进来的顺序，组按第一次出现的顺序）</summary>
    public static List<Day> Days(IEnumerable<string> files)
    {
        var order = new List<string>();
        var map = new Dictionary<string, Day>();
        foreach (var f in files)
        {
            var k = DayKeyOf(f);
            if (!map.TryGetValue(k, out var d))
            {
                d = new Day { Key = k };
                map[k] = d;
                order.Add(k);
            }
            d.Files.Add(f);
        }
        return order.Select(k => map[k]).ToList();
    }

    static string DayKeyOf(string path)
    {
        DateTime t;
        try { t = File.GetLastWriteTime(path); } catch (Exception) { t = DateTime.Now; }
        return t.ToString("yyyy-MM-dd");
    }

    public static string PdfName(string key) => "截图 " + key + ".pdf";
    public static string ZipName(string key) => "截图 " + key + ".zip";

    // ---------- PDF ----------

    /// <summary>一天一个 PDF：正文区等比放一张图，页脚写日期和页码。返回页数</summary>
    public static int WritePdf(Day day, string path)
    {
        var pages = new List<(byte[] jpeg, int w, int h)>();
        var footers = new List<string>();
        foreach (var f in day.Files)
        {
            byte[] jpeg; int w, h;
            if (!TryJpeg(f, out jpeg, out w, out h)) continue;
            pages.Add((jpeg, w, h));
            footers.Add(day.Key + "    " + (pages.Count) + " / " + day.Files.Count);
        }
        if (pages.Count == 0) return 0;
        var bytes = PdfBuilder.Build(pages, footers, PageW, PageH, Margin, Footer);
        File.WriteAllBytes(path, bytes);
        return pages.Count;
    }

    static bool TryJpeg(string path, out byte[] jpeg, out int w, out int h)
    {
        jpeg = null; w = 0; h = 0;
        try
        {
            using (var src = Image.FromFile(path))
            using (var bmp = new Bitmap(src.Width, src.Height, PixelFormat.Format24bppRgb))
            {
                using (var g = Graphics.FromImage(bmp))
                {
                    g.Clear(Color.White);
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.DrawImage(src, new Rectangle(0, 0, src.Width, src.Height));
                }
                w = bmp.Width; h = bmp.Height;
                var enc = ImageCodecInfo.GetImageEncoders().FirstOrDefault(c => c.MimeType == "image/jpeg");
                if (enc == null) return false;
                using (var ps = new EncoderParameters(1))
                {
                    ps.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 88L);
                    using (var ms = new MemoryStream())
                    {
                        bmp.Save(ms, enc, ps);
                        jpeg = ms.ToArray();
                    }
                }
            }
            return jpeg != null && jpeg.Length > 0;
        }
        catch (Exception ex)
        {
            CrashLog.Report("PDF 读图", ex, false);
            return false;
        }
    }

    // ---------- ZIPP ----------

    /// <summary>一整天打包：临时目录放好（重名加 -1），再压成 zip。返回打包张数</summary>
    public static int WriteZip(Day day, string path)
    {
        var tmp = Path.Combine(Path.GetTempPath(), "snipspot-day-" + day.Key + "-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tmp);
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int n = 0;
            foreach (var f in day.Files)
            {
                var name = Path.GetFileName(f);
                if (used.Contains(name))
                {
                    var baseName = Path.GetFileNameWithoutExtension(name);
                    var ext = Path.GetExtension(name);
                    int i = 1;
                    while (used.Contains(name)) { name = baseName + "-" + i + ext; i++; }
                }
                used.Add(name);
                try { File.Copy(f, Path.Combine(tmp, name)); n++; }
                catch (Exception ex) { CrashLog.Report("打包复制", ex, false); }
            }
            if (n == 0) return 0;
            if (File.Exists(path)) File.Delete(path);
            ZipFile.CreateFromDirectory(tmp, path, CompressionLevel.Optimal, false);
            return n;
        }
        catch (Exception ex)
        {
            CrashLog.Report("整天打包", ex, true);
            return 0;
        }
        finally
        {
            try { Directory.Delete(tmp, true); } catch (Exception) { }
        }
    }

    /// <summary>纯手写的最小 PDF：一页一张 JPEG，页脚一行 Helvetica 小字</summary>
    public static class PdfBuilder
    {
        public static byte[] Build(IList<(byte[] jpeg, int w, int h)> pages,
                                   IList<string> footers, float pageW, float pageH,
                                   float margin, float footer)
        {
            var ms = new MemoryStream();
            var offsets = new List<long>();
            Action<string> W = s =>
            {
                var b = Encoding.ASCII.GetBytes(s);
                ms.Write(b, 0, b.Length);
            };
            Func<string, string> esc = s => s.Replace("\\", "\\\\").Replace("(", "\\(").Replace(")", "\\)");

            W("%PDF-1.4\n");
            ms.WriteByte(0x25); ms.WriteByte(0xE2); ms.WriteByte(0xE3); ms.WriteByte(0xCF); ms.WriteByte(0xD3);
            ms.WriteByte(0x0A);

            int n = pages.Count;
            int firstPage = 4;          // 1 catalog, 2 pages, 3 font
            var kids = new StringBuilder();
            for (int i = 0; i < n; i++) kids.Append((firstPage + i * 3) + " 0 R ");

            // 1 catalog
            offsets.Add(ms.Position);
            W("1 0 obj\n<< /Type /Catalog /Pages 2 0 R >>\nendobj\n");
            // 2 pages
            offsets.Add(ms.Position);
            W("2 0 obj\n<< /Type /Pages /Kids [" + kids.ToString().Trim() + "] /Count " + n + " >>\nendobj\n");
            // 3 font
            offsets.Add(ms.Position);
            W("3 0 obj\n<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>\nendobj\n");

            float cw = pageW - margin * 2, ch = pageH - margin * 2 - footer;

            for (int i = 0; i < n; i++)
            {
                var pg = pages[i];
                int pageNo = firstPage + i * 3, contNo = pageNo + 1, imgNo = pageNo + 2;

                // 页面字典
                offsets.Add(ms.Position);
                W(pageNo + " 0 obj\n<< /Type /Page /Parent 2 0 R /MediaBox [0 0 "
                  + F(pageW) + " " + F(pageH) + "] /Resources << /XObject << /Im0 " + imgNo
                  + " 0 R >> /Font << /F1 3 0 R >> >> /Contents " + contNo + " 0 R >>\nendobj\n");

                // 内容流：白底 + 等比居中放图 + 页脚
                float s = Math.Min(cw / pg.w, ch / pg.h);
                float w = pg.w * s, h = pg.h * s;
                float x = margin + (cw - w) / 2f;
                float y = margin + footer + (ch - h) / 2f;
                var cs = new StringBuilder();
                cs.Append("q\n1 1 1 rg\n0 0 " + F(pageW) + " " + F(pageH) + " re f\n");
                cs.Append(F(w) + " 0 0 " + F(h) + " " + F(x) + " " + F(y) + " cm\n/Im0 Do\nQ\n");
                cs.Append("BT\n/F1 9 Tf\n0.45 0.45 0.45 rg\n" + F(margin) + " 20 Td\n("
                          + esc(footers != null && i < footers.Count ? footers[i] : "") + ") Tj\nET\n");
                var csBytes = Encoding.ASCII.GetBytes(cs.ToString());

                offsets.Add(ms.Position);
                W(contNo + " 0 obj\n<< /Length " + csBytes.Length + " >>\nstream\n");
                ms.Write(csBytes, 0, csBytes.Length);
                W("endstream\nendobj\n");

                // 图片 XObject
                offsets.Add(ms.Position);
                W(imgNo + " 0 obj\n<< /Type /XObject /Subtype /Image /Width " + pg.w + " /Height " + pg.h
                  + " /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /DCTDecode /Length "
                  + pg.jpeg.Length + " >>\nstream\n");
                ms.Write(pg.jpeg, 0, pg.jpeg.Length);
                W("\nendstream\nendobj\n");
            }

            long xref = ms.Position;
            int count = offsets.Count + 1;
            W("xref\n0 " + count + "\n");
            W("0000000000 65535 f \n");
            foreach (var o in offsets) W(o.ToString("D10") + " 00000 n \n");
            W("trailer\n<< /Size " + count + " /Root 1 0 R >>\nstartxref\n" + xref + "\n%%EOF\n");
            return ms.ToArray();
        }

        static string F(float v)
        {
            var s = v.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
            return s;
        }
    }
}