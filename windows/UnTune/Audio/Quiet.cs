using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32;

namespace UnTune.Audio;

/// <summary>One program that has sound, as the window shows it.</summary>
public sealed class ProgramInfo(string exe, string path, string name, bool active, bool skipped, bool blocked)
{
    public string Exe { get; } = exe;
    public string Path { get; } = path;
    public string Name { get; } = name;
    public bool Active { get; } = active;
    public bool Skipped { get; } = skipped;
    public bool Blocked { get; } = blocked;
}

/// <summary>
/// Keeps the original sound of other programs too quiet to hear (60 dB down) while UnTune plays the voice instead.
///
/// It uses the balance setting Windows keeps for every program, not the volume, so the volume mixer still shows and
/// changes the user's own levels. The copy UnTune hears is turned down by the same amount, without loss, and is turned
/// up again by the engine.
///
/// Windows remembers the balance of a program after it closes, so three things put it back: Stop, a small guard
/// process if UnTune crashes, and a task at the next sign-in if the power goes out.
/// Not thread safe: use it from one thread that is not the window's.
/// </summary>
internal sealed class Quiet : IDisposable
{
    /// <summary>The balance of a program that is held. An unusual number, so it cannot be mistaken for a setting of the user.</summary>
    public const float Held = 0.00098765f;

    private sealed class Item
    {
        public IAudioSessionControl2 Control = null!;
        public IChannelAudioVolume Volume = null!;
        public IAudioMeterInformation? Meter;
        public float[] Original = [];
        public int Pid;
        public string Exe = "", Path = "", Name = "", Key = "";
        public bool Down, Active, Blocked;
    }

    private sealed class Watcher(EventWaitHandle changed) : IAudioSessionNotification, IAgileObject
    {
        public int OnSessionCreated(IntPtr session)
        {
            changed.Set();
            return 0;
        }
    }

    private static Guid context = new("6e1f5d0c-3f0e-4b4e-9b58-5b7a1d1f7a55");
    private static readonly int Me = Process.GetCurrentProcess().Id;
    private static readonly Dictionary<string, string> Names = new(StringComparer.OrdinalIgnoreCase);

    private readonly IMMDeviceEnumerator devices = CoreAudio.Enumerator();
    private readonly Dictionary<string, (IAudioSessionManager2 Manager, Watcher Watch)> endpoints = [];
    private readonly Dictionary<string, Item> items = [];
    private readonly EventWaitHandle changed;
    /// <summary>Programs that ended while they were held. Windows remembers their level, and takes a new one only through the old session.</summary>
    private readonly Dictionary<string, Item> closed = [];
    private bool holding;

    /// <summary>Which programs to leave alone (exe name).</summary>
    public Func<string, bool> Skips = _ => false;
    /// <summary>Leave the Windows sounds alone. They have no program, so they cannot be captured one by one.</summary>
    public bool SkipSystem;
    /// <summary>For tests: only this process is held.</summary>
    public int OnlyPid;

    public Quiet(EventWaitHandle changed) => this.changed = changed;

    /// <summary>The programs to capture one by one: process ids that are held and playing, without their own children.</summary>
    public List<int> Pids()
    {
        List<int> pids = items.Values.Where(i => i.Down && i.Pid > 0).Select(i => i.Pid).Distinct().OrderBy(p => p).ToList();
        if (pids.Count < 2) return pids;
        Dictionary<int, int> parent = Native.Parents();
        bool Inside(int pid)
        {
            for (int depth = 0; depth < 20 && parent.TryGetValue(pid, out pid) && pid > 0; depth++) if (pids.Contains(pid)) return true;
            return false;
        }
        return pids.Where(p => !Inside(p)).ToList();
    }

    public int ActiveCount { get; private set; }

    public ProgramInfo[] Programs() => items.Values.Where(i => i.Pid > 0).GroupBy(i => i.Exe, StringComparer.OrdinalIgnoreCase)
        .Select(g => new ProgramInfo(g.Key, g.First().Path, g.First().Name, g.Any(i => i.Active), Skips(g.Key), g.Any(i => i.Blocked)))
        .OrderByDescending(p => p.Active).ThenBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();

    /// <summary>Looks for programs that started or ended. Holds the new ones when Hold was called.</summary>
    public void Refresh()
    {
        if (devices.EnumAudioEndpoints(EDataFlow.Render, 1, out IMMDeviceCollection list) < 0) return;
        list.GetCount(out int count);
        var present = new HashSet<string>();
        for (int i = 0; i < count; i++)
        {
            if (list.Item(i, out IMMDevice d) < 0) continue;
            if (d.GetId(out string id) >= 0)
            {
                present.Add(id);
                if (!endpoints.ContainsKey(id))
                {
                    try
                    {
                        IAudioSessionManager2 m = CoreAudio.Activate<IAudioSessionManager2>(d);
                        var w = new Watcher(changed);
                        m.RegisterSessionNotification(w);
                        endpoints[id] = (m, w);
                    }
                    catch (AudioException) { }
                    catch (InvalidCastException) { }
                }
            }
            Marshal.ReleaseComObject(d);
        }
        Marshal.ReleaseComObject(list);
        foreach (string gone in endpoints.Keys.Where(k => !present.Contains(k)).ToArray())
        {
            endpoints[gone].Manager.UnregisterSessionNotification(endpoints[gone].Watch);
            endpoints.Remove(gone);
        }

        var alive = new HashSet<string>();
        foreach ((IAudioSessionManager2 manager, _) in endpoints.Values)
        {
            if (manager.GetSessionEnumerator(out IAudioSessionEnumerator sessions) < 0) continue;
            sessions.GetCount(out int n);
            for (int i = 0; i < n; i++)
            {
                if (sessions.GetSession(i, out IAudioSessionControl2 s) < 0) continue;
                if (s.GetState(out int state) < 0 || state == 2 || s.GetSessionInstanceIdentifier(out string id) < 0)
                {
                    Marshal.ReleaseComObject(s);
                    continue;
                }
                alive.Add(id);
                if (items.TryGetValue(id, out Item? known)) Marshal.ReleaseComObject(s);
                else if (Open(s, out known)) items[id] = known!;
                else continue;
                known!.Active = state == CoreAudio.StateActive;
            }
            Marshal.ReleaseComObject(sessions);
        }
        foreach (string gone in items.Keys.Where(k => !alive.Contains(k)).ToArray())
        {
            if (items[gone].Down) closed[gone.Substring(0, Math.Max(0, gone.LastIndexOf('|')))] = items[gone];       // one for each program and device
            items.Remove(gone);
        }
        ActiveCount = items.Values.Count(i => i.Active && i.Down);
        if (holding) HoldAll();
    }

    private static bool Open(IAudioSessionControl2 s, out Item? item)
    {
        item = null;
        try
        {
            s.GetProcessId(out uint pid);
            if (pid == Me) return false;
            s.GetSessionIdentifier(out string key);
            string path = pid == 0 ? "" : Native.PathOf((int)pid);
            item = new Item
            {
                Control = s, Volume = (IChannelAudioVolume)s, Meter = s as IAudioMeterInformation, Pid = (int)pid, Path = path,
                Exe = System.IO.Path.GetFileName(path), Name = NameOf(path), Key = key.Substring(key.IndexOf('|') + 1),
            };
            float[] now = Read(item.Volume);
            item.Original = now.Any(IsHeld) ? Journal.Original(item.Key, now.Length) : now;
            item.Down = now.Length > 0 && now.All(IsHeld);
            return now.Length > 0;
        }
        catch (InvalidCastException)
        {
            return false;
        }
    }

    private static string NameOf(string path)
    {
        if (path.Length == 0) return "Windows sounds";
        lock (Names)
        {
            if (Names.TryGetValue(path, out string? known)) return known;
            string name = "";
            try
            {
                name = FileVersionInfo.GetVersionInfo(path).FileDescription?.Trim() ?? "";
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            if (name.Length is 0 or > 40) name = System.IO.Path.GetFileNameWithoutExtension(path);
            return Names[path] = name;
        }
    }

    private static bool IsHeld(float v) => Math.Abs(v - Held) < 1e-7f;

    private static float[] Read(IChannelAudioVolume v)
    {
        if (v.GetChannelCount(out uint n) < 0 || n == 0 || n > 64) return [];
        var f = new float[n];
        return v.GetAllVolumes(n, f) < 0 ? [] : f;
    }

    private static void Write(IChannelAudioVolume v, float[] levels) => v.SetAllVolumes((uint)levels.Length, levels, ref context);

    private bool Wanted(Item i) => !i.Blocked && (OnlyPid != 0 ? i.Pid == OnlyPid : i.Pid == 0 ? !SkipSystem : !Skips(i.Exe));

    /// <summary>Turns down every program that UnTune cleans. Call it again at any time: it changes only what is not right yet.</summary>
    public void HoldAll()
    {
        holding = true;
        foreach (Item i in items.Values)
        {
            float[] now = Read(i.Volume);
            if (now.Length == 0) continue;
            bool down = now.All(IsHeld), want = Wanted(i);
            if (want && !down)
            {
                if (!now.Any(IsHeld)) i.Original = now;
                if (i.Original.Any(v => v != 1f)) Journal.Note(i.Key, i.Original);
                Write(i.Volume, Enumerable.Repeat(Held, now.Length).ToArray());
            }
            else if (!want && now.Any(IsHeld)) Write(i.Volume, i.Original);
            i.Down = want;
        }
    }

    /// <summary>The loudest of the held programs, as Windows measures it. Tells "nothing plays" from "Windows does not share it".</summary>
    public float Peak()
    {
        float top = 0;
        foreach (Item i in items.Values)
            if (i.Down && i.Active && i.Meter != null && i.Meter.GetPeakValue(out float p) >= 0) top = Math.Max(top, p);
        return top;
    }

    /// <summary>These programs play, but Windows gives no copy of their sound (protected films): let them be heard as they are.</summary>
    public string[] ReleaseBlocked()
    {
        var names = new List<string>();
        foreach (Item i in items.Values)
        {
            if (!i.Down || !i.Active || i.Meter == null || i.Meter.GetPeakValue(out float p) < 0 || p <= 0) continue;
            i.Blocked = true;
            names.Add(i.Name);
        }
        HoldAll();
        return names.Distinct().ToArray();
    }

    /// <summary>Puts every program back, also those that closed in the meantime. LookBack does the rest.</summary>
    public void Release()
    {
        holding = false;
        foreach (Item i in items.Values)
        {
            float[] now = Read(i.Volume);
            if (now.Length == 0 || now.Any(IsHeld)) Write(i.Volume, i.Original);
            i.Down = false;
        }
        foreach (Item i in closed.Values) Write(i.Volume, i.Original);
        closed.Clear();
        RestoreAll();
    }

    public void Dispose()
    {
        foreach ((IAudioSessionManager2 m, Watcher w) in endpoints.Values) m.UnregisterSessionNotification(w);
        endpoints.Clear();
        items.Clear();
    }

    // ------------------------------------------------------------------ putting everything back
    /// <summary>Works without any memory of what was held: it looks for the unusual number in all programs and in what Windows saved.</summary>
    public static void RestoreAll()
    {
        RestoreOpen();
        RestoreSaved();
    }

    /// <summary>
    /// Windows needs about 5 s to store the level of a program that has closed. One that opens again before that is still turned down,
    /// so this looks again for 8 s. The journal stays until then: if UnTune ends in between, its guard or the next start goes on.
    /// </summary>
    public static bool LookBack(Func<bool> leave)
    {
        RestoreSaved();
        for (int i = 0; i < 20; i++)
        {
            if (leave()) return false;
            RestoreOpen();
            Thread.Sleep(400);
        }
        RestoreSaved();
        return !leave();
    }

    /// <summary>Only the programs that are open now. It runs again and again on threads of its own, so whatever Windows answers must not end UnTune.</summary>
    private static void RestoreOpen()
    {
        try
        {
            CoreAudio.Enumerator().EnumAudioEndpoints(EDataFlow.Render, 1, out IMMDeviceCollection list);
            list.GetCount(out int n);
            for (int d = 0; d < n; d++)
            {
                if (list.Item(d, out IMMDevice device) < 0) continue;
                if (CoreAudio.Activate<IAudioSessionManager2>(device).GetSessionEnumerator(out IAudioSessionEnumerator sessions) < 0) continue;
                sessions.GetCount(out int count);
                for (int i = 0; i < count; i++)
                {
                    if (sessions.GetSession(i, out IAudioSessionControl2 s) < 0 || s is not IChannelAudioVolume v) continue;
                    float[] now = Read(v);
                    if (!now.Any(IsHeld)) continue;
                    s.GetSessionIdentifier(out string id);
                    Write(v, Journal.Original(id.Substring(id.IndexOf('|') + 1), now.Length));
                }
            }
        }
        catch (Exception) { }                                               // no sound system at the moment, or a program that is just closing
    }

    // Windows keeps the levels of closed programs here. Value "4" is the balance: a header of 24 bytes, then one number per speaker.
    private const string Saved = @"Software\Microsoft\Internet Explorer\LowRegistry\Audio\PolicyConfig\PropertyStore";
    private const string Volumes = "{219ED5A0-9CBF-4F3A-B927-37C9E5C5F14F}";

    private static void RestoreSaved()
    {
        using RegistryKey? root = Registry.CurrentUser.OpenSubKey(Saved);
        if (root == null) return;
        foreach (string name in root.GetSubKeyNames())
        {
            try
            {
                using RegistryKey? entry = root.OpenSubKey(name);
                using RegistryKey? levels = entry?.OpenSubKey(Volumes, true);
                if (levels?.GetValue("4") is not byte[] b || b.Length < 28) continue;
                string id = entry!.GetValue("") as string ?? "";
                float[] original = Journal.Original(id.Substring(id.IndexOf('|') + 1), (b.Length - 24) / 4);
                bool found = false;
                for (int i = 24; i + 4 <= b.Length; i += 4)
                {
                    if (!IsHeld(BitConverter.ToSingle(b, i))) continue;
                    BitConverter.GetBytes(original[(i - 24) / 4]).CopyTo(b, i);
                    found = true;
                }
                if (found) levels.SetValue("4", b, RegistryValueKind.Binary);
            }
            catch (Exception) { }                                           // this one is locked or was just removed: go on with the next
        }
    }

    /// <summary>How many programs are turned down: open ones, and closed ones as Windows saved them. When Live is off both must be zero.</summary>
    public static (int Open, int Saved) CountHeld()
    {
        int n = 0, open = 0;
        CoreAudio.Enumerator().EnumAudioEndpoints(EDataFlow.Render, 1, out IMMDeviceCollection list);
        list.GetCount(out int count);
        for (int d = 0; d < count; d++)
        {
            if (list.Item(d, out IMMDevice device) < 0) continue;
            if (CoreAudio.Activate<IAudioSessionManager2>(device).GetSessionEnumerator(out IAudioSessionEnumerator sessions) < 0) continue;
            sessions.GetCount(out int k);
            for (int i = 0; i < k; i++)
                if (sessions.GetSession(i, out IAudioSessionControl2 s) >= 0 && s is IChannelAudioVolume v && Read(v).Any(IsHeld)) open++;
        }
        using RegistryKey? root = Registry.CurrentUser.OpenSubKey(Saved);
        foreach (string name in root?.GetSubKeyNames() ?? [])
        {
            using RegistryKey? levels = root!.OpenSubKey(name + "\\" + Volumes);
            if (levels?.GetValue("4") is not byte[] b) continue;
            for (int i = 24; i + 4 <= b.Length; i += 4)
                if (IsHeld(BitConverter.ToSingle(b, i)))
                {
                    n++;
                    break;
                }
        }
        return (open, n);
    }
}

/// <summary>Written before the first program is turned down and removed when all are back, so a crash can be repaired.</summary>
internal static class Journal
{
    private const string RunOnce = @"Software\Microsoft\Windows\CurrentVersion\RunOnce";
    private static string File => Path.Combine(Engine.Settings.Folder, "held.txt");

    public static bool Open => System.IO.File.Exists(File);

    public static void Begin(string exe)
    {
        Directory.CreateDirectory(Engine.Settings.Folder);
        if (!Open) System.IO.File.WriteAllText(File, "");
        using RegistryKey k = Registry.CurrentUser.CreateSubKey(RunOnce);
        k.SetValue("UnTune", "\"" + exe + "\" --restore");
        Process.Start(new ProcessStartInfo(exe, "--guard " + Process.GetCurrentProcess().Id) { UseShellExecute = false, CreateNoWindow = true })?.Dispose();
    }

    /// <summary>Only for the rare program whose balance was not at its normal place.</summary>
    public static void Note(string key, float[] original)
    {
        string line = key + "\t" + string.Join(" ", original.Select(v => v.ToString("R", System.Globalization.CultureInfo.InvariantCulture)));
        if (Open && !System.IO.File.ReadAllLines(File).Any(l => l.StartsWith(key + "\t", StringComparison.Ordinal))) System.IO.File.AppendAllText(File, line + "\r\n");
    }

    public static float[] Original(string key, int count)
    {
        float[] normal = Enumerable.Repeat(1f, count).ToArray();
        if (!Open) return normal;
        string? line = System.IO.File.ReadAllLines(File).FirstOrDefault(l => l.StartsWith(key + "\t", StringComparison.Ordinal));
        if (line == null) return normal;
        float[] saved = line.Substring(key.Length + 1).Split(' ').Select(v => float.Parse(v, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        return saved.Length == count ? saved : normal;
    }

    public static void Done()
    {
        try
        {
            if (Open) System.IO.File.Delete(File);
            using RegistryKey? k = Registry.CurrentUser.OpenSubKey(RunOnce, true);
            k?.DeleteValue("UnTune", false);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
