// Pictures of the real window, drawn far outside the screen, while a file plays into the silent virtual cable.
//   Shots <Bench.exe> <file.f32> <folder>
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using UnTune.Engine;
using UnTune.UI;

internal static class Program
{
    [STAThread]
    private static void Main(string[] a)
    {
        Environment.SetEnvironmentVariable("UNTUNE_DATA", Path.Combine(a[2], "data"));
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/UnTune;component/UI/Theme.xaml") });
        var w = new MainWindow { ShowActivated = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual, Left = -6000, Top = 0 };
        w.Show();
        w.set.Output = LiveEngine.Outputs().First(o => o.Name.StartsWith("CABLE Input")).Id;
        Wait(400);
        Save(w, a[2], "1_off");
        Process player = Process.Start(new ProcessStartInfo(a[0], $"play \"{a[1]}\"") { UseShellExecute = false, CreateNoWindow = true })!;
        w.engine.OnlyPid = player.Id;
        w.engine.Start();
        Wait(4300);
        w.Tick();
        Save(w, a[2], "2_on");
        Wait(2500);
        Save(w, a[2], "3_on");
        w.ThemeButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        Wait(700);
        Save(w, a[2], "4_light");
        w.Page(true);
        Wait(200);
        Save(w, a[2], "5_settings");
        w.SettingsPage.ScrollToEnd();
        w.ThemeButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        Wait(200);
        Save(w, a[2], "6_settings");
        w.engine.Stop();
        Console.WriteLine("state " + w.engine.State + " " + w.engine.Error + ", turned down " + UnTune.Audio.Quiet.CountHeld());
        if (!player.HasExited) player.Kill();
        w.Quit();
    }

    private static void Wait(int ms)
    {
        var f = new DispatcherFrame();
        var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
        t.Tick += (_, _) => { t.Stop(); f.Continue = false; };
        t.Start();
        Dispatcher.PushFrame(f);
    }

    private static void Save(MainWindow w, string folder, string name)
    {
        var b = new RenderTargetBitmap((int)(w.Frame.ActualWidth * 1.5), (int)(w.Frame.ActualHeight * 1.5), 144, 144, PixelFormats.Pbgra32);
        b.Render(w.Frame);
        var e = new PngBitmapEncoder();
        e.Frames.Add(BitmapFrame.Create(b));
        using FileStream f = File.Create(Path.Combine(folder, name + ".png"));
        e.Save(f);
    }
}
