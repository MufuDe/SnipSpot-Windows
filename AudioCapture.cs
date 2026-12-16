using System.Collections.Concurrent;
using System.Runtime.InteropServices;

namespace SnipSpot;

/// <summary>麦克风采集：winmm 的 waveIn，16bit 单声道 44.1kHz PCM（够 AAC 用，也不挑设备）</summary>
sealed class AudioCapture : IDisposable
{
    public const int SampleRate = 44100;
    public const int Channels = 1;
    public const int BitsPerSample = 16;
    public const int FrameBytes = Channels * BitsPerSample / 8;      // 每帧（一个采样点）字节数

    const int BufferCount = 4;
    const int BufferBytes = 8192;      // 约 93ms 一块

    public readonly ConcurrentQueue<byte[]> Queue = new ConcurrentQueue<byte[]>();

    IntPtr handle;
    readonly IntPtr[] headers = new IntPtr[BufferCount];
    readonly IntPtr[] data = new IntPtr[BufferCount];
    readonly WaveInProc proc;                 // 回调委托必须常驻，否则会被回收
    Func<bool> shouldDrop;                    // 暂停时丢弃采到的声音
    volatile bool closing;

    public bool IsRunning { get; private set; }
    public string Error { get; private set; }

    public AudioCapture(Func<bool> shouldDrop)
    {
        this.shouldDrop = shouldDrop;
        proc = OnData;
    }

    public bool Start()
    {
        try
        {
            var fmt = new WAVEFORMATEX
            {
                wFormatTag = 1,                                  // PCM
                nChannels = Channels,
                nSamplesPerSec = SampleRate,
                wBitsPerSample = BitsPerSample,
                nBlockAlign = (ushort)FrameBytes,
                nAvgBytesPerSec = (uint)(SampleRate * FrameBytes),
                cbSize = 0
            };

            int hr = waveInOpen(out handle, WAVE_MAPPER, ref fmt, proc, IntPtr.Zero,
                                CALLBACK_FUNCTION | WAVE_MAPPED_DEFAULT_COMMUNICATION_DEVICE);
            if (hr != 0)
            {
                // 有些声卡不认通信设备标志，退回默认设备
                hr = waveInOpen(out handle, WAVE_MAPPER, ref fmt, proc, IntPtr.Zero, CALLBACK_FUNCTION);
            }
            if (hr != 0)
            {
                Error = "打开麦克风失败（错误码 " + hr + "）";
                return false;
            }

            for (int i = 0; i < BufferCount; i++)
            {
                data[i] = Marshal.AllocHGlobal(BufferBytes);
                var hdr = new WAVEHDR
                {
                    lpData = data[i],
                    dwBufferLength = BufferBytes
                };
                headers[i] = Marshal.AllocHGlobal(Marshal.SizeOf<WAVEHDR>());
                Marshal.StructureToPtr(hdr, headers[i], false);
                if (waveInPrepareHeader(handle, headers[i], (uint)Marshal.SizeOf<WAVEHDR>()) != 0)
                {
                    Error = "准备录音缓冲失败";
                    return false;
                }
                waveInAddBuffer(handle, headers[i], (uint)Marshal.SizeOf<WAVEHDR>());
            }

            if (waveInStart(handle) != 0)
            {
                Error = "启动麦克风失败";
                return false;
            }
            IsRunning = true;
            return true;
        }
        catch (Exception ex)
        {
            Error = ex.Message;
            return false;
        }
    }

    void OnData(IntPtr hwi, uint msg, IntPtr instance, IntPtr param1, IntPtr param2)
    {
        if (msg != WIM_DATA || closing) return;
        try
        {
            var hdr = Marshal.PtrToStructure<WAVEHDR>(param1);
            int len = (int)hdr.dwBytesRecorded;
            if (len > 0 && !(shouldDrop != null && shouldDrop()))
            {
                var buf = new byte[len];
                Marshal.Copy(hdr.lpData, buf, 0, len);
                Queue.Enqueue(buf);
            }
            if (!closing)
            {
                // 清掉 DONE 标志后重新排队，继续收
                var again = Marshal.PtrToStructure<WAVEHDR>(param1);
                again.dwFlags &= ~WHDR_DONE;
                again.dwBytesRecorded = 0;
                Marshal.StructureToPtr(again, param1, false);
                waveInAddBuffer(handle, param1, (uint)Marshal.SizeOf<WAVEHDR>());
            }
        }
        catch (Exception) { }
    }

    public void Dispose()
    {
        if (closing) return;
        closing = true;
        try { if (handle != IntPtr.Zero) { waveInStop(handle); waveInReset(handle); } } catch (Exception) { }
        try
        {
            for (int i = 0; i < BufferCount; i++)
            {
                if (headers[i] != IntPtr.Zero)
                {
                    try { waveInUnprepareHeader(handle, headers[i], (uint)Marshal.SizeOf<WAVEHDR>()); } catch (Exception) { }
                    Marshal.FreeHGlobal(headers[i]);
                    headers[i] = IntPtr.Zero;
                }
                if (data[i] != IntPtr.Zero)
                {
                    Marshal.FreeHGlobal(data[i]);
                    data[i] = IntPtr.Zero;
                }
            }
        }
        catch (Exception) { }
        try { if (handle != IntPtr.Zero) { waveInClose(handle); handle = IntPtr.Zero; } } catch (Exception) { }
        IsRunning = false;
    }

    // ---------- winmm ----------

    const uint WAVE_MAPPER = 0xFFFFFFFF;
    const uint CALLBACK_FUNCTION = 0x00030000;
    const uint WAVE_MAPPED_DEFAULT_COMMUNICATION_DEVICE = 0x00000004;
    const uint WIM_DATA = 0x3BD;
    const uint WHDR_DONE = 0x00000001;

    delegate void WaveInProc(IntPtr hwi, uint uMsg, IntPtr dwInstance, IntPtr dwParam1, IntPtr dwParam2);

    [StructLayout(LayoutKind.Sequential)]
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

    [StructLayout(LayoutKind.Sequential)]
    struct WAVEHDR
    {
        public IntPtr lpData;
        public uint dwBufferLength;
        public uint dwBytesRecorded;
        public IntPtr dwUser;
        public uint dwFlags;
        public uint dwLoops;
        public IntPtr lpNext;
        public IntPtr reserved;
    }

    // 注意：winmm 里这一组 API 没有 A/W 两个版本，导出名就叫 waveInOpen。
    // 写上 CharSet.Unicode 会让 .NET 去找 waveInOpenW，运行时直接 EntryPointNotFoundException。
    [DllImport("winmm.dll", ExactSpelling = true)]
    static extern int waveInOpen(out IntPtr phwi, uint uDeviceID, ref WAVEFORMATEX pwfx,
                                 WaveInProc dwCallback, IntPtr dwInstance, uint fdwOpen);

    [DllImport("winmm.dll")]
    static extern int waveInPrepareHeader(IntPtr hwi, IntPtr pwh, uint cbwh);

    [DllImport("winmm.dll")]
    static extern int waveInUnprepareHeader(IntPtr hwi, IntPtr pwh, uint cbwh);

    [DllImport("winmm.dll")]
    static extern int waveInAddBuffer(IntPtr hwi, IntPtr pwh, uint cbwh);

    [DllImport("winmm.dll")]
    static extern int waveInStart(IntPtr hwi);

    [DllImport("winmm.dll")]
    static extern int waveInStop(IntPtr hwi);

    [DllImport("winmm.dll")]
    static extern int waveInReset(IntPtr hwi);

    [DllImport("winmm.dll")]
    static extern int waveInClose(IntPtr hwi);
}