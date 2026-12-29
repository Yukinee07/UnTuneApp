// How much of one core the window needs while it is live. Every thread is counted by the module it was started in,
// so the threads of the window (WPF and the graphics driver) are kept apart from the ones of the sound engine.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;

internal static class Cpu
{
    [DllImport("kernel32.dll")] private static extern IntPtr OpenThread(uint access, bool inherit, int id);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll")] public static extern int GetCurrentThreadId();
    [DllImport("ntdll.dll")] private static extern int NtQueryInformationThread(IntPtr h, int what, out IntPtr value, int size, IntPtr got);

    public static Dictionary<int, double> Now()
    {
        var d = new Dictionary<int, double>();
        using Process p = Process.GetCurrentProcess();
        foreach (ProcessThread t in p.Threads)
            try { d[t.Id] = t.TotalProcessorTime.TotalMilliseconds; } catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        return d;
    }

    /// <summary>Percent of one core for each group of threads between two looks. ui: the thread of the window.</summary>
    public static double Report(string name, Dictionary<int, double> a, Dictionary<int, double> b, double ms, int ui)
    {
        using Process p = Process.GetCurrentProcess();
        ProcessModule[] mods = p.Modules.Cast<ProcessModule>().ToArray();
        string From(int id)
        {
            if (id == ui) return "window thread";
            IntPtr h = OpenThread(0x0040, false, id);
            if (h == IntPtr.Zero) return "gone";
            NtQueryInformationThread(h, 9, out IntPtr at, IntPtr.Size, IntPtr.Zero);
            CloseHandle(h);
            return mods.FirstOrDefault(m => at.ToInt64() >= m.BaseAddress.ToInt64() && at.ToInt64() < m.BaseAddress.ToInt64() + m.ModuleMemorySize)?.ModuleName ?? "?";
        }
        var g = b.Select(t => (From: From(t.Key), Ms: t.Value - (a.TryGetValue(t.Key, out double was) ? was : 0))).GroupBy(t => t.From)
            .Select(x => (x.Key, Part: 100 * x.Sum(t => t.Ms) / ms)).OrderByDescending(x => x.Part).ToArray();
        // the engine runs in managed threads (clr), in the threads of the model (ucrtbase) and in those of the sound system
        double window = g.Where(x => !new[] { "clr.dll", "onnxruntime.dll", "ucrtbase.dll", "AUDIOSES.DLL", "gone" }.Contains(x.Key)).Sum(x => x.Part);
        Console.WriteLine($"{name}: window {window:F1} % of one core   ({string.Join(", ", g.Where(x => x.Part >= 0.05).Select(x => $"{x.Key} {x.Part:F1}"))})");
        return window;
    }
}
