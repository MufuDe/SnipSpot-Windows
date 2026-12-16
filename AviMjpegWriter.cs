using System.Drawing.Imaging;
using System.Text;

namespace SnipSpot;

/// <summary>
/// 备用录制器：MJPEG 写进 AVI，完全不依赖 Media Foundation。
///
/// 为什么要它：win 版所有编码都走 MF（H.264 / AAC），一旦系统被精简、装的是 N 版、
/// 或者 mfh264enc 依赖不全，录制就是 0x8007007F「Entry point was not found.」，一行视频都录不出来。
/// MJPEG 只需要 GDI+ 自带的 JPEG 编码器（任何 Windows 都有），容器 AVI 也就几十行，
/// 所以这条路在“破机器”上也一定能跑通。代价是文件大、没有 H.264 那么省空间。
/// </summary>
sealed class AviMjpegWriter : IVideoWriter
{
    readonly FileStream fs;
    readonly BinaryWriter bw;
    readonly int width, height, fps;
    readonly bool withAudio;
    readonly List<(string ckid, long headerPos)> entries = new List<(string, long)>();
    readonly Bitmap bmp;
    readonly ImageCodecInfo jpeg;
    readonly EncoderParameters jpegParams;

    long riffSizePos, hdrlListPos, moviListPos;
    long videoStrhLengthPos, audioStrhLengthPos, avihFramesPos;
    long riFrames;          // 已写帧数
    long audioBytes;
    long maxFrameBytes;
    bool closed;

    public bool AudioEnabled => withAudio;

    public AviMjpegWriter(string path, int w, int h, int fps, bool audio)
    {
        width = w & ~1;
        height = h & ~1;
        this.fps = Math.Clamp(fps, 5, 60);
        withAudio = audio;

        fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read);
        bw = new BinaryWriter(fs, Encoding.ASCII);

        // 预先把 JPEG 编码器和参数准备好，别每帧都去找一遍
        jpeg = FindJpegEncoder();
        jpegParams = new EncoderParameters(1);
        jpegParams.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 72L);

        bmp = new Bitmap(width, height, PixelFormat.Format24bppRgb);

        WriteHeaders();
    }

    static ImageCodecInfo FindJpegEncoder()
    {
        foreach (var c in ImageCodecInfo.GetImageEncoders())
            if (c.FormatID == ImageFormat.Jpeg.Guid) return c;
        throw new InvalidOperationException("系统里找不到 JPEG 编码器");
    }

    // ---------- 头部 ----------

    void WriteHeaders()
    {
        WriteFourCC("RIFF");
        riffSizePos = fs.Position;
        WriteU32(0);                 // 最后回填
        WriteFourCC("AVI ");

        hdrlListPos = fs.Position;
        WriteFourCC("LIST");
        WriteU32(0);                 // hdrl 长度最后回填（其实可以不填，播放器靠四字符码走）
        WriteFourCC("hdrl");

        // avih
        WriteFourCC("avih");
        WriteU32(56);
        WriteU32((uint)(1_000_000 / this.fps));   // dwMicroSecPerFrame
        WriteU32(0);                              // dwMaxBytesPerSec
        WriteU32(0);                              // dwPaddingGranularity
        WriteU32(0x10);                           // dwFlags = AVIF_HASINDEX
        avihFramesPos = fs.Position;
        WriteU32(0);                              // dwTotalFrames 回填
        WriteU32(0);                              // dwInitialFrames
        WriteU32(withAudio ? 2u : 1u);            // dwStreams
        WriteU32((uint)(width * height * 3));     // dwSuggestedBufferSize
        WriteU32((uint)width);
        WriteU32((uint)height);
        for (int i = 0; i < 4; i++) WriteU32(0);

        // ---- 视频流 ----
        WriteFourCC("LIST");
        WriteU32(4 + 8 + 56 + 8 + 40);
        WriteFourCC("strl");

        WriteFourCC("strh");
        WriteU32(56);
        WriteFourCC("vids");
        WriteFourCC("MJPG");
        WriteU32(0);                                   // dwFlags
        WriteU16(0); WriteU16(0);                      // wPriority / wLanguage
        WriteU32(0);                                   // dwInitialFrames
        WriteU32(1);                                   // dwScale
        WriteU32((uint)this.fps);                      // dwRate
        WriteU32(0);                                   // dwStart
        videoStrhLengthPos = fs.Position;
        WriteU32(0);                                   // dwLength 回填
        WriteU32((uint)(width * height * 3));          // dwSuggestedBufferSize
        WriteU32(0xFFFFFFFF);                          // dwQuality = -1
        WriteU32(0);                                   // dwSampleSize
        WriteU16(0); WriteU16(0); WriteU16((ushort)width); WriteU16((ushort)height);   // rcFrame

        WriteFourCC("strf");
        WriteU32(40);
        WriteU32(40);                                  // biSize
        WriteU32((uint)width);
        WriteU32((uint)height);
        WriteU16(1);                                   // biPlanes
        WriteU16(24);                                  // biBitCount
        WriteFourCC("MJPG");                           // biCompression
        WriteU32((uint)(width * height * 3));          // biSizeImage
        WriteU32(0); WriteU32(0); WriteU32(0); WriteU32(0);

        // ---- 音频流 ----
        if (withAudio)
        {
            WriteFourCC("LIST");
            WriteU32(4 + 8 + 56 + 8 + 18);
            WriteFourCC("strl");

            WriteFourCC("strh");
            WriteU32(56);
            WriteFourCC("auds");
            WriteU32(0);                               // fccHandler
            WriteU32(0);
            WriteU16(0); WriteU16(0);
            WriteU32(0);
            WriteU32((uint)AudioCapture.FrameBytes);                        // dwScale = blockAlign
            WriteU32((uint)(AudioCapture.SampleRate * AudioCapture.FrameBytes));  // dwRate
            WriteU32(0);
            audioStrhLengthPos = fs.Position;
            WriteU32(0);                               // dwLength 回填（单位：块）
            WriteU32(8192);                            // dwSuggestedBufferSize
            WriteU32(0xFFFFFFFF);
            WriteU32((uint)AudioCapture.FrameBytes);   // dwSampleSize
            WriteU16(0); WriteU16(0); WriteU16(0); WriteU16(0);

            WriteFourCC("strf");
            WriteU32(18);                              // WAVEFORMATEX（cbSize=0 时 18 字节）
            WriteU16(1);                               // WAVE_FORMAT_PCM
            WriteU16((ushort)AudioCapture.Channels);
            WriteU32(AudioCapture.SampleRate);
            WriteU32((uint)(AudioCapture.SampleRate * AudioCapture.FrameBytes));   // nAvgBytesPerSec
            WriteU16((ushort)AudioCapture.FrameBytes);         // nBlockAlign
            WriteU16((ushort)AudioCapture.BitsPerSample);
            WriteU16(0);
        }

        // ---- movi ----
        moviListPos = fs.Position;
        WriteFourCC("LIST");
        WriteU32(0);                                   // 回填
        WriteFourCC("movi");
    }

    // ---------- 写帧 ----------

    /// <param name="frame">BGRA、自下而上（和给 MF 的格式一样）</param>
    public void WriteFrame(byte[] frame, long time, long duration)
    {
        if (closed) return;
        var jpg = EncodeJpeg(frame);
        if (jpg.Length > maxFrameBytes) maxFrameBytes = jpg.Length;
        WriteChunk("00dc", jpg);
        riFrames++;
    }

    public void WriteAudio(byte[] pcm)
    {
        if (closed || !withAudio || pcm == null || pcm.Length == 0) return;
        WriteChunk("01wb", pcm);
        audioBytes += pcm.Length;
    }

    void WriteChunk(string ckid, byte[] data)
    {
        entries.Add((ckid, fs.Position));
        WriteFourCC(ckid);
        WriteU32((uint)data.Length);
        bw.Write(data);
        if ((data.Length & 1) == 1) bw.Write((byte)0);   // 块按 2 字节对齐
    }

    byte[] EncodeJpeg(byte[] bgra)
    {
        // BGRA（自下而上）→ 24bpp BGR（自上而下）
        var data = bmp.LockBits(new Rectangle(0, 0, width, height),
                                ImageLockMode.WriteOnly, PixelFormat.Format24bppRgb);
        try
        {
            unsafe
            {
                byte* dst0 = (byte*)data.Scan0;
                int stride = data.Stride;
                for (int y = 0; y < height; y++)
                {
                    byte* d = dst0 + (long)y * stride;
                    byte* s = null;
                    fixed (byte* s0 = bgra)
                    {
                        s = s0 + (long)(height - 1 - y) * width * 4;
                        for (int x = 0; x < width; x++)
                        {
                            d[x * 3 + 0] = s[x * 4 + 0];   // B
                            d[x * 3 + 1] = s[x * 4 + 1];   // G
                            d[x * 3 + 2] = s[x * 4 + 2];   // R
                        }
                    }
                }
            }
        }
        finally { bmp.UnlockBits(data); }

        using var ms = new MemoryStream();
        bmp.Save(ms, jpeg, jpegParams);
        return ms.ToArray();
    }

    // ---------- 收尾 ----------

    public void Close()
    {
        if (closed) return;
        closed = true;

        long moviEnd = fs.Position;

        // idx1
        WriteFourCC("idx1");
        WriteU32((uint)(entries.Count * 16));
        long moviFourCC = moviListPos + 8;          // 'movi' 四字符码的位置
        foreach (var e in entries)
        {
            WriteFourCC(e.ckid);
            WriteU32(0x10);                          // AVIIF_KEYFRAME
            WriteU32((uint)(e.headerPos - moviFourCC));
            WriteU32(0);                             // dwChunkLength 已可省略，填 0 也能播
        }

        long fileEnd = fs.Position;

        // 回填各个长度
        Patch(moviListPos + 4, (uint)(moviEnd - moviListPos - 8));
        Patch(hdrlListPos + 4, (uint)(moviListPos - hdrlListPos - 8));
        Patch(riffSizePos, (uint)(fileEnd - 8));
        Patch(avihFramesPos, (uint)riFrames);
        Patch(videoStrhLengthPos, (uint)riFrames);
        if (withAudio && audioStrhLengthPos > 0)
            Patch(audioStrhLengthPos, (uint)(audioBytes / AudioCapture.FrameBytes));

        bw.Flush();
        fs.Flush();
        fs.Dispose();
    }

    void Patch(long pos, uint value)
    {
        long back = fs.Position;
        fs.Position = pos;
        bw.Write(value);
        bw.Flush();
        fs.Position = back;
    }

    public void Abort()
    {
        closed = true;
        try { fs.Dispose(); } catch (Exception) { }
    }

    public void Dispose()
    {
        try { if (!closed) Close(); } catch (Exception) { }
        try { bmp?.Dispose(); } catch (Exception) { }
        try { jpegParams?.Dispose(); } catch (Exception) { }
    }

    // ---------- 小工具 ----------

    void WriteFourCC(string s)
    {
        var b = Encoding.ASCII.GetBytes(s);
        if (b.Length == 4) { bw.Write(b); return; }
        var tmp = new byte[4] { (byte)' ', (byte)' ', (byte)' ', (byte)' ' };
        Array.Copy(b, tmp, Math.Min(4, b.Length));
        bw.Write(tmp);
    }

    void WriteU32(uint v) => bw.Write(v);
    void WriteU16(ushort v) => bw.Write(v);
}