using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace UnTune.Audio;

/// <summary>Hands sound from the engine's thread to the player's thread without locks. Stereo frames at 44.1 kHz.</summary>
internal sealed class Ring
{
    public const int Size = 1 << 16;
    public readonly float[] Data = new float[Size * 2];
    private long written, read;

    public long Written => Volatile.Read(ref written);
    public long Read
    {
        get => Volatile.Read(ref read);
        set => Volatile.Write(ref read, value);
    }
    /// <summary>When the last sound that was not silence was written, in Environment.TickCount.</summary>
    public volatile int LastSound;

    public void Write(float[] stereo, int frames)
    {
        long w = written;
        if (w - Read > Size - frames - 64) return;                          // the player is gone: drop
        for (int i = 0; i < frames; i++)
        {
            int at = (int)((w + i) & (Size - 1)) * 2;
            Data[at] = stereo[2 * i];
            Data[at + 1] = stereo[2 * i + 1];
        }
        Volatile.Write(ref written, w + frames);
    }
}

/// <summary>
/// Plays the voice on a sound device. It keeps the delay as short as this PC can hold:
///  - the speed is changed by less than half a percent to keep a small reserve ready,
///  - the reserve grows after a gap and shrinks again, slowly, when all is well,
///  - what was learned is remembered for this device.
/// </summary>
internal sealed unsafe class Player : IDisposable
{
    private const int Taps = 32, Phases = 256, Fade = 128;
    private const double InRate = 44100;

    private readonly Ring ring;
    private readonly Thread thread;
    private readonly AutoResetEvent ready = new(false);
    private readonly IAudioClient client;
    private readonly IAudioRenderClient render;
    private readonly IntPtr format;
    private readonly int rate, channels;
    private readonly uint size;
    private readonly float[] kernel;
    private volatile bool alive = true, fadeOut;

    public string Id { get; }
    public string Name { get; }
    public int PeriodMs { get; }
    public volatile string Failure = "";
    public volatile int Gaps, Jumps;
    /// <summary>The reserve that is kept ready, in ms.</summary>
    public volatile float ReserveMs;
    /// <summary>From the engine's hands to the device, in ms.</summary>
    public volatile float DelayMs;
    public volatile bool Faded;
    public static bool Trace { get; set; }

    public Player(IMMDevice device, Ring ring, float reserveMs)
    {
        this.ring = ring;
        ReserveMs = reserveMs <= 0 ? 10f : Math.Max(4f, Math.Min(60f, reserveMs));
        device.GetId(out string id);
        Id = id;
        Name = CoreAudio.NameOf(device);
        client = CoreAudio.Activate<IAudioClient>(device);
        CoreAudio.Check(client.GetMixFormat(out format), "open " + Name);
        WaveFormat f = Marshal.PtrToStructure<WaveFormat>(format);
        rate = (int)f.SampleRate;
        channels = f.Channels;
        bool isFloat = f.BitsPerSample == 32 && (f.Tag == 3 || (f.Tag == 0xFFFE && Marshal.PtrToStructure<Guid>(format + 24) == new Guid("00000003-0000-0010-8000-00aa00389b71")));
        uint period = isFloat ? ShortPeriod() : 0;
        if (period == 0)
        {
            StreamFlags flags = StreamFlags.EventCallback;
            if (!isFloat)
            {
                channels = 2;
                Marshal.StructureToPtr(WaveFormat.Float(rate, 2), format, false);
                flags |= StreamFlags.AutoConvertPcm | StreamFlags.SrcDefaultQuality;
            }
            CoreAudio.Check(client.Initialize(CoreAudio.Shared, flags, 300_000, 0, format, IntPtr.Zero), "play on " + Name);
            client.GetDevicePeriod(out long usual, out _);
            period = (uint)(usual * rate / 10_000_000);
        }
        PeriodMs = (int)Math.Round(1000.0 * period / rate);
        this.period = (int)period;
        CoreAudio.Check(client.GetBufferSize(out size), "play on " + Name);
        CoreAudio.Check(client.SetEventHandle(ready.SafeWaitHandle.DangerousGetHandle()), "play on " + Name);
        render = CoreAudio.Service<IAudioRenderClient>(client);

        // sinc filter: 44.1 kHz to the rate of the device, at any speed close to 1
        kernel = new float[(Phases + 1) * Taps];
        double cut = Math.Min(1, rate / InRate) * 0.94;
        for (int p = 0; p <= Phases; p++)
        {
            double sum = 0;
            for (int t = 0; t < Taps; t++)
            {
                double x = t - (Taps / 2 - 1) - (double)p / Phases, w = 0.5 + 0.5 * Math.Cos(Math.PI * x / (Taps / 2));
                double v = Math.Abs(x) >= Taps / 2 ? 0 : (Math.Abs(x) < 1e-9 ? cut : Math.Sin(Math.PI * cut * x) / (Math.PI * x)) * w;
                kernel[p * Taps + t] = (float)v;
                sum += v;
            }
            for (int t = 0; t < Taps; t++) kernel[p * Taps + t] /= (float)sum;
        }
        thread = new Thread(Run) { IsBackground = true, Name = "UnTune player", Priority = ThreadPriority.Highest };
        thread.Start();
    }

    private readonly int period;

    /// <summary>Windows 10 and later can exchange sound with the device more often than every 10 ms.</summary>
    private uint ShortPeriod()
    {
        if (client is not IAudioClient3 c) return 0;
        if (c.GetSharedModeEnginePeriod(format, out uint usual, out uint step, out uint least, out uint most) < 0 || step == 0) return 0;
        uint want = Math.Max(least, (uint)(rate / 200));                    // about 5 ms
        want = Math.Min(most, (want + step - 1) / step * step);
        if (want >= usual) want = usual;
        return c.InitializeSharedAudioStream(StreamFlags.EventCallback, want, format, IntPtr.Zero) >= 0 ? want : 0;
    }

    private void Run()
    {
        using IDisposable pro = Native.ProAudio();
        try
        {
            Loop();
        }
        catch (Exception e)
        {
            Failure = e.Message.Length > 0 ? e.Message : e.GetType().Name;
        }
        finally
        {
            Faded = true;
            client.Stop();
        }
    }

    private void Loop()
    {
        int wantPad = Math.Min((int)size, Math.Max(2 * period, rate / 100));
        CoreAudio.Check(render.GetBuffer((uint)Math.Min(wantPad, (int)size), out _), "play on " + Name);
        render.ReleaseBuffer((uint)Math.Min(wantPad, (int)size), CoreAudio.BufferSilent);
        CoreAudio.Check(client.Start(), "play on " + Name);
        client.GetStreamLatency(out long latency);

        double position = ring.Written, speed = 1;                          // where we are in the ring, in 44.1 kHz frames
        bool playing = false;
        int fadeIn = 0, windowStart = Environment.TickCount, gapAt = 0, calm = windowStart;
        double least = double.MaxValue, before = double.MaxValue;
        bool gapPending = false;
        double fillSum = 0;
        long filledAt = System.Diagnostics.Stopwatch.GetTimestamp();
        int filled = wantPad;
        int fillCount = 0;

        while (alive)
        {
            if (!ready.WaitOne(500)) CoreAudio.Check(client.GetCurrentPadding(out _), "keep playing on " + Name);
            CoreAudio.Check(client.GetCurrentPadding(out uint pad), "keep playing on " + Name);
            int now = Environment.TickCount;
            long clock = System.Diagnostics.Stopwatch.GetTimestamp();
            double since = (double)(clock - filledAt) / System.Diagnostics.Stopwatch.Frequency;
            filledAt = clock;
            if (pad == 0 && playing && since > (double)filled / rate + 0.0015)       // we came too late and the device ran dry: keep more in it
            {
                if (wantPad + period <= size) wantPad += period;
                Gaps++;
                calm = now;
                if (Trace) Console.WriteLine($"device dry: {since * 1000:F1} ms since the last visit, {1000.0 * filled / rate:F1} ms were ready");
            }
            filled = Math.Max(wantPad, (int)pad);
            int n = wantPad - (int)pad;
            if (n <= 0) continue;
            CoreAudio.Check(render.GetBuffer((uint)n, out IntPtr data), "play on " + Name);
            float* o = (float*)data;
            double step = InRate / rate * speed;
            double have = ring.Written - position - Taps / 2 - 1;

            if (!playing)
            {
                // wait until the reserve is there: one block of the engine, one of ours, and the safety margin
                double need = Engine.Separator.Hop + n * step + ReserveMs * InRate / 1000;
                if (have >= need)
                {
                    if (have > need + 1024) position = ring.Written - need - Taps / 2 - 1;
                    have = ring.Written - position - Taps / 2 - 1;
                    playing = true;
                    fadeIn = 0;
                    least = before = double.MaxValue;
                    windowStart = now;
                    if (gapPending && unchecked(now - gapAt) < 250)         // sound went on after a short hole: that was a gap
                    {
                        Gaps++;
                        calm = now;
                        ReserveMs = Math.Min(60, ReserveMs + 3);
                        if (Trace) Console.WriteLine($"gap: the engine was late. Reserve is now {ReserveMs} ms");
                    }
                    gapPending = false;
                }
            }
            int can = playing ? (int)Math.Max(0, Math.Min(n, Math.Floor(have / step))) : 0;
            bool ends = playing && (can < n || fadeOut);
            for (int i = 0; i < can; i++)
            {
                long whole = (long)position;
                double part = (position - whole) * Phases;
                int phase = (int)part;
                float mix = (float)(part - phase), l = 0, r = 0;
                fixed (float* k = &kernel[phase * Taps], d = ring.Data)
                {
                    float* k2 = k + Taps;
                    long first = whole - (Taps / 2 - 1);
                    for (int t = 0; t < Taps; t++)
                    {
                        float c = k[t] + mix * (k2[t] - k[t]);
                        float* s = d + ((first + t) & (Ring.Size - 1)) * 2;
                        l += c * s[0];
                        r += c * s[1];
                    }
                }
                position += step;
                float g = 1;
                if (fadeIn < Fade) g = (float)++fadeIn / Fade;
                if (ends && can - i <= Fade) g = Math.Min(g, (float)(can - i - 1) / Fade);
                Put(o + i * channels, l * g, r * g);
            }
            for (int i = can * channels; i < n * channels; i++) o[i] = 0;
            render.ReleaseBuffer((uint)n, 0);
            if (playing) ring.Read = (long)position - Taps;
            else ring.Read = Math.Max(ring.Read, ring.Written - Ring.Size / 2);

            if (ends)
            {
                playing = false;
                if (fadeOut)
                {
                    Faded = true;
                    fadeOut = false;
                    hold = true;
                }
                else if (unchecked(now - ring.LastSound) < 60)
                {
                    gapPending = true;
                    gapAt = now;
                }
            }
            if (hold) Faded = true;
            if (!playing) continue;

            // steer: how much was left at the tightest moment of the last half second?
            double left = ring.Written - position - Taps / 2 - 1;
            fillSum += left;
            fillCount++;
            least = Math.Min(least, left);
            if (unchecked(now - windowStart) >= 500)
            {
                double tight = Math.Min(least, before), goal = ReserveMs * InRate / 1000, off = tight - goal;
                if (off > InRate * 0.06)                                    // far behind, after the PC was very busy: jump ahead once
                {
                    position += off;
                    fadeIn = 0;
                    Jumps++;
                    before = double.MaxValue;
                }
                else before = least;
                speed = 1 + Math.Max(-0.004, Math.Min(0.004, off / (InRate * 3)));
                DelayMs = (float)(1000 * fillSum / fillCount / InRate + 1000.0 * (wantPad - n / 2.0) / rate + latency / 10000.0);
                fillSum = fillCount = 0;
                least = double.MaxValue;
                windowStart = now;
                if (unchecked(now - calm) > 60_000)                         // a quiet minute: try with a little less
                {
                    calm = now;
                    ReserveMs = Math.Max(4, ReserveMs - 0.5f);
                }
            }
        }
    }

    private bool hold;

    private void Put(float* o, float l, float r)
    {
        if (channels == 1)
        {
            o[0] = 0.5f * (l + r);
            return;
        }
        o[0] = l;
        o[1] = r;
        for (int c = 2; c < channels; c++) o[c] = 0;
    }

    /// <summary>Ends without a click. Returns when it is quiet.</summary>
    public void FadeOut()
    {
        fadeOut = true;
        for (int i = 0; i < 20 && !Faded; i++) Thread.Sleep(5);
    }

    public void Dispose()
    {
        alive = false;
        ready.Set();
        thread.Join(1000);
        Marshal.ReleaseComObject(render);
        Marshal.ReleaseComObject(client);
        Marshal.FreeCoTaskMem(format);
    }
}
