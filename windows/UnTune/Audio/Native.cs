using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

namespace UnTune.Audio;

internal static class Native
{
    [DllImport("avrt.dll", CharSet = CharSet.Unicode)] private static extern IntPtr AvSetMmThreadCharacteristicsW(string task, ref uint index);
    [DllImport("avrt.dll")] private static extern bool AvRevertMmThreadCharacteristics(IntPtr handle);
    [DllImport("kernel32.dll")] private static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool QueryFullProcessImageNameW(IntPtr process, uint flags, StringBuilder path, ref int size);
    [DllImport("kernel32.dll")] private static extern IntPtr GetCurrentProcess();
    [DllImport("kernel32.dll")] private static extern bool SetProcessInformation(IntPtr process, int kind, ref Throttling info, int size);
    [DllImport("kernel32.dll")] private static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint pid);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool Process32FirstW(IntPtr snapshot, ref ProcessEntry entry);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool Process32NextW(IntPtr snapshot, ref ProcessEntry entry);

    [StructLayout(LayoutKind.Sequential)] private struct Throttling { public uint Version, Control, State; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ProcessEntry
    {
        public uint Size, Usage, Pid;
        public IntPtr Heap;
        public uint Module, Threads, Parent;
        public int Priority;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Exe;
    }

    /// <summary>Windows runs this thread before ordinary work, as it does for every music program.</summary>
    public static IDisposable ProAudio() => new AudioThread();

    private sealed class AudioThread : IDisposable
    {
        private readonly IntPtr handle;
        public AudioThread()
        {
            uint index = 0;
            handle = AvSetMmThreadCharacteristicsW("Pro Audio", ref index);
        }
        public void Dispose()
        {
            if (handle != IntPtr.Zero) AvRevertMmThreadCharacteristics(handle);
        }
    }

    /// <summary>Windows 11 slows down programs whose window is hidden. Not this one, while it is playing.</summary>
    public static void KeepFullSpeed(bool on)
    {
        var t = new Throttling { Version = 1, Control = on ? 5u : 0u, State = 0 };      // execution speed and timer resolution
        SetProcessInformation(GetCurrentProcess(), 4, ref t, Marshal.SizeOf(typeof(Throttling)));
    }

    public static string PathOf(int pid)
    {
        IntPtr p = OpenProcess(0x1000, false, pid);
        if (p == IntPtr.Zero) return "";
        var b = new StringBuilder(1024);
        int n = b.Capacity;
        bool ok = QueryFullProcessImageNameW(p, 0, b, ref n);
        CloseHandle(p);
        return ok ? b.ToString() : "";
    }

    public static Dictionary<int, int> Parents()
    {
        var all = new Dictionary<int, int>();
        IntPtr s = CreateToolhelp32Snapshot(2, 0);
        if (s == new IntPtr(-1)) return all;
        var e = new ProcessEntry { Size = (uint)Marshal.SizeOf(typeof(ProcessEntry)) };
        for (bool more = Process32FirstW(s, ref e); more; more = Process32NextW(s, ref e)) all[(int)e.Pid] = (int)e.Parent;
        CloseHandle(s);
        return all;
    }
}
