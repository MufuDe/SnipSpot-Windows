using System.Diagnostics;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace SnipSpot;

/// <summary>屏幕录制：GDI 抓帧 + Media Foundation 的 H.264 SinkWriter 直出 MP4</summary>
static class Recorder
{
    public static RecordingSession Current { get; private set; }
    public static bool IsRecording => Current != null;

    public static void StartRegion()
    {
        if (CaptureForm.Open.Count > 0 || IsRecording) return;
        CaptureForm.PresetAbsolute = Rectangle.Empty;
        CaptureForm.OneShotCopy = false;
        CaptureForm.OneShotSave = false;
        CaptureForm.Toast = null;
        CaptureForm.HandoffHint = "单击高亮窗口即开始录制 · 按住拖动可自由框选 · Tab 切换模式 · Esc 取消";
        CaptureForm.OnCommit = (bmp, region) =>
        {
            var r = region;
            if (r.Width < 32 || r.Height < 32)
            {
                RecordingForm.Recorder_Toast?.Invoke("选区太小（至少 32×32），重新按 Ctrl+Shift+R 拖大一点");
                return;
            }
            try { Start(r); }
            catch (Exception ex)
            {
                MessageBox.Show("录制启动失败：" + ex.Message, "SnipSpot 录制",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        };
        CaptureForm.BeginOnAllScreens();
    }

    public static void StartFullScreen()
    {
        if (IsRecording) return;
        Start(Native.VirtualScreen);
    }

    public static void Start(Rectangle region)
    {
        if (IsRecording) return;
        // H.264 要求宽高为偶数
        var r = new Rectangle(region.X, region.Y, Math.Max(32, region.Width & ~1), Math.Max(32, region.Height & ~1));
        if (Config.RecordCountdown)
        {
            // 倒计时直接盖在选区上压暗（和 mac 一样），归零后自己先消失再开录，不会被录进去
            new CountdownForm(3, () => StartNow(r), r, () => { }).Show();
            return;
        }
        StartNow(r);
    }

    static void StartNow(Rectangle r)
    {
        if (IsRecording) return;
        RecordingSession session = null;
        try
        {
            session = new RecordingSession(r, 30);
            // 先把控制条画出来，再起录制线程：窗口建失败就别开始录，只报错一次
            var form = new RecordingForm(session);
            Current = session;
            form.Show();
            session.Start();
        }
        catch (Exception ex)
        {
            try { session?.AbortQuietly(); } catch (Exception) { }
            Current = null;
            CrashLog.Report("录制启动", ex, true);
            MessageBox.Show("录制启动失败：" + ex.Message + "\n\n（系统需要 Media Foundation 的 H.264 编码器，Win10/11 默认自带）",
                "SnipSpot 录制", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    public static void Stop()
    {
        var s = Current;
        if (s == null) return;
        Current = null;
        s.Stop();
    }

    /// <summary>默认保存目录（视频\SnipSpot）</summary>
    public static string DefaultVideosDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "SnipSpot");

    /// <summary>实际保存目录：设置里指定过就用那个，建不出来就退回默认</summary>
    public static string VideosDir
    {
        get
        {
            var custom = (Config.RecordDir ?? "").Trim();
            if (custom.Length > 0)
            {
                try
                {
                    Directory.CreateDirectory(custom);
                    return custom;
                }
                catch (Exception) { }
            }
            var dir = DefaultVideosDir;
            try { Directory.CreateDirectory(dir); } catch (Exception) { }
            return dir;
        }
    }
}

/// <summary>一次录制：后台线程抓帧 → 写 MP4，界面只有一条控制条 + 一圈红框</summary>
class RecordingSession
{
    readonly Rectangle rect;
    readonly int fps;
    string path;   // 可能从 .mp4 改成 .avi（降级到 MJPEG 时）
    readonly int width, height;
    Thread thread;
    volatile bool stopping;
    volatile bool paused;
    long pauseOffset;                 // 暂停累计的 ticks，写帧时间要减掉
    public bool Paused => paused;
    public Bitmap Thumbnail;          // 第一帧缩略图，结束窗用来做预览
    public bool HasAudio { get; private set; }
    AudioCapture mic;
    SystemAudioCapture sysAudio;
    AudioMixer mixer;
    readonly System.Diagnostics.Stopwatch clock = new System.Diagnostics.Stopwatch();

    /// <summary>已录制的时长（不含暂停），音轨按这个时钟匀速出声</summary>
    long RecordedTicks => clock.Elapsed.Ticks - System.Threading.Volatile.Read(ref pauseOffset);
    public TimeSpan Duration { get; private set; }
    public long FileBytes { get; private set; }
    public event Action<TimeSpan> TimeChanged;
    public event Action<string> Finished;
    public event Action<string> Failed;

    public Rectangle Rect => rect;
    public string Path => path;
    /// <summary>真正用上的编码：H.264 MP4 / MJPEG AVI</summary>
    public string Format { get; private set; } = "H.264 MP4";

    public RecordingSession(Rectangle region, int fps)
    {
        rect = region;
        this.fps = Math.Clamp(fps, 10, 60);
        width = region.Width & ~1;
        height = region.Height & ~1;
        path = System.IO.Path.Combine(Recorder.VideosDir,
            "SnipSpot-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".mp4");
    }

    public void Start()
    {
        thread = new Thread(Loop) { IsBackground = true, Name = "SnipSpot-Recorder" };
        thread.Start();
    }

    public void TogglePause()
    {
        paused = !paused;
    }

    /// <summary>还没真正开录就失败时用：只把线程收掉，不弹任何东西</summary>
    public void AbortQuietly()
    {
        stopping = true;
        try { thread?.Join(1500); } catch (Exception) { }
    }

    public void Stop()
    {
        paused = false;
        stopping = true;
        if (thread != null && !thread.Join(4000))
        {
            // 卡住了也不能挂住界面
        }
    }

    static void Toast(string msg)
    {
        try { RecordingForm.Recorder_Toast?.Invoke(msg); } catch (Exception) { }
    }

    void Loop()
    {
        IVideoWriter writer = null;
        clock.Restart();
        var sw = clock;
        long lastTime = 0;
        int frameIndex = 0;
        try
        {
            Thread.Sleep(200);   // 等选框 overlay 彻底消失，别把它录进去

            if (Config.RecordMic)
            {
                mic = new AudioCapture(() => paused || stopping);
                if (!mic.Start())
                {
                    var err = mic.Error;
                    mic.Dispose();
                    mic = null;
                    Toast("麦克风打不开（" + err + "），这条先不录麦克风");
                }
            }
            if (Config.RecordSystem)
            {
                sysAudio = new SystemAudioCapture(() => paused || stopping);
                if (!sysAudio.Start())
                {
                    var err = sysAudio.Error;
                    sysAudio.Dispose();
                    sysAudio = null;
                    Toast("系统声音打不开（" + err + "），这条先不录系统声音");
                }
            }
            if (mic != null || sysAudio != null)
            {
                mixer = new AudioMixer(mic, sysAudio, () => RecordedTicks);
                mixer.Start();
            }
            bool wantAudio = mixer != null;
            try
            {
                writer = new Mp4Writer(path, width, height, this.fps, wantAudio);
                HasAudio = writer.AudioEnabled && wantAudio;
                Format = "H.264 MP4";
            }
            catch (Exception exMp4)
            {
                // 这台机器上没有可用的 H.264 编码器（精简版 / N 版常见）：
                // 退到 MJPEG + AVI，只靠 GDI+ 的 JPEG 编码器，任何 Windows 都能跑。
                var avi = System.IO.Path.ChangeExtension(path, ".avi");
                try
                {
                    writer = new AviMjpegWriter(avi, width, height, this.fps, wantAudio);
                    path = avi;
                    HasAudio = wantAudio;
                    Format = "MJPEG AVI";
                    Toast("这台机器没有可用的 H.264 编码器，已自动改用 MJPEG（AVI）录制，文件会明显大一些");
                }
                catch (Exception exAvi)
                {
                    throw new InvalidOperationException(
                        "两种编码都启动失败：\r\n· MP4：" + exMp4.Message + "\r\n· AVI：" + exAvi.Message);
                }
            }

            using var bmp = new Bitmap(width, height, PixelFormat.Format32bppRgb);
            using var g = Graphics.FromImage(bmp);
            var frame = new byte[width * height * 4];
            long frameTicks = TimeSpan.TicksPerSecond / this.fps;

            while (!stopping)
            {
                // 暂停：不写帧，也不计时（停下时画面和时长都原地不动）
                if (paused)
                {
                    long p0 = sw.Elapsed.Ticks;
                    while (paused && !stopping) Thread.Sleep(10);
                    pauseOffset += sw.Elapsed.Ticks - p0;
                    continue;
                }

                long recorded = sw.Elapsed.Ticks - pauseOffset;
                long target = frameIndex * frameTicks;
                while (!stopping && !paused && sw.Elapsed.Ticks - pauseOffset < target) Thread.Sleep(1);
                if (stopping) break;
                if (paused) continue;

                try
                {
                    g.CopyFromScreen(rect.Left, rect.Top, 0, 0, new Size(width, height), CopyPixelOperation.SourceCopy);
                }
                catch (Exception)
                {
                    // 屏幕锁了 / 分辨率变了：这一帧跳过，别让录制崩掉
                    frameIndex++;
                    continue;
                }

                // 顺带把混好的声音写给音轨
                if (mixer != null)
                {
                    while (mixer.Out.TryDequeue(out var pcm)) writer.WriteAudio(pcm);
                }

                FlipIntoFrame(bmp, frame);
                if (Thumbnail == null) Thumbnail = new Bitmap(bmp);
                long now = sw.Elapsed.Ticks - pauseOffset;
                long duration = Math.Max(1, now - lastTime);
                writer.WriteFrame(frame, lastTime, duration);
                lastTime = now;
                frameIndex++;

                if (frameIndex % 6 == 0)
                {
                    Duration = TimeSpan.FromTicks(lastTime);
                    var t = Duration;
                    try { TimeChanged?.Invoke(t); } catch (Exception) { }
                }
            }

            if (mixer != null)
            {
                while (mixer.Out.TryDequeue(out var pcm)) writer.WriteAudio(pcm);
            }

            if (lastTime == 0)
            {
                // 一帧都没录到：至少写一帧，避免生成坏文件
                writer.WriteFrame(new byte[width * height * 4], 0, frameTicks);
            }
            writer.Close();
            Duration = TimeSpan.FromTicks(Math.Max(0, lastTime));
            try { FileBytes = new FileInfo(path).Length; } catch (Exception) { }
            try { Finished?.Invoke(path); } catch (Exception) { }
        }
        catch (Exception ex)
        {
            try { writer?.Abort(); } catch (Exception) { }
            try { if (File.Exists(path)) File.Delete(path); } catch (Exception) { }
            try { Failed?.Invoke(ex.Message); } catch (Exception) { }
        }
        finally
        {
            try { mixer?.Dispose(); } catch (Exception) { }
            try { mic?.Dispose(); } catch (Exception) { }
            try { sysAudio?.Dispose(); } catch (Exception) { }
            try { writer?.Dispose(); } catch (Exception) { }
        }
    }

    /// <summary>Bitmap 是自上而下的 BGRA；MF 的 RGB32 输入要自下而上，这里顺手翻过来</summary>
    static unsafe void FlipIntoFrame(Bitmap bmp, byte[] frame)
    {
        var data = bmp.LockBits(new Rectangle(0, 0, bmp.Width, bmp.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
        try
        {
            int stride = data.Stride;
            int rowBytes = bmp.Width * 4;
            byte* src = (byte*)data.Scan0;
            fixed (byte* dst0 = frame)
            {
                for (int y = 0; y < bmp.Height; y++)
                {
                    byte* s = src + (long)y * stride;
                    byte* d = dst0 + (long)(bmp.Height - 1 - y) * rowBytes;
                    Buffer.MemoryCopy(s, d, rowBytes, rowBytes);
                }
            }
        }
        finally
        {
            bmp.UnlockBits(data);
        }
    }
}

/// <summary>录制写入器的统一接口：正常走 MF 出 H.264 MP4，机器不支持时降级成 MJPEG AVI</summary>
interface IVideoWriter : IDisposable
{
    bool AudioEnabled { get; }
    void WriteFrame(byte[] frame, long time, long duration);
    void WriteAudio(byte[] pcm);
    void Close();
    void Abort();
}

/// <summary>Media Foundation 的 IMFSinkWriter 包装：RGB32 进、H.264 MP4 出</summary>
sealed class Mp4Writer : IVideoWriter
{
    IMFSinkWriter writer;
    int streamIndex;
    int width, height;
    long bufferSize;

    int audioStream = -1;
    long audioBytes;
    public bool AudioEnabled => audioStream >= 0;

    public Mp4Writer(string path, int w, int h, int fps, bool withAudio = false)
    {
        width = w & ~1;
        height = h & ~1;
        if (width < 16 || height < 16) throw new InvalidOperationException("录制区域太小");

        int mfVersion = (2 << 16) | 0x70;
        Stage("初始化 Media Foundation", () =>
        {
            int hr0 = MFStartup(mfVersion, 0);
            if (hr0 < 0) Marshal.ThrowExceptionForHR(hr0);
        });

        Stage("创建 MP4 写入器（mp4 分流器）", () =>
        {
            int hr1 = MFCreateSinkWriterFromURL(path, IntPtr.Zero, IntPtr.Zero, out writer);
            if (hr1 < 0 || writer == null)
                throw new InvalidOperationException("返回 0x" + hr1.ToString("X8"));
        });

        ulong rate = (ulong)fps;
        ulong frameSize = ((ulong)(uint)width << 32) | (uint)height;
        ulong frameRate = (rate << 32) | 1;

        // 输出：H.264
        MFCreateMediaType(out var outType);
        outType.SetGUID(MF_MT_MAJOR_TYPE, MFMediaType_Video);
        outType.SetGUID(MF_MT_SUBTYPE, MFVideoFormat_H264);
        outType.SetUINT32(MF_MT_AVG_BITRATE, (uint)Math.Clamp((long)width * height * fps * 7 / 100, 1_500_000, 12_000_000));
        outType.SetUINT32(MF_MT_INTERLACE_MODE, 2);
        outType.SetUINT64(MF_MT_FRAME_SIZE, frameSize);
        outType.SetUINT64(MF_MT_FRAME_RATE, frameRate);
        outType.SetUINT32(MF_MT_MPEG2_PROFILE, 0x42);   // Baseline，兼容性最好
        uint stream = 0;
        // 这一步最容易出问题：MF 会去实例化 H.264 编码器 MFT。
        // 精简版 / N 版 Windows 上编码器缺失或依赖的导出函数不全时，这里会返回 0x8007007F
        // （Entry point was not found），报错必须说清楚是哪一步，否则看日志完全猜不到。
        Stage("添加视频流（H.264 编码器）", () => writer.AddStream(outType, out stream));
        streamIndex = (int)stream;

        // 输入：BGRA（自下而上）
        MFCreateMediaType(out var inType);
        inType.SetGUID(MF_MT_MAJOR_TYPE, MFMediaType_Video);
        inType.SetGUID(MF_MT_SUBTYPE, MFVideoFormat_RGB32);
        inType.SetUINT32(MF_MT_INTERLACE_MODE, 2);
        inType.SetUINT64(MF_MT_FRAME_SIZE, frameSize);
        inType.SetUINT64(MF_MT_FRAME_RATE, frameRate);
        inType.SetUINT32(MF_MT_DEFAULT_STRIDE, (uint)(width * 4));
        inType.SetUINT32(MF_MT_ALL_SAMPLES_INDEPENDENT, 1);
        Stage("设置视频输入格式（BGRA）", () => writer.SetInputMediaType(stream, inType, IntPtr.Zero));

        MARSHAL_ReleaseComObject(outType);
        MARSHAL_ReleaseComObject(inType);

        if (withAudio)
        {
            try { AddAudioStream(); }
            catch (Exception)
            {
                // 音轨接不上就把视频录好，别整条废掉
                audioStream = -1;
            }
        }

        bufferSize = (long)width * height * 4;
        Stage("开始写入（BeginWriting）", () => writer.BeginWriting());
    }

    /// <summary>
    /// 分步执行 + 把 COM 的 HRESULT 摊平成人话。
    /// COM 互操作抛出来的 COMException 只有一句 Win32 原文（比如 "Entry point was not found."），
    /// 不带上"哪一步、HRESULT 多少"，用户和我们都只能干瞪眼。
    /// </summary>
    static void Stage(string what, Action body)
    {
        try
        {
            body();
        }
        catch (Exception ex)
        {
            int hr = ex.HResult;
            string code = hr != 0 ? " · HRESULT 0x" + hr.ToString("X8") : "";
            string msg = what + "失败" + code + "：" + ex.Message;
            if (hr == unchecked((int)0x8007007F) || (ex.Message ?? "").IndexOf("Entry point", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                msg += "\r\n\r\n这台机器上找不到可用的 H.264 编码器（Windows 自带的「媒体基础」被精简过，" +
                       "或者装的是 N 版）。解法：装一次「媒体功能包 Media Feature Pack」，或换台完整的 Win10/11。";
            }
            throw new InvalidOperationException(msg, ex);
        }
    }

    void AddAudioStream()
    {
        ulong rate = ((ulong)AudioCapture.SampleRate << 32) | 1;

        MFCreateMediaType(out var outType);
        outType.SetGUID(MF_MT_MAJOR_TYPE, MFMediaType_Audio);
        outType.SetGUID(MF_MT_SUBTYPE, MFAudioFormat_AAC);
        outType.SetUINT32(MF_MT_AUDIO_BITS_PER_SAMPLE, 16);
        outType.SetUINT32(MF_MT_AUDIO_SAMPLES_PER_SECOND, AudioCapture.SampleRate);
        outType.SetUINT32(MF_MT_AUDIO_NUM_CHANNELS, AudioCapture.Channels);
        outType.SetUINT32(MF_MT_AUDIO_AVG_BYTES_PER_SECOND, 16000);   // 128kbps
        outType.SetUINT32(MF_MT_AAC_PAYLOAD_TYPE, 0);                  // raw AAC
        writer.AddStream(outType, out var index);

        MFCreateMediaType(out var inType);
        inType.SetGUID(MF_MT_MAJOR_TYPE, MFMediaType_Audio);
        inType.SetGUID(MF_MT_SUBTYPE, MFAudioFormat_PCM);
        inType.SetUINT32(MF_MT_AUDIO_BITS_PER_SAMPLE, 16);
        inType.SetUINT32(MF_MT_AUDIO_SAMPLES_PER_SECOND, AudioCapture.SampleRate);
        inType.SetUINT32(MF_MT_AUDIO_NUM_CHANNELS, AudioCapture.Channels);
        inType.SetUINT32(MF_MT_AUDIO_BLOCK_ALIGNMENT, AudioCapture.FrameBytes);
        inType.SetUINT32(MF_MT_AUDIO_AVG_BYTES_PER_SECOND, AudioCapture.SampleRate * AudioCapture.FrameBytes);
        inType.SetUINT64(MF_MT_FRAME_RATE, rate);
        writer.SetInputMediaType(index, inType, IntPtr.Zero);

        MARSHAL_ReleaseComObject(outType);
        MARSHAL_ReleaseComObject(inType);
        audioStream = (int)index;
    }

    /// <summary>写一段 PCM：时间戳按累计采样数算，暂停/丢块都不会错位</summary>
    public void WriteAudio(byte[] pcm)
    {
        if (writer == null || audioStream < 0 || pcm.Length < 2) return;
        long bytesPerSecond = (long)AudioCapture.SampleRate * AudioCapture.FrameBytes;
        long time = audioBytes * 10_000_000L / bytesPerSecond;
        long duration = pcm.Length * 10_000_000L / bytesPerSecond;
        audioBytes += pcm.Length;

        MFCreateMemoryBuffer((uint)pcm.Length, out var buffer);
        MFCreateSample(out var sample);
        try
        {
            buffer.Lock(out var ptr, out _, out _);
            try { Marshal.Copy(pcm, 0, ptr, pcm.Length); }
            finally { buffer.Unlock(); }
            buffer.SetCurrentLength((uint)pcm.Length);
            sample.AddBuffer(buffer);
            sample.SetSampleTime(time);
            sample.SetSampleDuration(Math.Max(1, duration));
            writer.WriteSample((uint)audioStream, sample);
        }
        finally
        {
            MARSHAL_ReleaseComObject(sample);
            MARSHAL_ReleaseComObject(buffer);
        }
    }

    public void WriteFrame(byte[] frame, long time, long duration)
    {
        if (writer == null) return;
        // 每帧单独一份 buffer：编码器可能异步还在读上一帧
        MFCreateMemoryBuffer((uint)Math.Min(frame.Length, int.MaxValue), out var buffer);
        MFCreateSample(out var sample);
        try
        {
            buffer.Lock(out var ptr, out _, out _);
            try
            {
                Marshal.Copy(frame, 0, ptr, frame.Length);
            }
            finally
            {
                buffer.Unlock();
            }
            buffer.SetCurrentLength((uint)frame.Length);
            sample.AddBuffer(buffer);
            sample.SetSampleTime(time);
            sample.SetSampleDuration(Math.Max(1, duration));
            writer.WriteSample((uint)streamIndex, sample);
        }
        finally
        {
            MARSHAL_ReleaseComObject(sample);
            MARSHAL_ReleaseComObject(buffer);
        }
    }

    public void Close()
    {
        if (writer == null) return;
        writer.FinalizeWriter();
        MARSHAL_ReleaseComObject(writer);
        writer = null;
    }

    public void Abort()
    {
        MARSHAL_ReleaseComObject(writer);
        writer = null;
    }

    public void Dispose()
    {
        if (writer != null) { MARSHAL_ReleaseComObject(writer); writer = null; }
        try { MFShutdown(); } catch (Exception) { }
    }

    static void MARSHAL_ReleaseComObject(object o)
    {
        try { if (o != null) Marshal.ReleaseComObject(o); } catch (Exception) { }
    }

    // ---------- Media Foundation ----------

    [DllImport("mfplat.dll", ExactSpelling = true)]
    static extern int MFStartup(int version, int dwFlags);

    [DllImport("mfplat.dll", ExactSpelling = true)]
    static extern int MFShutdown();

    [DllImport("mfplat.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    static extern int MFCreateSinkWriterFromURL(string pwszOutputURL, IntPtr pByteStream,
                                                IntPtr pAttributes, out IMFSinkWriter ppSinkWriter);

    [DllImport("mfplat.dll", ExactSpelling = true)]
    static extern int MFCreateMediaType(out IMFMediaType ppMFType);

    [DllImport("mfplat.dll", ExactSpelling = true)]
    static extern int MFCreateMemoryBuffer(uint cbMaxLength, out IMFMediaBuffer ppBuffer);

    [DllImport("mfplat.dll", ExactSpelling = true)]
    static extern int MFCreateSample(out IMFSample ppIMFSample);

    static readonly Guid MF_MT_MAJOR_TYPE = new Guid(0x48eba18e, 0xf8c9, 0x4687, 0xbf, 0x11, 0x0a, 0x74, 0xc9, 0xf9, 0x6a, 0x8f);
    static readonly Guid MF_MT_SUBTYPE = new Guid(0xf7e34c9a, 0x42e8, 0x4714, 0xb7, 0x4b, 0xcb, 0x29, 0xd7, 0x2c, 0x35, 0xe5);
    static readonly Guid MF_MT_AVG_BITRATE = new Guid(0x20332624, 0xfb0d, 0x4d9e, 0xbd, 0x0d, 0xcb, 0xf6, 0x78, 0x6c, 0x10, 0x2e);
    static readonly Guid MF_MT_INTERLACE_MODE = new Guid(0xe2724bb8, 0xe676, 0x4806, 0xb4, 0xb2, 0xa8, 0xd6, 0xef, 0xb4, 0x4c, 0xcd);
    static readonly Guid MF_MT_FRAME_SIZE = new Guid(0x1652c33d, 0xd6b2, 0x4012, 0xb8, 0x34, 0x72, 0x03, 0x08, 0x49, 0xa3, 0x7d);
    static readonly Guid MF_MT_FRAME_RATE = new Guid(0xc459a2e8, 0x3d2c, 0x4e44, 0xb1, 0x32, 0xfe, 0xe5, 0x15, 0x6c, 0x7b, 0xb0);
    static readonly Guid MF_MT_DEFAULT_STRIDE = new Guid(0x644b4e48, 0x1e02, 0x4516, 0xb0, 0xeb, 0xc0, 0x1c, 0xa9, 0xd4, 0x9a, 0xc6);
    static readonly Guid MF_MT_ALL_SAMPLES_INDEPENDENT = new Guid(0xc9173739, 0x5e56, 0x461c, 0xb7, 0x13, 0x46, 0xfb, 0x99, 0x1c, 0xb9, 0x5f);
    static readonly Guid MF_MT_MPEG2_PROFILE = new Guid(0xad76a80b, 0x2d5c, 0x4e0b, 0xb3, 0x75, 0x64, 0xe5, 0x20, 0x13, 0x70, 0x36);

    static readonly Guid MFMediaType_Video = new Guid(0x73646976, 0x0000, 0x0010, 0x80, 0x00, 0x00, 0xaa, 0x00, 0x38, 0x9b, 0x71);
    static readonly Guid MFVideoFormat_H264 = new Guid(0x34363248, 0x0000, 0x0010, 0x80, 0x00, 0x00, 0xaa, 0x00, 0x38, 0x9b, 0x71);
    static readonly Guid MFVideoFormat_RGB32 = new Guid(0x00000016, 0x0000, 0x0010, 0x80, 0x00, 0x00, 0xaa, 0x00, 0x38, 0x9b, 0x71);

    static readonly Guid MFMediaType_Audio = new Guid(0x73647561, 0x0000, 0x0010, 0x80, 0x00, 0x00, 0xaa, 0x00, 0x38, 0x9b, 0x71);
    static readonly Guid MFAudioFormat_AAC = new Guid(0x00001610, 0x0000, 0x0010, 0x80, 0x00, 0x00, 0xaa, 0x00, 0x38, 0x9b, 0x71);
    static readonly Guid MFAudioFormat_PCM = new Guid(0x00000001, 0x0000, 0x0010, 0x80, 0x00, 0x00, 0xaa, 0x00, 0x38, 0x9b, 0x71);
    static readonly Guid MF_MT_AUDIO_NUM_CHANNELS = new Guid(0x37e48bf5, 0x645e, 0x4c5b, 0x89, 0xde, 0xad, 0xa9, 0xe2, 0x9b, 0x69, 0x6a);
    static readonly Guid MF_MT_AUDIO_SAMPLES_PER_SECOND = new Guid(0x5faeeae7, 0x0290, 0x4c31, 0x9e, 0x8a, 0xc5, 0x34, 0xf6, 0x8d, 0x9d, 0xba);
    static readonly Guid MF_MT_AUDIO_BLOCK_ALIGNMENT = new Guid(0x322de230, 0x9eeb, 0x43bd, 0xab, 0x7a, 0xff, 0x41, 0x22, 0x51, 0x54, 0x1d);
    static readonly Guid MF_MT_AUDIO_AVG_BYTES_PER_SECOND = new Guid(0x1aab75c8, 0xcfef, 0x451c, 0xab, 0x95, 0xac, 0x03, 0x4b, 0x8e, 0x17, 0x31);
    static readonly Guid MF_MT_AUDIO_BITS_PER_SAMPLE = new Guid(0xf2deb57f, 0x40fa, 0x4764, 0xaa, 0x33, 0xed, 0x4f, 0x2d, 0x1e, 0xb3, 0xfe);
    static readonly Guid MF_MT_AAC_PAYLOAD_TYPE = new Guid(0xbfbabe79, 0x7434, 0x4d1c, 0x94, 0x43, 0x35, 0x72, 0xa2, 0xb0, 0xf7, 0x3e);
}

// ---------- COM 声明 ----------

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
interface IMFMediaType : IMFAttributes
{
    new void GetItem(IntPtr guidKey, IntPtr pValue);
    new void GetItemType(IntPtr guidKey, IntPtr pType);
    new void CompareItem(IntPtr guidKey, IntPtr value, IntPtr pbResult);
    new void Compare(IntPtr pTheirs, int matchType, IntPtr pbResult);
    new void GetUINT32(IntPtr guidKey, IntPtr punValue);
    new void GetUINT64(IntPtr guidKey, IntPtr punValue);
    new void GetDouble(IntPtr guidKey, IntPtr pfValue);
    new void GetGUID(IntPtr guidKey, IntPtr pguidValue);
    new void GetStringLength(IntPtr guidKey, IntPtr pcchLength);
    new void GetString(IntPtr guidKey, IntPtr pwszValue, uint cchBufSize, IntPtr pcchLength);
    new void GetAllocatedString(IntPtr guidKey, IntPtr ppwszValue, IntPtr pcchLength);
    new void GetBlobSize(IntPtr guidKey, IntPtr pcbBlobSize);
    new void GetBlob(IntPtr guidKey, IntPtr pBuf, uint cbBufSize, IntPtr pcbBlobSize);
    new void GetAllocatedBlob(IntPtr guidKey, IntPtr ppBuf, IntPtr pcbSize);
    new void GetUnknown(IntPtr guidKey, IntPtr riid, IntPtr ppv);
    new void SetItem(IntPtr guidKey, IntPtr value);
    new void DeleteItem(IntPtr guidKey);
    new void DeleteAllItems();
    new void SetUINT32([MarshalAs(UnmanagedType.LPStruct)] Guid guidKey, uint unValue);
    new void SetUINT64([MarshalAs(UnmanagedType.LPStruct)] Guid guidKey, ulong unValue);
    new void SetDouble([MarshalAs(UnmanagedType.LPStruct)] Guid guidKey, double fValue);
    new void SetGUID([MarshalAs(UnmanagedType.LPStruct)] Guid guidKey, [MarshalAs(UnmanagedType.LPStruct)] Guid guidValue);
    new void SetString([MarshalAs(UnmanagedType.LPStruct)] Guid guidKey, [MarshalAs(UnmanagedType.LPWStr)] string wszValue);
    new void SetBlob(IntPtr guidKey, IntPtr pBuf, uint cbBufSize);
    new void SetUnknown(IntPtr guidKey, IntPtr pUnknown);
    new void LockStore();
    new void UnlockStore();
    new void GetCount(IntPtr pcItems);
    new void GetItemByIndex(uint unIndex, IntPtr pguidKey, IntPtr pValue);
    new void CopyAllItems(IntPtr pDest);
    void GetMajorType(IntPtr pguidMajorType);
    void IsCompressedFormat(IntPtr pfCompressed);
    void IsEqual(IntPtr pIMediaType, IntPtr pdwFlags);
    void GetRepresentation(IntPtr guidRepresentation, IntPtr ppvRepresentation);
    void FreeRepresentation(IntPtr guidRepresentation, IntPtr pvRepresentation);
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
interface IMFSample : IMFAttributes
{
    new void GetItem(IntPtr guidKey, IntPtr pValue);
    new void GetItemType(IntPtr guidKey, IntPtr pType);
    new void CompareItem(IntPtr guidKey, IntPtr value, IntPtr pbResult);
    new void Compare(IntPtr pTheirs, int matchType, IntPtr pbResult);
    new void GetUINT32(IntPtr guidKey, IntPtr punValue);
    new void GetUINT64(IntPtr guidKey, IntPtr punValue);
    new void GetDouble(IntPtr guidKey, IntPtr pfValue);
    new void GetGUID(IntPtr guidKey, IntPtr pguidValue);
    new void GetStringLength(IntPtr guidKey, IntPtr pcchLength);
    new void GetString(IntPtr guidKey, IntPtr pwszValue, uint cchBufSize, IntPtr pcchLength);
    new void GetAllocatedString(IntPtr guidKey, IntPtr ppwszValue, IntPtr pcchLength);
    new void GetBlobSize(IntPtr guidKey, IntPtr pcbBlobSize);
    new void GetBlob(IntPtr guidKey, IntPtr pBuf, uint cbBufSize, IntPtr pcbBlobSize);
    new void GetAllocatedBlob(IntPtr guidKey, IntPtr ppBuf, IntPtr pcbSize);
    new void GetUnknown(IntPtr guidKey, IntPtr riid, IntPtr ppv);
    new void SetItem(IntPtr guidKey, IntPtr value);
    new void DeleteItem(IntPtr guidKey);
    new void DeleteAllItems();
    new void SetUINT32([MarshalAs(UnmanagedType.LPStruct)] Guid guidKey, uint unValue);
    new void SetUINT64([MarshalAs(UnmanagedType.LPStruct)] Guid guidKey, ulong unValue);
    new void SetDouble([MarshalAs(UnmanagedType.LPStruct)] Guid guidKey, double fValue);
    new void SetGUID([MarshalAs(UnmanagedType.LPStruct)] Guid guidKey, [MarshalAs(UnmanagedType.LPStruct)] Guid guidValue);
    new void SetString([MarshalAs(UnmanagedType.LPStruct)] Guid guidKey, [MarshalAs(UnmanagedType.LPWStr)] string wszValue);
    new void SetBlob(IntPtr guidKey, IntPtr pBuf, uint cbBufSize);
    new void SetUnknown(IntPtr guidKey, IntPtr pUnknown);
    new void LockStore();
    new void UnlockStore();
    new void GetCount(IntPtr pcItems);
    new void GetItemByIndex(uint unIndex, IntPtr pguidKey, IntPtr pValue);
    new void CopyAllItems(IntPtr pDest);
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

[ComImport, Guid("3137F1CD-FE5E-4805-A5D8-FB477448CB3D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IMFSinkWriter
{
    void AddStream(IMFMediaType pTargetMediaType, out uint pdwStreamIndex);
    void SetInputMediaType(uint dwStreamIndex, IMFMediaType pInputMediaType, IntPtr pEncodingParameters);
    void BeginWriting();
    void WriteSample(uint dwStreamIndex, IMFSample pSample);
    void SendStreamTick(uint dwStreamIndex, long llTimestamp);
    void PlaceMarker(uint dwStreamIndex, IntPtr pvContext);
    void NotifyEndOfSegment(uint dwStreamIndex);
    void Flush(uint dwStreamIndex);
    void FinalizeWriter();
    void GetServiceForStream(uint dwStreamIndex, [MarshalAs(UnmanagedType.LPStruct)] Guid guidService,
                             [MarshalAs(UnmanagedType.LPStruct)] Guid riid, out IntPtr ppvObject);
    void GetStatistics(uint dwStreamIndex, IntPtr pStats);
}