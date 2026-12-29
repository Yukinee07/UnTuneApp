// Checks of the Windows engine. Everything plays into the virtual cable "CABLE Input", so nothing is heard.
//   Bench model in.f32 out.f32 [light]   run a file (stereo float, 44.1 kHz) through the model wrapper
//   Bench speed                          time per block for 1, 2 and 4 threads
//   Bench play file.f32 [device]         a stand-in for a video player
//   Bench live file.f32 folder [load]    the whole path: player, capture, model, player; writes folder/heard.f32 and folder/in.f32
//   Bench levels                         the balance and the volume of every program, as Windows has them
//   Bench held                           how many programs are still turned down
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using UnTune.Audio;
using UnTune.Engine;

namespace UnTune.Bench;

internal static unsafe class Program
{
    private static readonly string Exe = Assembly.GetExecutingAssembly().Location;

    /// <summary>The player has another name than the engine. Windows keeps the levels by name, so with one name they would turn down each other.</summary>
    private static string Tone()
    {
        string to = Path.Combine(Path.GetDirectoryName(Exe)!, "Tone.exe");
        File.Copy(Exe, to, true);
        return to;
    }

    private static float[] Load(string p)
    {
        byte[] b = File.ReadAllBytes(p);
        var f = new float[b.Length / 4];
        Buffer.BlockCopy(b, 0, f, 0, b.Length);
        return f;
    }

    private static void Save(string p, IList<float> f)
    {
        float[] a = f as float[] ?? f.ToArray();
        var b = new byte[a.Length * 4];
        Buffer.BlockCopy(a, 0, b, 0, b.Length);
        File.WriteAllBytes(p, b);
    }

    private static IntPtr Format()
    {
        IntPtr p = Marshal.AllocHGlobal(18);
        Marshal.StructureToPtr(WaveFormat.Float(44100, 2), p, false);
        return p;
    }

    private static IMMDevice Device(EDataFlow flow, string name)
    {
        CoreAudio.Enumerator().EnumAudioEndpoints(flow, 1, out IMMDeviceCollection c);
        c.GetCount(out int n);
        for (int i = 0; i < n; i++)
        {
            c.Item(i, out IMMDevice d);
            if (CoreAudio.NameOf(d).StartsWith(name)) return d;
        }
        throw new Exception("no device " + name);
    }

    private static void Play(float[] f, string device)
    {
        IAudioClient c = CoreAudio.Activate<IAudioClient>(Device(EDataFlow.Render, device));
        CoreAudio.Check(c.Initialize(0, StreamFlags.AutoConvertPcm | StreamFlags.SrcDefaultQuality, 2_000_000, 0, Format(), IntPtr.Zero), "init");
        c.GetBufferSize(out uint size);
        IAudioRenderClient r = CoreAudio.Service<IAudioRenderClient>(c);
        bool started = false;
        for (int at = 0; at < f.Length / 2;)
        {
            c.GetCurrentPadding(out uint pad);
            int n = Math.Min((int)(size - pad), f.Length / 2 - at);
            if (n > 0)
            {
                r.GetBuffer((uint)n, out IntPtr d);
                Marshal.Copy(f, at * 2, d, n * 2);
                r.ReleaseBuffer((uint)n, 0);
                at += n;
            }
            if (!started)
            {
                c.Start();
                started = true;
            }
            Thread.Sleep(10);
        }
        Thread.Sleep(220);
        c.Stop();
    }

    private sealed class Recorder
    {
        private readonly List<float> all = new(44100 * 120);
        private volatile bool on = true;
        private readonly Thread t;

        public Recorder()
        {
            var go = new ManualResetEventSlim();
            t = new Thread(() =>
            {
                IAudioClient c = CoreAudio.Activate<IAudioClient>(Device(EDataFlow.Capture, "CABLE Output"));
                CoreAudio.Check(c.Initialize(0, StreamFlags.AutoConvertPcm | StreamFlags.SrcDefaultQuality, 10_000_000, 0, Format(), IntPtr.Zero), "init cable");
                IAudioCaptureClient cap = CoreAudio.Service<IAudioCaptureClient>(c);
                c.Start();
                go.Set();
                while (on)
                {
                    while (cap.GetNextPacketSize(out uint n) >= 0 && n > 0)
                    {
                        cap.GetBuffer(out IntPtr d, out n, out uint flags, out _, out _);
                        var f = (float*)d;
                        for (int i = 0; i < 2 * n; i++) all.Add((flags & 2) != 0 ? 0 : f[i]);
                        cap.ReleaseBuffer(n);
                    }
                    Thread.Sleep(5);
                }
                c.Stop();
            }) { Priority = ThreadPriority.AboveNormal };
            t.Start();
            go.Wait();
        }

        public List<float> Stop()
        {
            on = false;
            t.Join();
            return all;
        }
    }

    private static Settings TestSettings()
    {
        Device(EDataFlow.Render, "CABLE Input").GetId(out string id);
        return new Settings { Output = id, Gaps = 0 };
    }

    private static int Main(string[] a)
    {
        int code = 0;
        var t = new Thread(() => code = Go(a));                              // Core Audio wants a thread that is not a window thread
        t.SetApartmentState(ApartmentState.MTA);
        t.Start();
        t.Join();
        return code;
    }

    private static int Go(string[] a)
    {
        switch (a[0])
        {
            case "--guard":
                try { Process.GetProcessById(int.Parse(a[1])).WaitForExit(); } catch (ArgumentException) { }
                if (Journal.Open && Quiet.LookBack(() => !Journal.Open || Mutex.TryOpenExisting(@"Local\UnTune.Running", out _))) Journal.Done();
                return 0;
            case "--restore":
                Quiet.RestoreAll();
                Journal.Done();
                return 0;
            case "held":
                Console.WriteLine("programs turned down (open, saved): " + Quiet.CountHeld() + ", journal open: " + Journal.Open);
                return 0;
            case "play":
                Play(Load(a[1]), a.Length > 2 ? a[2] : "CABLE Input");
                return 0;
            case "model":
            {
                float[] f = Load(a[1]);
                var s = new Separator(LiveEngine.Models, a.Length > 3 ? LiveEngine.Small : LiveEngine.Best, 2);
                float[][] x = [new float[512], new float[512]], y = [new float[512], new float[512]];
                var o = new List<float>();
                for (int k = 0; k + 1024 <= f.Length; k += 1024)
                {
                    for (int i = 0; i < 512; i++) (x[0][i], x[1][i]) = (f[k + 2 * i], f[k + 2 * i + 1]);
                    s.Process(x, y);
                    for (int i = 0; i < 512; i++) { o.Add(y[0][i]); o.Add(y[1][i]); }
                }
                Save(a[2], o);
                return 0;
            }
            case "speed":
                foreach ((string name, int threads) in new[] { (LiveEngine.Best, 1), (LiveEngine.Best, 2), (LiveEngine.Best, 4), (LiveEngine.Small, 1) })
                {
                    using var s = new Separator(LiveEngine.Models, name, threads);
                    Console.WriteLine($"{name} threads {threads}: slow block {LiveEngine.Time(s, 400):F2} ms of 11.61");
                }
                return 0;
            case "levels":                                                  // the balance and the volume of every session, as Windows has them
            {
                CoreAudio.Enumerator().EnumAudioEndpoints(EDataFlow.Render, 1, out IMMDeviceCollection list);
                list.GetCount(out int n);
                for (int d = 0; d < n; d++)
                {
                    list.Item(d, out IMMDevice device);
                    CoreAudio.Activate<IAudioSessionManager2>(device).GetSessionEnumerator(out IAudioSessionEnumerator all);
                    all.GetCount(out int k);
                    for (int i = 0; i < k; i++)
                    {
                        all.GetSession(i, out IAudioSessionControl2 c);
                        c.GetProcessId(out uint pid);
                        c.GetState(out int state);
                        var v = (IChannelAudioVolume)c;
                        v.GetChannelCount(out uint m);
                        var f = new float[m];
                        v.GetAllVolumes(m, f);
                        ((ISimpleAudioVolume)c).GetMasterVolume(out float level);
                        ((IAudioMeterInformation)c).GetPeakValue(out float peak);
                        Console.WriteLine($"  {CoreAudio.NameOf(device).Substring(0, 8)} {Path.GetFileName(Native.PathOf((int)pid)),-22} {pid,6} state {state} balance {string.Join("/", f.Select(x => x.ToString("G3")))} volume {level:G3} peak {peak:G3}");
                    }
                }
                return 0;
            }
            case "sessions":                                                // who has sound now, and is anything turned down?
            {
                var q = new Quiet(new AutoResetEvent(false));
                q.Refresh();
                foreach (ProgramInfo i in q.Programs()) Console.WriteLine($"  {i.Exe,-28} {i.Name,-34} {(i.Active ? "playing" : "idle")}");
                Console.WriteLine($"active, turned down: {q.ActiveCount}");
                return 0;
            }
            case "late":                                                    // a program that starts while Live is on: how long is it heard at full level?
                return Late(a);
            case "programs":                                                // only the test player is cleaned, every program of the user is left out
            {
                string[] others = a[2].Split('|');
                Settings set = TestSettings();
                set.Skip = string.Join("|", others);
                Process p = Process.Start(new ProcessStartInfo(Tone(), $"play \"{a[1]}\"") { UseShellExecute = false, CreateNoWindow = true })!;
                using var engine = new LiveEngine(set);
                engine.Start();
                for (int i = 0; i < 5; i++)
                {
                    Thread.Sleep(1500);
                    Console.WriteLine($"  {engine.State} {engine.Error} in {engine.Stats.InDb:F1} dB voice {engine.Stats.OutDb:F1} dB gaps {engine.Stats.Gaps} | " + string.Join(", ", engine.Programs.Where(x => x.Active).Select(x => x.Exe + (x.Skipped ? " left alone" : " cleaned"))));
                    if (i == 2) { set.SetSkip("Tone.exe", true); engine.Refresh(); Console.WriteLine("  now the player is left out too:"); }
                }
                Console.WriteLine("turned down now: " + Quiet.CountHeld());
                engine.Stop();
                p.Kill();
                Console.WriteLine("after stop: " + Quiet.CountHeld());
                return 0;
            }
            case "burn":                                                    // every core busy, for at most 10 s
            {
                Process.GetCurrentProcess().PriorityClass = ProcessPriorityClass.Normal;
                var until = Stopwatch.StartNew();
                int ms = Math.Min(10, int.Parse(a[1])) * 1000;
                Thread[] all = Enumerable.Range(0, Environment.ProcessorCount).Select(_ => new Thread(() => { double z = 1; while (until.ElapsedMilliseconds < ms) for (int i = 0; i < 10000; i++) z = Math.Sqrt(z + 1); })).ToArray();
                foreach (Thread t in all) t.Start();
                foreach (Thread t in all) t.Join();
                return 0;
            }
            case "live":
                return Live(a);
        }
        return 1;
    }

    private static int Late(string[] a)
    {
        Process first = Process.Start(new ProcessStartInfo(Tone(), $"play \"{a[1]}\"") { UseShellExecute = false, CreateNoWindow = true })!;
        var changed = new AutoResetEvent(false);
        var q = new Quiet(changed) { OnlyPid = first.Id };
        q.Refresh();
        q.HoldAll();
        var watch = Stopwatch.StartNew();
        double heldAt = -1;
        while (watch.ElapsedMilliseconds < 3000 && heldAt < 0)
        {
            changed.WaitOne(300);
            q.Refresh();
            if (q.Pids().Contains(first.Id)) heldAt = watch.Elapsed.TotalMilliseconds;
        }
        var rec = new Recorder();
        Thread.Sleep(800);
        List<float> heard = rec.Stop();
        Console.WriteLine($"turned down {heldAt:F0} ms after it was started (this includes the time it needs to load), loudest sample after that {20 * Math.Log10(heard.Max(Math.Abs) + 1e-9):F0} dB");
        first.Kill();
        first.WaitForExit();
        q.Release();
        Console.WriteLine("still held " + Quiet.CountHeld());
        return 0;
    }

    private static int Live(string[] a)
    {
        bool load = a.Contains("load"), crash = a.Contains("crash");
        Process player = Process.Start(new ProcessStartInfo(Tone(), $"play \"{a[1]}\"") { UseShellExecute = false, CreateNoWindow = true })!;
        Settings set = TestSettings();
        Player.Trace = true;
        using var engine = new LiveEngine(set) { OnlyPid = player.Id };
        var fed = new List<float>(44100 * 120);
        engine.Tap = (x, _) => { for (int i = 0; i < 512; i++) { fed.Add(x[0][i]); fed.Add(x[1][i]); } };
        var watch = Stopwatch.StartNew();
        engine.Start();
        while (engine.State == LiveState.Starting) Thread.Sleep(5);
        Console.WriteLine($"ready after {watch.ElapsedMilliseconds} ms, state {engine.State} {engine.Error}");
        if (engine.State != LiveState.On) return 1;
        var rec = new Recorder();
        if (crash)
        {
            Thread.Sleep(1500);
            Console.WriteLine("turned down while live: " + Quiet.CountHeld());
            if (a.Contains("closed"))
            {
                player.Kill();
                player.WaitForExit();
                Thread.Sleep(1500);
                Console.WriteLine("the player closed meanwhile: " + Quiet.CountHeld());
            }
            if (a.Contains("quit")) engine.Stop();
            Console.WriteLine("now the program is gone");
            Process.GetCurrentProcess().Kill();
        }
        // The load is a separate, ordinary program. Inside this process it would inherit the high priority and stall the whole PC.
        Process? burner = load ? Process.Start(new ProcessStartInfo(Exe, "burn 8") { UseShellExecute = false, CreateNoWindow = true }) : null;
        int last = Environment.TickCount;
        float worst = 0, avg = 0;
        int k = 0;
        while (!player.HasExited)
        {
            Thread.Sleep(50);
            worst = Math.Max(worst, engine.Stats.SlowBlockMs);
            if (Environment.TickCount - last < 2000) continue;
            last = Environment.TickCount;
            LiveStats s = engine.Stats;
            avg += s.BlockMs;
            k++;
            Console.WriteLine($"  in {s.InDb,6:F1} dB  voice {s.OutDb,6:F1} dB  block {s.BlockMs:F1} ms (slowest {s.SlowBlockMs:F1})  delay {s.DelayMs:F0} ms  gaps {s.Gaps}  threads {s.Threads}  {s.Device}");
        }
        burner?.WaitForExit(10_000);
        Thread.Sleep(300);
        int gaps = engine.Stats.Gaps;
        watch.Restart();
        engine.Stop();
        Console.WriteLine($"stopped in {watch.ElapsedMilliseconds} ms. gaps {gaps}, block {avg / Math.Max(1, k):F2} ms, slowest {worst:F1} ms, still held {Quiet.CountHeld()}, journal {Journal.Open}, state {engine.State} {engine.Error}");
        Save(Path.Combine(a[2], "heard.f32"), rec.Stop());
        Save(Path.Combine(a[2], "in.f32"), fed);
        return gaps;
    }
}
