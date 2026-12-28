using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace UnTune.Audio;

/// <summary>The sound of one program, or of all except UnTune, straight from Windows. No cable, no driver.</summary>
internal sealed unsafe class LoopSource : IDisposable
{
    private const int Capacity = 44100;
    private readonly IAudioClient client;
    private readonly IAudioCaptureClient capture;
    private readonly float[] ring = new float[Capacity * 2];
    private int start;

    public int Pid { get; }
    public int Count { get; private set; }
    /// <summary>When Windows last delivered something, in Environment.TickCount.</summary>
    public int LastPacket { get; private set; } = Environment.TickCount;
    public int Lost { get; private set; }

    /// <summary>pid 0: every program except UnTune itself.</summary>
    public LoopSource(int pid, int me, EventWaitHandle tick)
    {
        Pid = pid;
        client = pid == 0 ? CoreAudio.ProcessLoopback(me, false) : CoreAudio.ProcessLoopback(pid, true);
        IntPtr format = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(WaveFormat)));
        try
        {
            Marshal.StructureToPtr(WaveFormat.Float(44100, 2), format, false);
            CoreAudio.Check(client.Initialize(CoreAudio.Shared,
                StreamFlags.Loopback | StreamFlags.EventCallback | StreamFlags.AutoConvertPcm | StreamFlags.SrcDefaultQuality, 2_000_000, 0, format, IntPtr.Zero),
                "listen to other programs");
        }
        finally
        {
            Marshal.FreeHGlobal(format);
        }
        CoreAudio.Check(client.SetEventHandle(tick.SafeWaitHandle.DangerousGetHandle()), "listen to other programs");
        capture = CoreAudio.Service<IAudioCaptureClient>(client);
        CoreAudio.Check(client.Start(), "listen to other programs");
    }

    /// <summary>Takes everything Windows has ready.</summary>
    public void Drain()
    {
        while (true)
        {
            int hr = capture.GetNextPacketSize(out uint frames);
            CoreAudio.Check(hr, "read the sound of other programs");
            if (frames == 0) return;
            CoreAudio.Check(capture.GetBuffer(out IntPtr data, out frames, out uint flags, out _, out _), "read the sound of other programs");
            float* from = (float*)data;
            bool silent = (flags & CoreAudio.BufferSilent) != 0;
            for (int i = 0; i < frames; i++)
            {
                if (Count == Capacity)
                {
                    start = (start + 1) % Capacity;
                    Count--;
                    Lost++;
                }
                int at = (start + Count++) % Capacity * 2;
                ring[at] = silent ? 0f : from[2 * i];
                ring[at + 1] = silent ? 0f : from[2 * i + 1];
            }
            capture.ReleaseBuffer(frames);
            LastPacket = Environment.TickCount;
        }
    }

    /// <summary>Adds up to n frames, turned up by gain, to x.</summary>
    public void AddTo(float[][] x, int n, float gain)
    {
        int have = Math.Min(n, Count);
        for (int i = 0; i < have; i++)
        {
            int at = (start + i) % Capacity * 2;
            x[0][i] += ring[at] * gain;
            x[1][i] += ring[at + 1] * gain;
        }
        Skip(have);
    }

    public void Skip(int n)
    {
        n = Math.Min(n, Count);
        start = (start + n) % Capacity;
        Count -= n;
    }

    public void Dispose()
    {
        client.Stop();
        Marshal.ReleaseComObject(capture);
        Marshal.ReleaseComObject(client);
    }
}
