using System;
using System.Collections.Generic;
using System.IO;

namespace SnipSpot;

/// <summary>
/// 极简 GIF89a 编码器（不依赖任何第三方库）：
/// 每帧单独做中位切分调色板（256 色）+ LZW 压缩，循环播放。
/// 输入框统一是 top-down 的 RGB24（每行宽 * 3 字节）。
/// </summary>
static class GifEncoder
{
    public static void Save(string path, int width, int height, IList<byte[]> rgbFrames, int delayMs)
    {
        if (rgbFrames.Count == 0) throw new ArgumentException("没有帧");
        int delay = Math.Max(2, (int)Math.Round(delayMs / 10.0));   // GIF 单位是 1/100 秒

        using var fs = new FileStream(path, FileMode.Create, FileAccess.Write);
        using var w = new BinaryWriter(fs);

        w.Write(new[] { (byte)'G', (byte)'I', (byte)'F', (byte)'8', (byte)'9', (byte)'a' });
        w.Write((ushort)width);
        w.Write((ushort)height);
        w.Write((byte)0xF7);   // 全局色表存在，256 色
        w.Write((byte)0);      // 背景色索引
        w.Write((byte)0);      // 像素宽高比
        for (int i = 0; i < 256; i++) { w.Write((byte)i); w.Write((byte)i); w.Write((byte)i); }   // 占位全局色表

        // Netscape 循环扩展
        w.Write((byte)0x21); w.Write((byte)0xFF); w.Write((byte)11);
        w.Write(new[] { (byte)'N', (byte)'E', (byte)'T', (byte)'S', (byte)'C', (byte)'A', (byte)'P', (byte)'E', (byte)'2', (byte)'.', (byte)'0' });
        w.Write((byte)3); w.Write((byte)1); w.Write((ushort)0); w.Write((byte)0);

        foreach (var frame in rgbFrames)
        {
            var indices = Quantize(frame, width * height, out var palette);

            // 图形控制扩展（延迟 + 不处置）
            w.Write((byte)0x21); w.Write((byte)0xF9); w.Write((byte)4);
            w.Write((byte)0);                     // 不处置，不透明
            w.Write((ushort)delay);
            w.Write((byte)0);                     // 透明色索引（没用）
            w.Write((byte)0);

            // 图像描述符 + 局部色表
            w.Write((byte)0x2C);
            w.Write((ushort)0); w.Write((ushort)0);
            w.Write((ushort)width); w.Write((ushort)height);
            w.Write((byte)0x87);                  // 局部色表，256 色
            for (int i = 0; i < 256; i++)
            {
                w.Write(palette[i * 3 + 0]);
                w.Write(palette[i * 3 + 1]);
                w.Write(palette[i * 3 + 2]);
            }

            w.Write((byte)8);                     // LZW 最小码长
            var data = LzwCompress(indices, 8);
            for (int i = 0; i < data.Count; i += 255)
            {
                int n = Math.Min(255, data.Count - i);
                w.Write((byte)n);
                w.Write(data.GetRange(i, n).ToArray());
            }
            w.Write((byte)0);                     // 块终结
        }

        w.Write((byte)0x3B);                      // trailer
    }

    /// <summary>中位切分量化到 256 色，返回每像素调色板索引</summary>
    static byte[] Quantize(byte[] rgb, int pixels, out byte[] palette)
    {
        // 抽样建直方图（5bit/通道），避免逐像素算
        const int BITS = 5, SIDE = 1 << BITS;
        var hist = new int[SIDE * SIDE * SIDE];
        int step = Math.Max(1, pixels / 40000);
        for (int p = 0; p < pixels; p += step)
        {
            int k = Key(rgb[p * 3], rgb[p * 3 + 1], rgb[p * 3 + 2], BITS);
            hist[k]++;
        }

        var buckets = new List<int>();
        for (int k = 0; k < hist.Length; k++) if (hist[k] > 0) buckets.Add(k);
        if (buckets.Count == 0) buckets.Add(0);

        // 中位切分：每轮拆掉「跨度最大」的盒子
        var boxes = new List<List<int>> { buckets };
        while (boxes.Count < 256)
        {
            int best = -1, bestScore = 0;
            for (int i = 0; i < boxes.Count; i++)
            {
                if (boxes[i].Count < 2) continue;
                int score = Extent(boxes[i]);
                if (score > bestScore) { bestScore = score; best = i; }
            }
            if (best < 0 || bestScore == 0) break;
            var box = boxes[best];
            int ch = WidestChannel(box);
            box.Sort((a, b) => Channel(a, ch).CompareTo(Channel(b, ch)));
            int mid = box.Count / 2;
            boxes[best] = box.GetRange(0, mid);
            boxes.Add(box.GetRange(mid, box.Count - mid));
        }

        palette = new byte[768];
        var pal = new int[boxes.Count * 3];
        for (int i = 0; i < boxes.Count; i++)
        {
            long r = 0, g = 0, b = 0, n = 0;
            foreach (var k in boxes[i])
            {
                int cnt = hist[k] == 0 ? 1 : hist[k];
                r += (Channel(k, 0) * 8 + 4) * cnt;
                g += (Channel(k, 1) * 8 + 4) * cnt;
                b += (Channel(k, 2) * 8 + 4) * cnt;
                n += cnt;
            }
            n = Math.Max(n, 1);
            pal[i * 3] = (int)(r / n);
            pal[i * 3 + 1] = (int)(g / n);
            pal[i * 3 + 2] = (int)(b / n);
            palette[i * 3] = (byte)pal[i * 3];
            palette[i * 3 + 1] = (byte)pal[i * 3 + 1];
            palette[i * 3 + 2] = (byte)pal[i * 3 + 2];
        }
        for (int i = boxes.Count; i < 256; i++)
        {
            palette[i * 3] = palette[(boxes.Count - 1) * 3];
            palette[i * 3 + 1] = palette[(boxes.Count - 1) * 3 + 1];
            palette[i * 3 + 2] = palette[(boxes.Count - 1) * 3 + 2];
        }

        // 5bit 索引 → 调色板索引 的缓存，避免逐像素 256 次比较
        var cache = new sbyte[SIDE * SIDE * SIDE];
        for (int i = 0; i < cache.Length; i++) cache[i] = -1;
        var indices = new byte[pixels];
        for (int p = 0; p < pixels; p++)
        {
            int k = Key(rgb[p * 3], rgb[p * 3 + 1], rgb[p * 3 + 2], BITS);
            int idx = cache[k];
            if (idx < 0)
            {
                idx = Nearest(pal, rgb[p * 3], rgb[p * 3 + 1], rgb[p * 3 + 2]);
                cache[k] = (sbyte)idx;
            }
            indices[p] = (byte)idx;
        }
        return indices;
    }

    static int Key(int r, int g, int b, int bits)
    {
        int shift = 8 - bits;
        return ((r >> shift) << (bits * 2)) | ((g >> shift) << bits) | (b >> shift);
    }

    static int Channel(int key, int ch)
    {
        // key 是 5bit/通道打包
        switch (ch)
        {
            case 0: return (key >> 10) & 31;
            case 1: return (key >> 5) & 31;
            default: return key & 31;
        }
    }

    static int Extent(List<int> box)
    {
        int[] min = { 31, 31, 31 }, max = { 0, 0, 0 };
        foreach (var k in box)
            for (int c = 0; c < 3; c++)
            {
                int v = Channel(k, c);
                if (v < min[c]) min[c] = v;
                if (v > max[c]) max[c] = v;
            }
        int best = 0;
        for (int c = 0; c < 3; c++) best = Math.Max(best, max[c] - min[c]);
        return best;
    }

    static int WidestChannel(List<int> box)
    {
        int[] min = { 31, 31, 31 }, max = { 0, 0, 0 };
        foreach (var k in box)
            for (int c = 0; c < 3; c++)
            {
                int v = Channel(k, c);
                if (v < min[c]) min[c] = v;
                if (v > max[c]) max[c] = v;
            }
        int best = 0, ch = 0;
        for (int c = 0; c < 3; c++) if (max[c] - min[c] > best) { best = max[c] - min[c]; ch = c; }
        return ch;
    }

    static int Nearest(int[] pal, int r, int g, int b)
    {
        int best = 0, bestD = int.MaxValue;
        for (int i = 0; i < pal.Length / 3; i++)
        {
            int dr = r - pal[i * 3], dg = g - pal[i * 3 + 1], db = b - pal[i * 3 + 2];
            int d = dr * dr * 3 + dg * dg * 4 + db * db * 2;
            if (d < bestD) { bestD = d; best = i; }
        }
        return best;
    }

    /// <summary>标准 GIF LZW</summary>
    static List<byte> LzwCompress(byte[] pixels, int minCodeSize)
    {
        var outp = new List<byte>(pixels.Length / 2 + 64);
        var dict = new Dictionary<int, int>();
        int clear = 1 << minCodeSize;
        int eoi = clear + 1;
        int next = eoi + 1;
        int codeSize = minCodeSize + 1;

        int buffered = 0, bits = 0;
        void Emit(int code)
        {
            buffered |= code << bits;
            bits += codeSize;
            while (bits >= 8)
            {
                outp.Add((byte)(buffered & 0xFF));
                buffered >>= 8;
                bits -= 8;
            }
        }

        Emit(clear);
        int prefix = pixels.Length > 0 ? pixels[0] : 0;
        for (int i = 1; i < pixels.Length; i++)
        {
            int c = pixels[i];
            int key = (prefix << 8) | c;
            if (dict.TryGetValue(key, out var found))
            {
                prefix = found;
                continue;
            }
            Emit(prefix);
            if (next < 4096)
            {
                dict[key] = next++;
                // 编码端字典比解码端多一条，所以等 next 到 2^codeSize + 1 才加码长
                if (next == (1 << codeSize) + 1 && codeSize < 12) codeSize++;
            }
            else
            {
                Emit(clear);
                dict.Clear();
                next = eoi + 1;
                codeSize = minCodeSize + 1;
            }
            prefix = c;
        }
        Emit(prefix);
        Emit(eoi);
        if (bits > 0) outp.Add((byte)(buffered & 0xFF));
        return outp;
    }
}