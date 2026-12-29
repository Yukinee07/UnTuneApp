// Pictures of the real window and a check of all its controls, far outside the screen, while a file plays into the silent virtual cable.
//   Shots <Bench.exe> <file.f32> <folder>          a picture of every state
//   Shots <Bench.exe> <file.f32> <folder> cpu      what the window costs while it is live
//   Shots <Bench.exe> <file.f32> <folder> act      presses everything and says what happened (on an invisible desktop, because it takes the focus)
//   Shots <Bench.exe> <file.f32> <folder> size     other scales and sizes, and what the mouse and the keyboard do (the same)
//   Shots <Bench.exe> <UnTune-Setup.exe> <folder> setup   the window of the installer, without installing
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using UnTune.Audio;
using UnTune.Engine;
using UnTune.UI;

internal static partial class Program
{
    private static string[] a = [];
    private static MainWindow w = null!;
    private static Process? player;
    private static double zoom = 1.5;

    [STAThread]
    private static void Main(string[] args)
    {
        a = args;
        string mode = a.Length > 3 ? a[3] : "";
        if (mode is "act" or "size") Console.SetOut(new StreamWriter(Path.Combine(a[2], mode + ".txt")) { AutoFlush = true });     // they run where nobody sees a console
        string data = Path.Combine(a[2], "data");
        if (Directory.Exists(data) && File.Exists(Path.Combine(data, "settings.txt"))) File.Delete(Path.Combine(data, "settings.txt"));
        Environment.SetEnvironmentVariable("UNTUNE_DATA", data);
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.DispatcherUnhandledException += (_, e) => { Console.WriteLine("ERROR " + e.Exception); e.Handled = true; };
        app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/UnTune;component/UI/Theme.xaml") });
        w = new MainWindow { ShowActivated = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual, Left = -6000, Top = 0 };
        w.set.Output = LiveEngine.Outputs().First(o => o.Name.StartsWith("CABLE Input")).Id;
        if (mode != "act") w.Show();
        Console.WriteLine($"screen at {100 * VisualTreeHelper.GetDpi(w).DpiScaleX:F0} %, drawn by the graphics card: {RenderCapability.Tier >> 16}, no movement: {!SystemParameters.ClientAreaAnimation}");
        if (mode is "" or "size") Scale(zoom);
        try
        {
            if (mode == "cpu") Measure();
            else if (mode == "act") Act();
            else if (mode == "size") Sizes();
            else if (mode == "setup") Setup();
            else States();
        }
        finally
        {
            w.engine.Stop();
            if (player is { HasExited: false }) player.Kill();
        }
        Console.WriteLine("state " + w.engine.State + " " + w.engine.Error + ", turned down " + Quiet.CountHeld());
        w.Quit();
    }

    private static void Play()
    {
        player = Process.Start(new ProcessStartInfo(a[0], $"play \"{a[1]}\"") { UseShellExecute = false, CreateNoWindow = true })!;
        w.engine.OnlyPid = player.Id;
    }

    private static void Press(ButtonBase b) => b.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
    private static void Clock() => w.Tick();                                              // the window's own clock runs only after Begin

    private static void States()
    {
        Wait(900);
        Save("0_hello1");
        Wait(1300);
        Save("0_hello2");
        Wait(1500);
        Save("1_off");
        Play();
        w.engine.Start();
        Wait(120);
        Save("2_starting");
        Until(() => w.engine.State == LiveState.On);
        Clock();
        Wait(2600);
        Clock();
        Wait(700);
        Save("3_on");
        Wait(900);
        Save("4_on");
        w.set.Original = true;
        Render();
        Wait(700);
        Save("5_original");
        w.set.Original = false;
        Render();
        Wait(60);
        Save("6_let_go");
        Wait(400);
        Press(w.ThemeButton);
        Wait(110);
        Save("7_fade");
        Wait(600);
        Save("8_light");
        w.engine.Stats.Note = "Netflix does not share its sound (protected video), so it plays as it is.";
        Clock();
        Wait(600);
        Save("9_note_light");
        Press(w.ThemeButton);
        Wait(600);
        Save("9_note_dark");
        w.engine.Stats.Note = "";
        Clock();
        player!.Kill();
        Wait(1700);
        Clock();
        Wait(1500);
        Save("10_waiting");
        w.Page(true);
        Wait(90);
        Save("11_slide");
        Wait(700);
        Save("12_settings");
        w.SettingsPage.ScrollToEnd();
        Wait(300);
        Save("13_settings");
        Press(w.ThemeButton);
        Wait(500);
        Save("14_settings_light");
        w.SettingsPage.ScrollToTop();
        Wait(300);
        Save("15_settings_light");
        w.Page(false);
        Wait(600);
        w.engine.Stop();
        Wait(600);
        Save("16_off_light");
    }

    /// <summary>The window of the installer with work that only pretends: nothing is installed.</summary>
    private static void Setup()
    {
        var app = System.Reflection.Assembly.LoadFrom(a[1]);
        Palette.Use(true);
        Application.Current.Resources.MergedDictionaries.Clear();
        Application.Current.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/UnTune-Setup;component/Theme.xaml") });
        int turn = 0;
        async System.Threading.Tasks.Task Work(bool link, Action<double> progress)
        {
            for (int i = 1; i <= 20; i++)
            {
                await System.Threading.Tasks.Task.Delay(50);
                progress(i / 20.0);
            }
            if (turn++ == 0) throw new Exception("There is not enough space on the disk. This is a longer message, so that the window has to grow for it, and it is still to be read in full.");
        }
        bool opened = false;
        var s = (Window)Activator.CreateInstance(app.GetType("UnTune.Setup.SetupWindow"), "4.1.0", (Func<bool, Action<double>, System.Threading.Tasks.Task>)Work, (Action)(() => opened = true));
        (s.ShowActivated, s.ShowInTaskbar, s.WindowStartupLocation, s.Left, s.Top) = (false, false, WindowStartupLocation.Manual, -6000, 0);
        s.Show();
        zoom = 1.5;
        VisualTreeHelper.SetRootDpi(s, new DpiScale(1.5, 1.5));
        Button go = All<Button>(s).First(b => b.IsDefault);
        void Shot(string name)
        {
            foreach (UIElement e in All<UIElement>(s)) e.InvalidateMeasure();
            s.UpdateLayout();
            Save(name, (Visual)s.Content);
        }
        Wait(400);
        Shot("setup_1");
        Press(go);
        Wait(650);
        Shot("setup_2");
        Wait(1200);
        Shot("setup_3");
        Press(go);
        Wait(1800);
        Shot("setup_4");
        Press(go);
        Console.WriteLine($"opens UnTune at the end: {opened}, window closed: {!s.IsVisible}");
    }

    private static void Measure()
    {
        int ui = Cpu.GetCurrentThreadId();
        Wait(5000);
        Part("off", 4000);
        Play();
        w.engine.Start();
        Wait(5000);
        Part("live", 12000);
        w.Hide();
        Wait(300);
        Part("live, hidden", 2000);

        void Part(string name, int ms)
        {
            Dictionary<int, double> before = Cpu.Now();
            var t = Stopwatch.StartNew();
            Wait(ms);
            Cpu.Report(name, before, Cpu.Now(), t.Elapsed.TotalMilliseconds, ui);
        }
    }

    private static void Render() => typeof(MainWindow).GetMethod("Render", BindingFlags.NonPublic | BindingFlags.Instance, null, Type.EmptyTypes, null)!.Invoke(w, null);

    private static bool Until(Func<bool> done, int ms = 6000)
    {
        for (var t = Stopwatch.StartNew(); t.ElapsedMilliseconds < ms; Wait(30)) if (done()) return true;
        return done();
    }

    private static void Wait(int ms)
    {
        var f = new DispatcherFrame();
        var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
        t.Tick += (_, _) => { t.Stop(); f.Continue = false; };
        t.Start();
        Dispatcher.PushFrame(f);
    }

    /// <summary>As on a screen with this scale.</summary>
    private static void Scale(double to)
    {
        VisualTreeHelper.SetRootDpi(w, new DpiScale(zoom = to, to));
        foreach (UIElement e in All<UIElement>(w)) e.InvalidateMeasure();
        w.UpdateLayout();
    }

    private static void Save(string name, Visual? what = null)
    {
        what ??= w.Frame;
        Size size = ((UIElement)what).RenderSize;
        var b = new RenderTargetBitmap((int)Math.Ceiling(size.Width * zoom - 0.01), (int)Math.Ceiling(size.Height * zoom - 0.01), 96 * zoom, 96 * zoom, PixelFormats.Pbgra32);
        b.Render(what);
        var e = new PngBitmapEncoder();
        e.Frames.Add(BitmapFrame.Create(b));
        using FileStream f = File.Create(Path.Combine(a[2], name + ".png"));
        e.Save(f);
    }
}
