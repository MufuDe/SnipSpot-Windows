using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace SnipSpot;

/// <summary>用 Media Foundation Source Reader 解码我们自己录出来的 MP4</summary>
sealed class VideoSource : IDisposable
{
    IMFSourceReader reader;
    int strideBytes;
    long durationTicks;

    public int Width { get; private set; }
    public int Height { get; private set; }
    public bool HasAudio { get; private set; }
    public long DurationHns => durationTicks;

    public VideoSource(string path, bool videoOnly = false)
    {
        int hr = MFStartup((2 << 16) | 0x70, 0);
        if (hr < 0) Marshal.ThrowExceptionForHR(hr);

        hr = MFCreateSourceReaderFromURL(path, IntPtr.Zero, out reader);
        if (hr < 0 || reader == null) throw new InvalidOperationException("打不开这个视频（0x" + hr.ToString("X8") + "）");

        reader.SetStreamSelection(ALL_STREAMS, false);

        // 视频：第 0 路，要求解成 RGB32
        reader.SetStreamSelection(0, true);
        if (reader.GetNativeMediaType(0, 0, out var native) != 0 || native == null)
            throw new InvalidOperationException("这个文件里没有视频轨");
        ulong size = AttrU64(native, MF_MT_FRAME_SIZE);
        Width = (int)(size >> 32);
        Height = (int)(size & 0xFFFFFFFF);
        Release(native);
        if (Width <= 0 || Height <= 0) throw new InvalidOperationException("视频尺寸不对");

        MFCreateMediaType(out var rgb);
        rgb.SetGUID(MF_MT_MAJOR_TYPE, MFMediaType_Video);
        rgb.SetGUID(MF_MT_SUBTYPE, MFVideoFormat_RGB32);
        rgb.SetUINT64(MF_MT_FRAME_SIZE, ((ulong)(uint)Width << 32) | (uint)Height);
        rgb.SetUINT32(MF_MT_INTERLACE_MODE, 2);
        hr = reader.SetCurrentMediaType(0, IntPtr.Zero, rgb);
        Release(rgb);
        if (hr < 0) throw new InvalidOperationException("无法解码成 RGB（0x" + hr.ToString("X8") + "）");

        reader.GetCurrentMediaType(0, out var cur);
        if (cur != null)
        {
            uint stride = AttrU32(cur, MF_MT_DEFAULT_STRIDE);
            strideBytes = (int)stride;   // 负数表示自下而上
            Release(cur);
        }
        if (strideBytes == 0) strideBytes = Width * 4;

        // 音频：第 1 路，要求解成 44.1k 单声道 16bit
        if (!videoOnly && reader.GetNativeMediaType(1, 0, out var anative) == 0 && anative != null)
        {
            Release(anative);
            reader.SetStreamSelection(1, true);
            MFCreateMediaType(out var pcm);
            pcm.SetGUID(MF_MT_MAJOR_TYPE, MFMediaType_Audio);
            pcm.SetGUID(MF_MT_SUBTYPE, MFAudioFormat_PCM);
            pcm.SetUINT32(MF_MT_AUDIO_NUM_CHANNELS, 1);
            pcm.SetUINT32(MF_MT_AUDIO_SAMPLES_PER_SECOND, 44100);
            pcm.SetUINT32(MF_MT_AUDIO_BITS_PER_SAMPLE, 16);
            pcm.SetUINT32(MF_MT_AUDIO_BLOCK_ALIGNMENT, 2);
            pcm.SetUINT32(MF_MT_AUDIO_AVG_BYTES_PER_SECOND, 44100 * 2);
            hr = reader.SetCurrentMediaType(1, IntPtr.Zero, pcm);
            Release(pcm);
            HasAudio = hr >= 0;
            if (!HasAudio) reader.SetStreamSelection(1, false);
        }
    }

    /// <summary>读下一帧画面（BGRA，自下而上，和写入器输入一致）。返回 false 表示到底了</summary>
    public bool ReadFrame(out byte[] frame, out long time)
    {
        frame = null;
        time = 0;
        while (true)
        {
            int hr = reader.ReadSample(0, 0, out int actual, out int flags, out long ts, out var sample);
            if (hr < 0) return false;
            if ((flags & MF_SOURCE_READERF_ENDOFSTREAM) != 0) return false;
            if (sample == null) continue;

            try
            {
                sample.ConvertToContiguousBuffer(out var buffer);
                if (buffer == null) continue;
                try
                {
                    buffer.Lock(out var ptr, out _, out uint length);
                    try
                    {
                        frame = ToBottomUp(ptr, (int)length);
                        time = ts;
                    }
                    finally { buffer.Unlock(); }
                }
                finally { Release(buffer); }
                return frame != null;
            }
            finally { Release(sample); }
        }
    }

    /// <summary>读下一段音频（16bit 单声道 44.1kHz）</summary>
    public bool ReadAudio(out byte[] pcm, out long time)
    {
        pcm = null;
        time = 0;
        while (true)
        {
            int hr = reader.ReadSample(1, 0, out _, out int flags, out long ts, out var sample);
            if (hr < 0) return false;
            if ((flags & MF_SOURCE_READERF_ENDOFSTREAM) != 0) return false;
            if (sample == null) continue;
            try
            {
                sample.ConvertToContiguousBuffer(out var buffer);
                if (buffer == null) continue;
                try
                {
                    buffer.Lock(out var ptr, out _, out uint length);
                    try
                    {
                        pcm = new byte[length];
                        Marshal.Copy(ptr, pcm, 0, (int)length);
                        time = ts;
                    }
                    finally { buffer.Unlock(); }
                }
                finally { Release(buffer); }
                return pcm != null && pcm.Length >= 2;
            }
            finally { Release(sample); }
        }
    }

    byte[] ToBottomUp(IntPtr src, int length)
    {
        int rowBytes = Math.Abs(strideBytes);
        int w = Math.Min(rowBytes, Width * 4);
        var dst = new byte[Width * 4 * Height];
        // MF 的 RGB32 用 DIB 约定：正的 stride = 自下而上，负的 = 自上而下
        bool srcBottomUp = strideBytes > 0;
        for (int y = 0; y < Height; y++)   // y 是目标行，0 = 最下面一行
        {
            int srcRow = srcBottomUp ? y : (Height - 1 - y);
            int srcOffset = srcRow * rowBytes;
            int copy = Math.Min(w, Math.Max(0, length - srcOffset));
            if (copy <= 0) break;
            Marshal.Copy(src + srcOffset, dst, y * Width * 4, copy);
        }
        return dst;
    }

    public void Dispose()
    {
        try { if (reader != null) Release(reader); } catch (Exception) { }
        reader = null;
        try { MFShutdown(); } catch (Exception) { }
    }

    static void Release(object o) { try { if (o != null) Marshal.ReleaseComObject(o); } catch (Exception) { } }

    // ---------- 属性读取 ----------
    static ulong AttrU64(IMFMediaType a, Guid key)
    {
        IntPtr gp = Marshal.AllocHGlobal(16), vp = Marshal.AllocHGlobal(8);
        try
        {
            Marshal.StructureToPtr(key, gp, false);
            a.GetUINT64(gp, vp);
            return (ulong)Marshal.ReadInt64(vp);
        }
        finally { Marshal.FreeHGlobal(gp); Marshal.FreeHGlobal(vp); }
    }

    static uint AttrU32(IMFMediaType a, Guid key)
    {
        IntPtr gp = Marshal.AllocHGlobal(16), vp = Marshal.AllocHGlobal(4);
        try
        {
            Marshal.StructureToPtr(key, gp, false);
            a.GetUINT32(gp, vp);
            return (uint)Marshal.ReadInt32(vp);
        }
        finally { Marshal.FreeHGlobal(gp); Marshal.FreeHGlobal(vp); }
    }

    // ---------- P/Invoke ----------
    const int ALL_STREAMS = unchecked((int)0xFFFFFFFE);
    const int MF_SOURCE_READERF_ENDOFSTREAM = 0x2;

    static readonly Guid MF_MT_FRAME_SIZE = new Guid("1652c33d-d6b2-4012-b834-72030849a37d");
    static readonly Guid MF_MT_DEFAULT_STRIDE = new Guid("644b4e48-1e02-4516-b0eb-c01ca9d49ac6");
    static readonly Guid MF_MT_MAJOR_TYPE = new Guid("48eba18e-f8c9-4687-bf11-0a74c9f96a8f");
    static readonly Guid MF_MT_SUBTYPE = new Guid("f7e34c9a-42e8-4714-b74b-cb29d72c35e5");
    static readonly Guid MF_MT_INTERLACE_MODE = new Guid("e2724bb8-e676-4806-b4b2-a8d6efb44ccd");
    static readonly Guid MF_MT_AUDIO_NUM_CHANNELS = new Guid("37e48bf5-645e-4c5b-89de-ada9e29b696a");
    static readonly Guid MF_MT_AUDIO_SAMPLES_PER_SECOND = new Guid("5faeeae7-0290-4c31-9e8a-c534f68d9dba");
    static readonly Guid MF_MT_AUDIO_BITS_PER_SAMPLE = new Guid("f2deb57f-40fa-4764-aa33-ed4f2d1eb3fe");
    static readonly Guid MF_MT_AUDIO_BLOCK_ALIGNMENT = new Guid("322de230-9eeb-43bd-ab7a-ff412251541d");
    static readonly Guid MF_MT_AUDIO_AVG_BYTES_PER_SECOND = new Guid("1aab75c8-cfef-451c-ab95-ac034b8e1731");
    static readonly Guid MFMediaType_Video = new Guid("73646976-0000-0010-8000-00AA00389B71");
    static readonly Guid MFMediaType_Audio = new Guid("73647561-0000-0010-8000-00AA00389B71");
    static readonly Guid MFVideoFormat_RGB32 = new Guid("00000016-0000-0010-8000-00AA00389B71");
    static readonly Guid MFAudioFormat_PCM = new Guid("00000001-0000-0010-8000-00AA00389B71");

    [DllImport("mfplat.dll", ExactSpelling = true)]
    static extern int MFStartup(int version, int dwFlags);

    [DllImport("mfplat.dll", ExactSpelling = true)]
    static extern int MFShutdown();

    [DllImport("mfreadwrite.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    static extern int MFCreateSourceReaderFromURL(string url, IntPtr attributes, out IMFSourceReader reader);

    [DllImport("mfplat.dll", ExactSpelling = true)]
    static extern int MFCreateMediaType(out IMFMediaType ppMFType);

    [ComImport, Guid("2CD2D921-C447-44A7-A13C-4ADABFC247E3"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMFAttributes
    {
        void GetItem(IntPtr guidKey, IntPtr pValue);
        void GetItemType(IntPtr guidKey, IntPtr pType);
        void CompareItem(IntPtr guidKey, IntPtr value, IntPtr pbResult);
        void Compare(IntPtr pTheirs, int matchType, IntPtr pbResult);
        void GetUINT32(IntPtr guidKey, IntPtr punValue);
        void GetUINT64(IntPtr guidKey, IntPtr punValue);
        void GetDouble(IntPtr guidKey, IntPtr pfValue);
        void GetGUID(IntPtr guidKey, IntPtr pguidValue);
        void GetStringLength(IntPtr guidKey, IntPtr pcchLength);
        void GetString(IntPtr guidKey, IntPtr pwszValue, uint cchBufSize, IntPtr pcchLength);
        void GetAllocatedString(IntPtr guidKey, IntPtr ppwszValue, IntPtr pcchLength);
        void GetBlobSize(IntPtr guidKey, IntPtr pcbBlobSize);
        void GetBlob(IntPtr guidKey, IntPtr pBuf, uint cbBufSize, IntPtr pcbBlobSize);
        void GetAllocatedBlob(IntPtr guidKey, IntPtr ppBuf, IntPtr pcbSize);
        void GetUnknown(IntPtr guidKey, IntPtr riid, IntPtr ppv);
        void SetItem(IntPtr guidKey, IntPtr value);
        void DeleteItem(IntPtr guidKey);
        void DeleteAllItems();
        void SetUINT32([MarshalAs(UnmanagedType.LPStruct)] Guid guidKey, uint unValue);
        void SetUINT64([MarshalAs(UnmanagedType.LPStruct)] Guid guidKey, ulong unValue);
        void SetDouble([MarshalAs(UnmanagedType.LPStruct)] Guid guidKey, double fValue);
        void SetGUID([MarshalAs(UnmanagedType.LPStruct)] Guid guidKey, [MarshalAs(UnmanagedType.LPStruct)] Guid guidValue);
        void SetString([MarshalAs(UnmanagedType.LPStruct)] Guid guidKey, [MarshalAs(UnmanagedType.LPWStr)] string wszValue);
        void SetBlob(IntPtr guidKey, IntPtr pBuf, uint cbBufSize);
        void SetUnknown(IntPtr guidKey, IntPtr pUnknown);
        void LockStore();
        void UnlockStore();
        void GetCount(IntPtr pcItems);
        void GetItemByIndex(uint unIndex, IntPtr pguidKey, IntPtr pValue);
        void CopyAllItems(IntPtr pDest);
    }

    [ComImport, Guid("44AE0FA8-EA31-4109-8D2E-4CAE4997C555"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMFMediaType
    {
        void GetItem(IntPtr guidKey, IntPtr pValue);
        void GetItemType(IntPtr guidKey, IntPtr pType);
        void CompareItem(IntPtr guidKey, IntPtr value, IntPtr pbResult);
        void Compare(IntPtr pTheirs, int matchType, IntPtr pbResult);
        void GetUINT32(IntPtr guidKey, IntPtr punValue);
        void GetUINT64(IntPtr guidKey, IntPtr punValue);
        void GetDouble(IntPtr guidKey, IntPtr pfValue);
        void GetGUID(IntPtr guidKey, IntPtr pguidValue);
        void GetStringLength(IntPtr guidKey, IntPtr pcchLength);
        void GetString(IntPtr guidKey, IntPtr pwszValue, uint cchBufSize, IntPtr pcchLength);
        void GetAllocatedString(IntPtr guidKey, IntPtr ppwszValue, IntPtr pcchLength);
        void GetBlobSize(IntPtr guidKey, IntPtr pcbBlobSize);
        void GetBlob(IntPtr guidKey, IntPtr pBuf, uint cbBufSize, IntPtr pcbBlobSize);
        void GetAllocatedBlob(IntPtr guidKey, IntPtr ppBuf, IntPtr pcbSize);
        void GetUnknown(IntPtr guidKey, IntPtr riid, IntPtr ppv);
        void SetItem(IntPtr guidKey, IntPtr value);
        void DeleteItem(IntPtr guidKey);
        void DeleteAllItems();
        void SetUINT32([MarshalAs(UnmanagedType.LPStruct)] Guid guidKey, uint unValue);
        void SetUINT64([MarshalAs(UnmanagedType.LPStruct)] Guid guidKey, ulong unValue);
        void SetDouble([MarshalAs(UnmanagedType.LPStruct)] Guid guidKey, double fValue);
        void SetGUID([MarshalAs(UnmanagedType.LPStruct)] Guid guidKey, [MarshalAs(UnmanagedType.LPStruct)] Guid guidValue);
        void SetString([MarshalAs(UnmanagedType.LPStruct)] Guid guidKey, [MarshalAs(UnmanagedType.LPWStr)] string wszValue);
        void SetBlob(IntPtr guidKey, IntPtr pBuf, uint cbBufSize);
        void SetUnknown(IntPtr guidKey, IntPtr pUnknown);
        void LockStore();
        void UnlockStore();
        void GetCount(IntPtr pcItems);
        void GetItemByIndex(uint unIndex, IntPtr pguidKey, IntPtr pValue);
        void CopyAllItems(IntPtr pDest);
    }

    [ComImport, Guid("045FA593-8799-42B8-BC8D-8968C6453507"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMFMediaBuffer
    {
        void Lock(out IntPtr ppbBuffer, out uint pcbMaxLength, out uint pcbCurrentLength);
        void Unlock();
        void GetCurrentLength(out uint pcbCurrentLength);
        void SetCurrentLength(uint cbCurrentLength);
        void GetMaxLength(out uint pcbMaxLength);
    }

    [ComImport, Guid("C40A00F2-B93A-4D80-AE8C-5AE634DFED1E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMFSample
    {
        void GetItem(IntPtr guidKey, IntPtr pValue);
        void GetItemType(IntPtr guidKey, IntPtr pType);
        void CompareItem(IntPtr guidKey, IntPtr value, IntPtr pbResult);
        void Compare(IntPtr pTheirs, int matchType, IntPtr pbResult);
        void GetUINT32(IntPtr guidKey, IntPtr punValue);
        void GetUINT64(IntPtr guidKey, IntPtr punValue);
        void GetDouble(IntPtr guidKey, IntPtr pfValue);
        void GetGUID(IntPtr guidKey, IntPtr pguidValue);
        void GetStringLength(IntPtr guidKey, IntPtr pcchLength);
        void GetString(IntPtr guidKey, IntPtr pwszValue, uint cchBufSize, IntPtr pcchLength);
        void GetAllocatedString(IntPtr guidKey, IntPtr ppwszValue, IntPtr pcchLength);
        void GetBlobSize(IntPtr guidKey, IntPtr pcbBlobSize);
        void GetBlob(IntPtr guidKey, IntPtr pBuf, uint cbBufSize, IntPtr pcbBlobSize);
        void GetAllocatedBlob(IntPtr guidKey, IntPtr ppBuf, IntPtr pcbSize);
        void GetUnknown(IntPtr guidKey, IntPtr riid, IntPtr ppv);
        void SetItem(IntPtr guidKey, IntPtr value);
        void DeleteItem(IntPtr guidKey);
        void DeleteAllItems();
        void SetUINT32([MarshalAs(UnmanagedType.LPStruct)] Guid guidKey, uint unValue);
        void SetUINT64([MarshalAs(UnmanagedType.LPStruct)] Guid guidKey, ulong unValue);
        void SetDouble([MarshalAs(UnmanagedType.LPStruct)] Guid guidKey, double fValue);
        void SetGUID([MarshalAs(UnmanagedType.LPStruct)] Guid guidKey, [MarshalAs(UnmanagedType.LPStruct)] Guid guidValue);
        void SetString([MarshalAs(UnmanagedType.LPStruct)] Guid guidKey, [MarshalAs(UnmanagedType.LPWStr)] string wszValue);
        void SetBlob(IntPtr guidKey, IntPtr pBuf, uint cbBufSize);
        void SetUnknown(IntPtr guidKey, IntPtr pUnknown);
        void LockStore();
        void UnlockStore();
        void GetCount(IntPtr pcItems);
        void GetItemByIndex(uint unIndex, IntPtr pguidKey, IntPtr pValue);
        void CopyAllItems(IntPtr pDest);
        void GetSampleFlags(out uint pdwSampleFlags);
        void SetSampleFlags(uint dwSampleFlags);
        void GetSampleTime(out long phnsSampleTime);
        void SetSampleTime(long hnsSampleTime);
        void GetSampleDuration(out long phnsSampleDuration);
        void SetSampleDuration(long hnsSampleDuration);
        void GetBufferCount(out uint pdwBufferCount);
        void GetBufferByIndex(uint dwIndex, out IMFMediaBuffer ppBuffer);
        void ConvertToContiguousBuffer(out IMFMediaBuffer ppBuffer);
        void AddBuffer(IMFMediaBuffer pBuffer);
        void RemoveBufferByIndex(uint dwIndex);
        void RemoveAllBuffers();
        void GetTotalLength(out uint pcbTotalLength);
        void CopyToBuffer(IMFMediaBuffer pBuffer);
    }

    [ComImport, Guid("70AE66F2-C809-4E4F-8915-BDCB406B7993"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMFSourceReader
    {
        [PreserveSig] int GetStreamSelection(int dwStreamIndex, [MarshalAs(UnmanagedType.Bool)] out bool pfSelected);
        [PreserveSig] int SetStreamSelection(int dwStreamIndex, [MarshalAs(UnmanagedType.Bool)] bool fSelected);
        [PreserveSig] int GetNativeMediaType(int dwStreamIndex, int dwMediaTypeIndex, out IMFMediaType ppMediaType);
        [PreserveSig] int GetCurrentMediaType(int dwStreamIndex, out IMFMediaType ppMediaType);
        [PreserveSig] int SetCurrentMediaType(int dwStreamIndex, IntPtr pdwReserved, IMFMediaType pMediaType);
        [PreserveSig] int SetCurrentPosition(ref Guid guidTimeFormat, IntPtr pvarPosition);
        [PreserveSig] int ReadSample(int dwStreamIndex, int dwControlFlags, out int pdwActualStreamIndex,
                                     out int pdwStreamFlags, out long pllTimestamp, out IMFSample ppSample);
    }
}

/// <summary>导出：掐头去尾 / 倍速 → MP4；→ GIF</summary>
static class VideoExporter
{
    public static void ExportMp4(string src, string dest, double startSec, double endSec, double speed, int fps,
                                 Action<double> progress, Func<bool> cancelled, List<VideoTextLayer> textLayers = null,
                                 List<VideoZoomLayer> zoomLayers = null,
                                 List<VideoMaskLayer> maskLayers = null,
                                 List<VideoFreezeLayer> freezeLayers = null,
                                 List<VideoDrawLayer> drawLayers = null)
    {
        using var reader = new VideoSource(src, videoOnly: speed != 1.0);
        long srcStart = (long)(startSec * 10_000_000);
        long srcEnd = (long)(endSec * 10_000_000);
        if (srcEnd <= srcStart) srcEnd = srcStart + 10_000_000;

        // 定格会拉长输出：先算出"多出来多少秒"，总帧数要按它算
        var freeze = new FreezeMap(freezeLayers, startSec, endSec);
        double outSeconds = (srcEnd - srcStart) / 10_000_000.0 / speed + freeze.Extra;
        long totalFrames = Math.Max(1, (long)Math.Ceiling(outSeconds * fps));
        long frameDur = 10_000_000L / fps;

        bool withAudio = speed == 1.0 && reader.HasAudio;
        var writer = new Mp4Writer(dest, reader.Width, reader.Height, fps, withAudio);
        try
        {
            long outIdx = 0;
            byte[] current = null;
            long currentTs = srcStart;

            // 文字图层按「原片时间」判可见区间，所以这里传的是源帧时间戳
            void Emit(byte[] frame, long srcTs, long idx)
            {
                var f = VideoFx.Apply(frame, reader.Width, reader.Height, textLayers, zoomLayers, maskLayers, drawLayers, srcTs / 10_000_000.0);
                writer.WriteFrame(f, idx * frameDur, frameDur);
            }

            while (outIdx < totalFrames)
            {
                if (cancelled != null && cancelled()) { writer.Abort(); try { System.IO.File.Delete(dest); } catch (Exception) { } return; }
                if (!reader.ReadFrame(out var frame, out var ts))
                {
                    // 源到头了就用最后一帧补齐
                    if (current == null) break;
                    while (outIdx < totalFrames)
                    {
                        Emit(current, currentTs, outIdx);
                        outIdx++;
                    }
                    break;
                }
                if (ts < srcStart) continue;
                current = frame;
                currentTs = ts;
                while (outIdx < totalFrames)
                {
                    // 输出时间 → 原片时间（定格段里停在原地）
                    double want = (srcStart + freeze.SrcAt(outIdx * (double)frameDur / 10_000_000.0, startSec, speed) * 10_000_000.0);
                    if (want > ts) break;
                    Emit(current, ts, outIdx);
                    outIdx++;
                }
                if (progress != null && (outIdx % 10 == 0)) progress(Math.Min(0.92, outIdx / (double)totalFrames));
                if (ts >= srcEnd) break;
            }

            if (current != null)
            {
                while (outIdx < totalFrames)
                {
                    Emit(current, currentTs, outIdx);
                    outIdx++;
                }
            }

            // 声音：只有原速才带（倍速不动音轨，避免变调/对不上）
            if (withAudio)
            {
                using var audio = new VideoSource(src);
                if (audio.HasAudio)
                {
                    long silenceWritten = 0;   // 已经补过多少字节静音
                    while (audio.ReadAudio(out var pcm, out var ts))
                    {
                        if (cancelled != null && cancelled()) break;
                        if (ts < srcStart) continue;
                        if (ts >= srcEnd) break;

                        // 定格段没有声音：按定格时间补静音，保证后面的声音不错位
                        if (freeze.Any)
                        {
                            long need = (long)(freeze.SilenceBefore(ts / 10_000_000.0) * AudioCapture.SampleRate * AudioCapture.FrameBytes);
                            if (need > silenceWritten)
                            {
                                long gap = need - silenceWritten;
                                gap -= gap % 2;
                                if (gap > 0)
                                {
                                    writer.WriteAudio(new byte[gap]);
                                    silenceWritten += gap;
                                }
                            }
                        }
                        writer.WriteAudio(pcm);
                    }
                }
            }

            writer.Close();
            progress?.Invoke(1.0);
        }
        finally
        {
            writer.Dispose();
        }
    }

    public static void ExportGif(string src, string dest, double startSec, double endSec, double speed,
                                 int gifFps, Action<double> progress, Func<bool> cancelled, List<VideoTextLayer> textLayers = null,
                                 List<VideoZoomLayer> zoomLayers = null,
                                 List<VideoMaskLayer> maskLayers = null,
                                 List<VideoFreezeLayer> freezeLayers = null,
                                 List<VideoDrawLayer> drawLayers = null)
    {
        using var reader = new VideoSource(src, videoOnly: true);
        long srcStart = (long)(startSec * 10_000_000);
        long srcEnd = (long)(endSec * 10_000_000);
        if (srcEnd <= srcStart) srcEnd = srcStart + 1_000_000;

        var freeze = new FreezeMap(freezeLayers, startSec, endSec);
        double outSeconds = (srcEnd - srcStart) / 10_000_000.0 / speed + freeze.Extra;
        int maxFrames = 240;                       // 24 秒左右，防止 GIF 太大
        int total = Math.Min(maxFrames, Math.Max(1, (int)Math.Ceiling(outSeconds * gifFps)));
        long frameDur = 10_000_000L / gifFps;

        int scaleW = Math.Min(480, reader.Width);
        int scaleH = (int)Math.Round(reader.Height * (double)scaleW / reader.Width);
        if (scaleH % 2 == 1) scaleH--;
        if (scaleH < 2) scaleH = 2;

        var frames = new List<byte[]>();
        byte[] current = null;
        long currentTs = srcStart;
        int idx = 0;

        byte[] Compose(byte[] frame, long srcTs)
        {
            var f = VideoFx.Apply(frame, reader.Width, reader.Height, textLayers, zoomLayers, maskLayers, drawLayers, srcTs / 10_000_000.0);
            return ScaleToRgb(f, reader.Width, reader.Height, scaleW, scaleH);
        }
        while (idx < total && frames.Count < total)
        {
            if (cancelled != null && cancelled()) return;
            if (!reader.ReadFrame(out var frame, out var ts))
            {
                if (current == null) break;
                while (idx < total) { frames.Add(Compose(current, currentTs)); idx++; }
                break;
            }
            if (ts < srcStart) continue;
            current = frame;
            currentTs = ts;
            while (idx < total)
            {
                double want = srcStart + freeze.SrcAt(idx * (double)frameDur / 10_000_000.0, startSec, speed) * 10_000_000.0;
                if (want > ts) break;
                frames.Add(Compose(current, ts));
                idx++;
            }
            progress?.Invoke(Math.Min(0.7, idx / (double)total * 0.7));
            if (ts >= srcEnd) break;
        }
        while (idx < total && current != null) { frames.Add(Compose(current, currentTs)); idx++; }

        if (frames.Count == 0) throw new InvalidOperationException("这段里没有取到画面");
        progress?.Invoke(0.75);
        GifEncoder.Save(dest, scaleW, scaleH, frames, (int)Math.Round(1000.0 / gifFps));
        progress?.Invoke(1.0);
    }

    /// <summary>自下而上的 BGRA → 缩放后的 RGB24（自上而下）</summary>
    static byte[] ScaleToRgb(byte[] bgra, int w, int h, int dw, int dh)
    {
        using var srcBmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        var rect = new Rectangle(0, 0, w, h);
        var data = srcBmp.LockBits(rect, ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        try
        {
            // 源是自下而上的，Bitmap 缺省也是自上而下，所以逐行倒着拷
            for (int y = 0; y < h; y++)
                Marshal.Copy(bgra, (h - 1 - y) * w * 4, data.Scan0 + y * data.Stride, w * 4);
        }
        finally { srcBmp.UnlockBits(data); }

        using var dstBmp = new Bitmap(dw, dh, PixelFormat.Format24bppRgb);
        using (var g = Graphics.FromImage(dstBmp))
        {
            g.InterpolationMode = InterpolationMode.HighQualityBilinear;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.DrawImage(srcBmp, new Rectangle(0, 0, dw, dh));
        }

        var outBytes = new byte[dw * dh * 3];
        var od = dstBmp.LockBits(new Rectangle(0, 0, dw, dh), ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
        try
        {
            for (int y = 0; y < dh; y++)
                Marshal.Copy(od.Scan0 + y * od.Stride, outBytes, y * dw * 3, dw * 3);
        }
        finally { dstBmp.UnlockBits(od); }
        return outBytes;
    }
}