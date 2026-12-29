using System;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows;
using UnTune.Audio;

namespace UnTune;

internal static class Program
{
    public const string Mutex = @"Local\UnTune.Running", Show = @"Local\UnTune.Show", Leave = @"Local\UnTune.Quit";
    public static string Exe => Assembly.GetExecutingAssembly().Location;

    [STAThread]
    private static int Main(string[] args)
    {
        if (args.FirstOrDefault() == "--guard" && args.Length > 1) return Guard(int.Parse(args[1]));
        if (args.FirstOrDefault() == "--restore") return Running() ? 0 : Restore();
        if (args.FirstOrDefault() == "--uninstall") return Uninstall.Run();

        using var one = new Mutex(true, Mutex, out bool first);
        using var show = new EventWaitHandle(false, EventResetMode.AutoReset, Show);
        using var leave = new EventWaitHandle(false, EventResetMode.AutoReset, Leave);
        if (!first)
        {
            show.Set();                                                     // it is running already: bring its window to the front
            return 0;
        }

        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/UnTune;component/UI/Theme.xaml") });
        var window = new UI.MainWindow();
        app.DispatcherUnhandledException += (_, e) =>
        {
            window.Fail(e.Exception);
            e.Handled = true;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, _) => { if (Journal.Open) Apart(Quiet.RestoreAll); };
        app.SessionEnding += (_, _) => window.Quit();
        ThreadPool.RegisterWaitForSingleObject(show, (_, _) => window.Dispatcher.BeginInvoke(new Action(window.Appear)), null, -1, false);
        ThreadPool.RegisterWaitForSingleObject(leave, (_, _) => window.Dispatcher.BeginInvoke(new Action(window.Quit)), null, -1, true);
        window.engine.LookBack();                                           // a crash, a power cut, or UnTune was closed a moment ago
        window.Begin(args.Contains("--tray"));
        return app.Run();
    }

    internal static bool Running()
    {
        if (!System.Threading.Mutex.TryOpenExisting(Mutex, out Mutex? m)) return false;
        m.Dispose();
        return true;
    }

    /// <summary>Waits beside UnTune. When UnTune is gone, the guard puts back what is not back yet, unless a new UnTune does it.</summary>
    private static int Guard(int pid)
    {
        try
        {
            using Process p = Process.GetProcessById(pid);
            p.WaitForExit();
        }
        catch (ArgumentException) { }                                       // gone already
        Apart(() => { if (Journal.Open && Quiet.LookBack(() => !Journal.Open || Running())) Journal.Done(); });
        return 0;
    }

    internal static int Restore()
    {
        Apart(Quiet.RestoreAll);
        Journal.Done();
        return 0;
    }

    /// <summary>The sound system wants a thread that is not the window's.</summary>
    private static void Apart(ThreadStart work)
    {
        if (Thread.CurrentThread.GetApartmentState() == ApartmentState.MTA)
        {
            work();
            return;
        }
        var t = new Thread(work);
        t.SetApartmentState(ApartmentState.MTA);
        t.Start();
        t.Join(10_000);
    }
}
