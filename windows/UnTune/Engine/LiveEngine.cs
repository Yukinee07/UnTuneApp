using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using UnTune.Audio;

namespace UnTune.Engine;

public enum LiveState { Off, Starting, On, Error }

/// <summary>What the window shows. Written by the sound threads.</summary>
public sealed class LiveStats
{
    public volatile float InDb = -100, OutDb = -100, BlockMs, SlowBlockMs, DelayMs;
    public volatile int Gaps, Threads;
    public volatile bool Sound, Light, Hot;
    public volatile string Device = "", Note = "";
    public readonly float[] In = new float[Separator.Bands], Voice = new float[Separator.Bands];
}

/// <summary>
/// Everything that happens between Start and Stop:
/// Windows gives a copy of what the programs play, V19 keeps the voice, the player plays it, the originals stay quiet.
/// </summary>
public sealed class LiveEngine : IDisposable
{
    public static readonly string Models = Path.Combine(Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location)!, "models");
    public const string Best = "untune_v19_core_int8", Small = "untune_light_v19_int8";

    private readonly Settings set;
    private readonly AutoResetEvent wake = new(false), tick = new(false);
    private readonly ManualResetEventSlim stop = new();
    private readonly object gate = new();
    private readonly int me = Process.GetCurrentProcess().Id;
    private Thread? control;
    private Separator? separator;
    private string loadedFor = "";

    // shared by the control thread and the engine thread
    private volatile LoopSource[] sources = [];
    private volatile LoopSource[] used = [];
    private volatile bool running, armed, rebuild;
    private volatile string engineFailure = "";
    private volatile int activePrograms = 1;
    private volatile Ring ring = new();
    private volatile int lastHeard;

    public LiveStats Stats { get; private set; } = new();
    public volatile ProgramInfo[] Programs = [];
    public LiveState State { get; private set; }
    public string Error { get; private set; } = "";
    public event Action? Changed;

    /// <summary>For tests: capture and quiet only this process.</summary>
    public int OnlyPid;
    /// <summary>For tests: what went in and what came out.</summary>
    internal Action<float[][], float[]>? Tap { get; set; }

    public LiveEngine(Settings settings) => set = settings;

    private void Become(LiveState s, string error = "")
    {
        State = s;
        Error = error;
        Changed?.Invoke();
    }

    public void Start()
    {
        lock (gate)
        {
            if (control is { IsAlive: true }) return;
            stop.Reset();
            Stats = new LiveStats();
            Become(LiveState.Starting);
            control = new Thread(Control) { IsBackground = false, Name = "UnTune control" };
            control.SetApartmentState(ApartmentState.MTA);
            control.Start();
        }
    }

    public void Stop()
    {
        lock (gate)
        {
            stop.Set();
            wake.Set();
            control?.Join(8000);
        }
    }

    /// <summary>A setting changed that needs more than new numbers: the programs, the device or the model.</summary>
    public void Refresh() => wake.Set();

    /// <summary>The PC woke up: old connections to the sound system may be dead without saying so.</summary>
    public void Rebuild()
    {
        rebuild = true;
        wake.Set();
    }

    public void Dispose()
    {
        Stop();
        separator?.Dispose();
        separator = null;
    }

    // ------------------------------------------------------------------ control thread
    private void Control()
    {
        Quiet? quiet = null;
        Player? player = null;
        Thread? engine = null;
        string failure = "";
        Process self = Process.GetCurrentProcess();
        try
        {
            Native.KeepFullSpeed(true);
            self.PriorityClass = ProcessPriorityClass.High;
            LoadModel();
            Journal.Begin(Assembly.GetExecutingAssembly().Location);
            ring = new Ring();
            player = OpenPlayer(ring);
            quiet = new Quiet(wake) { OnlyPid = OnlyPid, Skips = set.Skips };
            quiet.SkipSystem = PerProgram;
            quiet.Refresh();

            armed = false;
            engineFailure = "";
            running = true;
            if (!PerProgram) sources = [new LoopSource(OnlyPid, me, tick)];
            engine = new Thread(EngineLoop) { IsBackground = true, Name = "UnTune engine", Priority = ThreadPriority.Highest };
            engine.Start();
            quiet.HoldAll();
            UpdateSources(quiet);
            Thread.Sleep(40);                                               // what was captured before the originals went quiet
            armed = true;
            Become(LiveState.On);

            int deaf = 0, failures = 0, lastFailure = 0;
            bool triedAgain = false;
            string skip = set.Skip, output = set.Output, model = set.Model;
            while (!stop.IsSet)
            {
                wake.WaitOne(300);
                if (stop.IsSet) break;
                quiet.SkipSystem = PerProgram;
                quiet.Refresh();
                if (skip != set.Skip)
                {
                    skip = set.Skip;
                    quiet.HoldAll();
                }
                UpdateSources(quiet);
                activePrograms = Math.Max(1, quiet.ActiveCount);
                Programs = quiet.Programs();

                if (model != set.Model)                                     // the engine rests for a moment while the model changes
                {
                    model = set.Model;
                    StopEngine(ref engine);
                    LoadModel();
                    StartEngine(ref engine);
                }
                string wanted = WantedDevice();
                if (player.Failure.Length > 0 || engineFailure.Length > 0 || (wanted.Length > 0 && wanted != player.Id) || output != set.Output || rebuild)
                {
                    output = set.Output;
                    bool broken = player.Failure.Length > 0 || engineFailure.Length > 0;
                    if (broken)
                    {
                        failures = unchecked(Environment.TickCount - lastFailure) > 30_000 ? 1 : failures + 1;
                        lastFailure = Environment.TickCount;
                        if (failures > 6) throw new AudioException(player.Failure.Length > 0 ? player.Failure : engineFailure, 0);
                        stop.Wait(200 * failures);                          // a headset that is reconnecting needs a moment
                        if (stop.IsSet) break;
                    }
                    Remember(player);
                    StopEngine(ref engine);
                    player.Dispose();
                    ring = new Ring();
                    try
                    {
                        player = OpenPlayer(ring);
                    }
                    catch (AudioException) when (failures <= 6)
                    {
                        failures++;
                        stop.Wait(400);
                        if (stop.IsSet) break;
                        player = OpenPlayer(ring);
                    }
                    if (engineFailure.Length > 0 || rebuild)
                    {
                        engineFailure = "";
                        rebuild = false;
                        Array.ForEach(sources, s => s.Dispose());
                        sources = [];
                        if (!PerProgram) sources = [new LoopSource(OnlyPid, me, tick)];
                        UpdateSources(quiet);
                    }
                    StartEngine(ref engine);
                }
                Stats.Gaps = player.Gaps;
                Stats.Device = player.Name;
                Stats.DelayMs = 2000f * Separator.Hop / Separator.Rate + 10 + Stats.BlockMs + player.DelayMs;

                // a held program plays, but nothing arrives: Windows does not share protected films
                if (unchecked(Environment.TickCount - lastHeard) < 1000) triedAgain = false;
                deaf = armed && quiet.Peak() > 0 && unchecked(Environment.TickCount - lastHeard) > 2500 ? deaf + 1 : 0;
                if (deaf == 3 && !triedAgain) rebuild = triedAgain = true;          // first a fresh start of the capture
                else if (deaf >= 6)
                {
                    deaf = 0;
                    string[] names = quiet.ReleaseBlocked();
                    if (names.Length > 0) Stats.Note = string.Join(" and ", names) + " does not share its sound (protected video), so it plays as it is.";
                }
            }
        }
        catch (Exception e)
        {
            failure = Explain(e);
        }
        finally
        {
            armed = false;
            if (player != null)
            {
                player.FadeOut();
                Remember(player);
            }
            StopEngine(ref engine);
            Array.ForEach(sources, s => s.Dispose());
            sources = [];
            if (quiet != null) LooksBack = quiet.Release();
            else Quiet.RestoreAll();
            quiet?.Dispose();
            player?.Dispose();
            Programs = [];
            try
            {
                self.PriorityClass = ProcessPriorityClass.Normal;
            }
            catch (System.ComponentModel.Win32Exception) { }
            Native.KeepFullSpeed(false);
            Become(failure.Length > 0 ? LiveState.Error : LiveState.Off, failure);
            ThreadPool.QueueUserWorkItem(_ => LookBack());
        }
    }

    /// <summary>For some seconds after Stop, when a program closed while it was turned down. UnTune must not end before.</summary>
    public bool LooksBack { get; private set; }

    /// <summary>Windows needs about 5 s to store the level of a program that has closed. One that opens again before that is still turned down.</summary>
    private void LookBack()
    {
        for (int i = 0; i < 20; i++)
        {
            Thread.Sleep(400);
            if (State is LiveState.On or LiveState.Starting) break;
            Quiet.RestoreOpen();
        }
        LooksBack = false;
    }

    private static string Explain(Exception e) => e switch
    {
        AudioException { Code: unchecked((int)0x80070002) } or AudioException { Code: unchecked((int)0x80004002) } =>
            "Your Windows is too old for UnTune. It needs Windows 10 version 2004 (May 2020) or newer.",
        FileNotFoundException or DirectoryNotFoundException => "A file of UnTune is missing. Please install it again.",
        DllNotFoundException => "A file of UnTune is missing. Please install it again.",
        _ => "UnTune had to stop: " + e.Message,
    };

    private bool PerProgram => OnlyPid == 0 && set.Skip.Length > 0;

    private void UpdateSources(Quiet quiet)
    {
        LoopSource[] now = sources;
        List<int> want = PerProgram ? quiet.Pids() : [OnlyPid];
        if (now.Length == want.Count && now.All(s => want.Contains(s.Pid))) return;
        var next = now.Where(s => want.Contains(s.Pid)).ToList();
        foreach (int pid in want.Where(p => next.All(s => s.Pid != p)))
        {
            try
            {
                next.Add(new LoopSource(pid, me, tick));
            }
            catch (AudioException) when (PerProgram) { }                    // it closed in the meantime
        }
        LoopSource[] list = [.. next];
        sources = list;
        tick.Set();
        for (int i = 0; i < 50 && running && used != list; i++) Thread.Sleep(2);     // the engine has let go of the old ones
        foreach (LoopSource old in now.Where(s => !list.Contains(s))) old.Dispose();
    }

    private void StopEngine(ref Thread? engine)
    {
        running = false;
        tick.Set();
        engine?.Join(2000);
        engine = null;
    }

    private void StartEngine(ref Thread? engine)
    {
        running = true;
        engine = new Thread(EngineLoop) { IsBackground = true, Name = "UnTune engine", Priority = ThreadPriority.Highest };
        engine.Start();
    }

    private void Remember(Player p)
    {
        set.Learn(p.Id, (int)Math.Round(p.ReserveMs));
    }

    // ------------------------------------------------------------------ devices
    private readonly IMMDeviceEnumerator devices = CoreAudio.Enumerator();

    public static bool IsCable(string name) => name.IndexOf("CABLE", StringComparison.OrdinalIgnoreCase) >= 0 || name.IndexOf("VB-Audio", StringComparison.OrdinalIgnoreCase) >= 0;

    /// <summary>Id and name of every device that can play now.</summary>
    public static List<(string Id, string Name)> Outputs()
    {
        var all = new List<(string, string)>();
        if (CoreAudio.Enumerator().EnumAudioEndpoints(EDataFlow.Render, 1, out IMMDeviceCollection list) < 0) return all;
        list.GetCount(out int n);
        for (int i = 0; i < n; i++)
            if (list.Item(i, out IMMDevice d) >= 0 && d.GetId(out string id) >= 0) all.Add((id, CoreAudio.NameOf(d)));
        return all;
    }

    private string WantedDevice()
    {
        if (set.Output.Length > 0 && devices.GetDevice(set.Output, out IMMDevice chosen) >= 0 && chosen.GetState(out int state) >= 0 && state == 1) return set.Output;
        if (devices.GetDefaultAudioEndpoint(EDataFlow.Render, ERole.Multimedia, out IMMDevice d) < 0) return "";
        d.GetId(out string id);
        // left over from the version that needed a virtual cable: nobody can hear a cable, so play on a real device
        if (!IsCable(CoreAudio.NameOf(d))) return id;
        List<(string Id, string Name)> real = Outputs().Where(o => !IsCable(o.Name)).ToList();
        return real.Count > 0 ? real[0].Id : id;
    }

    private Player OpenPlayer(Ring to)
    {
        string id = WantedDevice();
        if (id.Length == 0) throw new AudioException("No speakers or headphones were found. Connect one and press Start again", 0);
        CoreAudio.Check(devices.GetDevice(id, out IMMDevice d), "open the speakers");
        return new Player(d, to, set.LearnedMs(id));
    }

    // ------------------------------------------------------------------ model
    /// <summary>The time of a slow block (1 in 10) in ms, with noise that keeps the whole model busy.</summary>
    internal static float Time(Separator s, int blocks = 60)
    {
        var r = new Random(1);
        float[][] x = [new float[Separator.Hop], new float[Separator.Hop]], y = [new float[Separator.Hop], new float[Separator.Hop]];
        foreach (float[] c in x) for (int i = 0; i < c.Length; i++) c[i] = (float)(0.2 * (r.NextDouble() - 0.5));
        var t = new List<double>();
        for (int i = -15; i < blocks; i++)
        {
            long a = Stopwatch.GetTimestamp();
            s.Process(x, y);
            if (i >= 0) t.Add(1000.0 * (Stopwatch.GetTimestamp() - a) / Stopwatch.Frequency);
        }
        s.Reset();
        t.Sort();
        return (float)t[(int)(0.9 * t.Count)];
    }

    /// <summary>V19 with the fewest threads that keep up. A PC that is too slow for it gets Light V19.</summary>
    private void LoadModel()
    {
        if (separator != null && loadedFor == set.Model)
        {
            separator.Reset();
            return;
        }
        separator?.Dispose();
        separator = null;
        if (set.Model != "light")
        {
            float best = float.MaxValue;
            foreach (int threads in Environment.ProcessorCount >= 4 ? new[] { 1, 2, 4 } : [1, 2])
            {
                var s = new Separator(Models, Best, threads);
                float ms = Time(s);
                if (ms < best)
                {
                    separator?.Dispose();
                    separator = s;
                    best = ms;
                    Stats.Threads = threads;
                }
                else s.Dispose();
                if (best < 6.5f) break;                                     // more than half of the time is left
            }
            Stats.Light = false;
            if (set.Model == "auto" && best > 9f)
            {
                separator!.Dispose();
                separator = null;
            }
        }
        if (separator == null)
        {
            separator = new Separator(Models, Small, 1);
            Time(separator, 10);
            Stats.Threads = 1;
            Stats.Light = true;
        }
        loadedFor = set.Model;
    }

    // ------------------------------------------------------------------ engine thread
    private void EngineLoop()
    {
        using IDisposable pro = Native.ProAudio();
        try
        {
            Engine();
        }
        catch (Exception e)
        {
            engineFailure = e.Message.Length > 0 ? e.Message : e.GetType().Name;
            wake.Set();
        }
    }

    private void Engine()
    {
        const int hop = Separator.Hop;
        Separator model = separator!;
        Ring to = ring;
        LiveStats stats = Stats;
        var tone = new Tone(Separator.Rate);
        float[][] x = [new float[hop], new float[hop]], dry = [new float[hop], new float[hop]], y = [new float[hop], new float[hop]];
        var stereo = new float[2 * hop];
        double inE = 0, outE = 0, ms = 0, slow = 0;
        int count = 0, quietBlocks = 100, hotBlocks = 0, lastStats = Environment.TickCount;
        double toMs = 1000.0 / Stopwatch.Frequency;
        lastHeard = Environment.TickCount;

        while (running)
        {
            tick.WaitOne(20);
            LoopSource[] from = sources;
            used = from;
            foreach (LoopSource s in from) s.Drain();
            while (running && Ready(from))
            {
                long t0 = Stopwatch.GetTimestamp();
                Array.Clear(x[0], 0, hop);
                Array.Clear(x[1], 0, hop);
                foreach (LoopSource s in from) s.AddTo(x, hop, 1f / Quiet.Held);
                float peak = 0;
                for (int i = 0; i < hop; i++) peak = Math.Max(peak, Math.Max(Math.Abs(x[0][i]), Math.Abs(x[1][i])));

                // A program that is not turned down yet arrives a thousand times too loud. Leave this block out and turn it down.
                if (!armed || peak > 1.6f * activePrograms + 1f)
                {
                    if (armed && hotBlocks++ == 0) wake.Set();
                    stats.Hot = armed;
                    Array.Clear(x[0], 0, hop);
                    Array.Clear(x[1], 0, hop);
                    peak = 0;
                }
                else hotBlocks = 0;

                bool silent = peak < 1e-5f;
                quietBlocks = silent ? quietBlocks + 1 : 0;
                if (!silent) lastHeard = Environment.TickCount;
                model.Strength = set.Strength / 100f;
                model.Gaps = set.Gaps / 100f;
                if (quietBlocks > 40)                                       // nothing plays: the model rests and starts fresh later
                {
                    if (quietBlocks == 41)
                    {
                        model.Reset();
                        Array.Clear(model.BandIn, 0, Separator.Bands);
                        Array.Clear(model.BandVoice, 0, Separator.Bands);
                    }
                    Array.Clear(y[0], 0, hop);
                    Array.Clear(y[1], 0, hop);
                }
                else model.Process(x, y);
                tone.Run(y, dry, set, stereo);                              // dry is one block old, like y
                double took = (Stopwatch.GetTimestamp() - t0) * toMs;
                (dry, x) = (x, dry);
                if (quietBlocks < 2) to.LastSound = Environment.TickCount;
                to.Write(stereo, hop);
                Tap?.Invoke(dry, stereo);

                for (int i = 0; i < hop; i++)
                {
                    inE += dry[0][i] * dry[0][i] + dry[1][i] * dry[1][i];
                    outE += stereo[2 * i] * stereo[2 * i] + stereo[2 * i + 1] * stereo[2 * i + 1];
                }
                if (quietBlocks <= 40) ms += took;
                slow = Math.Max(slow, took);
                count++;
                for (int b = 0; b < Separator.Bands; b++)                   // rises at once, falls gently
                {
                    stats.In[b] = Math.Max(model.BandIn[b], 0.86f * stats.In[b]);
                    stats.Voice[b] = Math.Min(stats.In[b], Math.Max(set.Original ? model.BandIn[b] : model.BandVoice[b], 0.86f * stats.Voice[b]));
                }
            }
            if (unchecked(Environment.TickCount - lastStats) < 250) continue;
            lastStats = Environment.TickCount;
            stats.InDb = count == 0 ? -100 : (float)Math.Max(-100, 10 * Math.Log10(inE / count / hop / 2 + 1e-10));
            stats.OutDb = count == 0 ? -100 : (float)Math.Max(-100, 10 * Math.Log10(outE / count / hop / 2 + 1e-10));
            stats.Sound = stats.InDb > -90;
            if (count > 0) stats.BlockMs = (float)(ms / count);
            stats.SlowBlockMs = (float)slow;
            if (count == 0)
                for (int b = 0; b < Separator.Bands; b++)
                {
                    stats.In[b] *= 0.1f;
                    stats.Voice[b] *= 0.1f;
                }
            inE = outE = ms = slow = 0;
            count = 0;
        }
    }

    /// <summary>Is there a full block? With several programs, wait for all that are playing.</summary>
    private static bool Ready(LoopSource[] from)
    {
        int most = 0;
        foreach (LoopSource s in from) most = Math.Max(most, s.Count);
        if (most < Separator.Hop) return false;
        if (most > 3 * Separator.Hop) return true;
        foreach (LoopSource s in from)
            if (s.Count < Separator.Hop && unchecked(Environment.TickCount - s.LastPacket) < 40) return false;
        return true;
    }
}
