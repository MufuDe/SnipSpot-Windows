using System.Collections.Concurrent;
using System.Runtime.InteropServices;

namespace SnipSpot;

/// <summary>系统声音采集：WASAPI 回环（AUDCLNT_STREAMFLAGS_LOOPBACK），转成 16bit 单声道 44.1kHz</summary>
sealed class SystemAudioCapture : IDisposable
{
    public readonly ConcurrentQueue<short[]> Queue = new ConcurrentQueue<short[]>();
    public string Error { get; private set; }
    public bool IsRunning { get; private set; }

    Thread thread;
    volatile bool closing;
    Func<bool> shouldDrop;

    IMMDeviceEnumerator enumerator;
    IMMDevice device;
    IAudioClient client;
    IAudioCaptureClient capture;

    int channels = 2;
    int sampleRate = 48000;
    bool isFloat = true;
    readonly LinearResampler resampler = new LinearResampler();

    public SystemAudioCapture(Func<bool> shouldDrop)
    {
        this.shouldDrop = shouldDrop;
    }

    public bool Start()
    {
        try
        {
            enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
            int hr = enumerator.GetDefaultAudioEndpoint(0 /*eRender*/, 0 /*eConsole*/, out device);
            if (hr != 0 || device == null) { Error = "找不到默认播放设备"; return false; }

            var iid = typeof(IAudioClient).GUID;
            hr = device.Activate(ref iid, 23 /*CLSCTX_ALL*/, IntPtr.Zero, out var obj);
            if (hr != 0 || obj == null) { Error = "激活音频客户端失败"; return false; }
            client = (IAudioClient)obj;

            client.GetMixFormat(out var fmtPtr);
            if (fmtPtr == IntPtr.Zero) { Error = "拿不到混音格式"; return false; }
            try
            {
                var fmt = Marshal.PtrToStructure<WAVEFORMATEX>(fmtPtr);
                sampleRate = (int)fmt.nSamplesPerSec;
                channels = Math.Max(1, (int)fmt.nChannels);
                // wFormatTag 3 = IEEE float；0xFFFE = EXTENSIBLE，再看 SubFormat
                if (fmt.wFormatTag == 3) isFloat = true;
                else if (fmt.wFormatTag == 1) isFloat = fmt.wBitsPerSample == 32;
                else if (fmt.wFormatTag == 0xFFFE)
                {
                    var ext = Marshal.PtrToStructure<WAVEFORMATEXTENSIBLE>(fmtPtr);
                    isFloat = ext.SubFormat == KSDATAFORMAT_SUBTYPE_IEEE_FLOAT;
                }
                else isFloat = fmt.wBitsPerSample == 32;

                const int LOOPBACK = 0x00020000;
                const int SHARED = 0;
                // 100ms 缓冲，回环必须用共享模式
                hr = client.Initialize(SHARED, LOOPBACK, 1_000_000, 0, fmtPtr, IntPtr.Zero);
                if (hr != 0) { Error = "初始化回环采集失败（0x" + hr.ToString("X8") + "）"; return false; }
            }
            finally
            {
                Marshal.FreeCoTaskMem(fmtPtr);
            }

            var capIid = typeof(IAudioCaptureClient).GUID;
            client.GetService(ref capIid, out var capObj);
            capture = capObj as IAudioCaptureClient;
            if (capture == null) { Error = "拿不到采集客户端"; return false; }

            resampler.Reset(sampleRate, 44100);
            client.Start();

            thread = new Thread(Loop) { IsBackground = true, Name = "SnipSpot-SysAudio" };
            thread.Start();
            IsRunning = true;
            return true;
        }
        catch (Exception ex)
        {
            Error = ex.Message;
            return false;
        }
    }

    void Loop()
    {
        var mono = new List<float>(4096);
        while (!closing)
        {
            try
            {
                capture.GetNextPacketSize(out var packet);
                if (packet == 0) { Thread.Sleep(8); continue; }

                while (packet > 0 && !closing)
                {
                    capture.GetBuffer(out var data, out var frames, out var flags, out _, out _);
                    if (frames > 0 && data != IntPtr.Zero)
                    {
                        bool silent = (flags & 0x2) != 0;   // AUDCLNT_BUFFERFLAGS_SILENT
                        if (!silent && !(shouldDrop != null && shouldDrop()))
                        {
                            mono.Clear();
                            ReadMono(data, (int)frames, mono);
                            var resampled = resampler.Push(mono);
                            if (resampled.Length > 0) Queue.Enqueue(resampled);
                        }
                    }
                    capture.ReleaseBuffer(frames);
                    capture.GetNextPacketSize(out packet);
                }
            }
            catch (Exception)
            {
                Thread.Sleep(20);
            }
        }
    }

    /// <summary>把任意通道数 / float 或 int 的帧压成单声道 float</summary>
    void ReadMono(IntPtr data, int frames, List<float> outSamples)
    {
        if (isFloat)
        {
            var tmp = new float[frames * channels];
            Marshal.Copy(data, tmp, 0, tmp.Length);
            for (int i = 0; i < frames; i++)
            {
                float sum = 0;
                for (int c = 0; c < channels; c++) sum += tmp[i * channels + c];
                outSamples.Add(sum / channels);
            }
        }
        else
        {
            var tmp = new short[frames * channels];
            Marshal.Copy(data, tmp, 0, tmp.Length);
            for (int i = 0; i < frames; i++)
            {
                float sum = 0;
                for (int c = 0; c < channels; c++) sum += tmp[i * channels + c] / 32768f;
                outSamples.Add(sum / channels);
            }
        }
    }

    public void Dispose()
    {
        if (closing) return;
        closing = true;
        try { client?.Stop(); } catch (Exception) { }
        try { if (thread != null) thread.Join(500); } catch (Exception) { }
        try { if (capture != null) Marshal.ReleaseComObject(capture); } catch (Exception) { }
        try { if (client != null) Marshal.ReleaseComObject(client); } catch (Exception) { }
        try { if (device != null) Marshal.ReleaseComObject(device); } catch (Exception) { }
        try { if (enumerator != null) Marshal.ReleaseComObject(enumerator); } catch (Exception) { }
        capture = null; client = null; device = null; enumerator = null;
        IsRunning = false;
    }

    // ---------- COM ----------

    static readonly Guid KSDATAFORMAT_SUBTYPE_IEEE_FLOAT = new Guid(0x00000003, 0x0000, 0x0010, 0x80, 0x00, 0x00, 0xaa, 0x00, 0x38, 0x9b, 0x71);

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    struct WAVEFORMATEX
    {
        public ushort wFormatTag;
        public ushort nChannels;
        public uint nSamplesPerSec;
        public uint nAvgBytesPerSec;
        public ushort nBlockAlign;
        public ushort wBitsPerSample;
        public ushort cbSize;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    struct WAVEFORMATEXTENSIBLE
    {
        public WAVEFORMATEX Format;
        public ushort wValidBitsPerSample;
        public uint dwChannelMask;
        public Guid SubFormat;
    }

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    class MMDeviceEnumeratorComObject { }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int dataFlow, int stateMask, out IntPtr devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice device);
        [PreserveSig] int GetDevice(string id, out IMMDevice device);
        [PreserveSig] int RegisterEndpointNotificationCallback(IntPtr client);
        [PreserveSig] int UnregisterEndpointNotificationCallback(IntPtr client);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, int clsCtx, IntPtr activationParams,
                                   [MarshalAs(UnmanagedType.IUnknown)] out object iface);
        [PreserveSig] int OpenPropertyStore(int access, out IntPtr store);
        [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
        [PreserveSig] int GetState(out int state);
    }

    [ComImport, Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioClient
    {
        [PreserveSig] int Initialize(int shareMode, int streamFlags, long bufferDuration, long periodicity,
                                     IntPtr format, IntPtr sessionGuid);
        [PreserveSig] int GetBufferSize(out uint frames);
        [PreserveSig] int GetStreamLatency(out long latency);
        [PreserveSig] int GetCurrentPadding(out uint padding);
        [PreserveSig] int IsFormatSupported(int shareMode, IntPtr format, out IntPtr closestMatch);
        [PreserveSig] int GetMixFormat(out IntPtr format);
        [PreserveSig] int GetDevicePeriod(out long defaultPeriod, out long minimumPeriod);
        [PreserveSig] int Start();
        [PreserveSig] int Stop();
        [PreserveSig] int Reset();
        [PreserveSig] int SetEventHandle(IntPtr handle);
        [PreserveSig] int GetService(ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object service);
    }

    [ComImport, Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioCaptureClient
    {
        [PreserveSig] int GetBuffer(out IntPtr data, out uint numFrames, out uint flags,
                                    out long devicePosition, out long qpcPosition);
        [PreserveSig] int ReleaseBuffer(uint numFrames);
        [PreserveSig] int GetNextPacketSize(out uint numFrames);
    }

    /// <summary>线性插值重采样：把任意采样率拉成 44.1kHz</summary>
    sealed class LinearResampler
    {
        readonly List<float> buf = new List<float>(8192);
        double step = 1.0;     // 每个输出样本跨过多少输入样本
        double pos;

        public void Reset(int inRate, int outRate)
        {
            buf.Clear();
            pos = 0;
            step = (double)inRate / outRate;
        }

        public short[] Push(List<float> input)
        {
            buf.AddRange(input);
            var outList = new List<short>((int)(input.Count / step) + 2);
            while (pos + 1 < buf.Count)
            {
                int i = (int)pos;
                float f = (float)(pos - i);
                float v = buf[i] + (buf[i + 1] - buf[i]) * f;
                int s = (int)(v * 32767f);
                if (s > 32767) s = 32767;
                if (s < -32768) s = -32768;
                outList.Add((short)s);
                pos += step;
            }
            int drop = (int)pos;
            if (drop > 0)
            {
                buf.RemoveRange(0, Math.Min(drop, buf.Count));
                pos -= drop;
            }
            return outList.ToArray();
        }
    }
}

/// <summary>把麦克风和系统声音合成一路 16bit 单声道 44.1kHz，按录制时钟匀速吐出来</summary>
sealed class AudioMixer : IDisposable
{
    public const int SampleRate = 44100;
    public readonly ConcurrentQueue<byte[]> Out = new ConcurrentQueue<byte[]>();

    readonly AudioCapture mic;
    readonly SystemAudioCapture sys;
    readonly Func<long> recordedTicks;    // 已录制的 ticks（不含暂停）
    Thread thread;
    volatile bool closing;

    readonly List<short> micBuf = new List<short>(8192);
    readonly List<short> sysBuf = new List<short>(8192);

    public AudioMixer(AudioCapture mic, SystemAudioCapture sys, Func<long> recordedTicks)
    {
        this.mic = mic;
        this.sys = sys;
        this.recordedTicks = recordedTicks;
    }

    public void Start()
    {
        thread = new Thread(Loop) { IsBackground = true, Name = "SnipSpot-AudioMix" };
        thread.Start();
    }

    void Loop()
    {
        long emitted = 0;
        while (!closing)
        {
            try
            {
                // 把两路小片都收进来
                if (mic != null) while (mic.Queue.TryDequeue(out var m)) micBuf.AddRange(ToShorts(m));
                if (sys != null) while (sys.Queue.TryDequeue(out var s)) sysBuf.AddRange(s);

                long target = recordedTicks() * SampleRate / TimeSpan.TicksPerSecond;
                long need = target - emitted;
                if (need <= 0) { Thread.Sleep(5); continue; }

                int n = (int)Math.Min(need, 4410);        // 一次最多 100ms
                var mix = new short[n];
                for (int i = 0; i < n; i++)
                {
                    int v = 0;
                    if (i < micBuf.Count) v += micBuf[i];
                    if (i < sysBuf.Count) v += sysBuf[i];
                    if (v > 32767) v = 32767;
                    if (v < -32768) v = -32768;
                    mix[i] = (short)v;
                }
                // 少的补静音（没有播放声音时也要让音轨跟得上视频时长）
                if (micBuf.Count >= n) micBuf.RemoveRange(0, n); else micBuf.Clear();
                if (sysBuf.Count >= n) sysBuf.RemoveRange(0, n); else sysBuf.Clear();

                var bytes = new byte[n * 2];
                Buffer.BlockCopy(mix, 0, bytes, 0, bytes.Length);
                Out.Enqueue(bytes);
                emitted += n;
            }
            catch (Exception)
            {
                Thread.Sleep(10);
            }
        }
    }

    static short[] ToShorts(byte[] pcm)
    {
        var s = new short[pcm.Length / 2];
        Buffer.BlockCopy(pcm, 0, s, 0, s.Length * 2);
        return s;
    }

    public void Dispose()
    {
        closing = true;
        try { if (thread != null) thread.Join(500); } catch (Exception) { }
    }
}