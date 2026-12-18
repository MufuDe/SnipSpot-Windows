using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;

namespace SnipSpot;

/// <summary>
/// 标签配色：和 mac 端同一套 8 色。没手动指定就按名字哈希固定一个，
/// 同一个标签在筛选菜单、管理窗口、导出清单里都是同一个颜色。
/// 存法：Config.TagColorsRaw = "名字|色号,名字|色号"（色号 0–7）
/// </summary>
static class TagColors
{
    public static readonly string[] Keys = { "blue", "green", "orange", "red", "purple", "teal", "pink", "gray" };
    public static readonly string[] Names = { "蓝", "绿", "橙", "红", "紫", "青", "粉", "灰" };

    // 与 mac 端 TagPalette 的浅色一档对齐
    static readonly Color[] Light =
    {
        Color.FromArgb(42, 111, 219),
        Color.FromArgb(30, 158, 90),
        Color.FromArgb(201, 112, 26),
        Color.FromArgb(195, 58, 58),
        Color.FromArgb(122, 75, 196),
        Color.FromArgb(20, 126, 140),
        Color.FromArgb(196, 63, 134),
        Color.FromArgb(107, 107, 107)
    };

    static Dictionary<string, int> map;

    static Dictionary<string, int> Map
    {
        get
        {
            if (map != null) return map;
            map = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var part in (Config.TagColorsRaw ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries))
            {
                var kv = part.Split('|');
                if (kv.Length != 2) continue;
                var name = kv[0].Trim();
                if (name.Length == 0) continue;
                if (!int.TryParse(kv[1].Trim(), out var idx)) continue;
                if (idx < 0 || idx >= Keys.Length) continue;
                map[name] = idx;
            }
            return map;
        }
    }

    static void Save()
    {
        Config.TagColorsRaw = string.Join(",", Map.OrderBy(kv => kv.Key).Select(kv => kv.Key + "|" + kv.Value));
        Config.Save();
    }

    /// <summary>存过的色号；没有返回 -1</summary>
    public static int StoredIndex(string tag)
    {
        if (string.IsNullOrEmpty(tag)) return -1;
        return Map.TryGetValue(tag, out var i) ? i : -1;
    }

    public static int AutoIndex(string tag)
    {
        if (string.IsNullOrEmpty(tag)) return 0;
        // 跟 mac 端一样按 UTF-8 字节做 djb2，同一个标签双端取到同一个颜色
        unchecked
        {
            ulong h = 5381;
            foreach (var b in System.Text.Encoding.UTF8.GetBytes(tag)) h = (h * 33) + b;
            return (int)(h % (ulong)Keys.Length);
        }
    }

    /// <summary>实际用的色号</summary>
    public static int IndexFor(string tag)
    {
        int stored = StoredIndex(tag);
        return stored >= 0 ? stored : AutoIndex(tag);
    }

    public static Color ColorFor(string tag) => Light[IndexFor(tag)];

    public static Color ColorOf(int index) => Light[Math.Max(0, Math.Min(Light.Length - 1, index))];

    /// <summary>设色：-1 = 回到自动</summary>
    public static void SetIndex(string tag, int index)
    {
        if (string.IsNullOrEmpty(tag)) return;
        if (index < 0) Map.Remove(tag);
        else Map[tag] = Math.Min(index, Keys.Length - 1);
        Save();
    }

    /// <summary>改名时把颜色搬过去；目标已经有自己的颜色就不覆盖</summary>
    public static void MoveIndex(string from, string to)
    {
        if (string.IsNullOrEmpty(from) || string.IsNullOrEmpty(to) || from == to) return;
        int i = StoredIndex(from);
        if (i < 0) return;
        Map.Remove(from);
        if (StoredIndex(to) < 0) Map[to] = i;
        Save();
    }

    /// <summary>小圆点（给菜单项当图标）</summary>
    public static Bitmap Dot(string tag, int size = 12)
    {
        var bmp = new Bitmap(size, size);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);
            using (var b = new SolidBrush(ColorFor(tag)))
                g.FillEllipse(b, 1.5f, 1.5f, size - 3f, size - 3f);
        }
        return bmp;
    }

    /// <summary>色块（可带勾），给「管理标签」的颜色行用</summary>
    public static Bitmap Swatch(int index, int size = 18, bool check = false)
    {
        var bmp = new Bitmap(size, size);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);
            using (var b = new SolidBrush(ColorOf(index)))
                g.FillEllipse(b, 1f, 1f, size - 2f, size - 2f);
            if (check)
            {
                using (var f = new Font("Segoe UI", size * 0.55f, FontStyle.Bold, GraphicsUnit.Pixel))
                using (var w = new SolidBrush(Color.White))
                using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                    g.DrawString("✓", f, w, new RectangleF(0, 0, size, size), sf);
            }
        }
        return bmp;
    }

    /// <summary>自检用：某标签当前色号与颜色名</summary>
    public static string Describe(string tag)
    {
        int i = IndexFor(tag);
        return tag + "=" + Keys[i] + "(" + Names[i] + ", #" + Light[i].R.ToString("X2") + Light[i].G.ToString("X2")
               + Light[i].B.ToString("X2") + ")";
    }
}