using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using UnTune.UI;

namespace UnTune.Setup;

/// <summary>Installs UnTune for this user. No administrator, no driver, no restart.</summary>
internal static class Program
{
    private static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "UnTune");
    private static string Exe => Path.Combine(Folder, "UnTune.exe");
    private static string Version => Assembly.GetExecutingAssembly().GetName().Version!.ToString(3);

    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Contains("--quiet"))
        {
            try
            {
                Install(args.Contains("--desktop"), _ => { });
                return 0;
            }
            catch (Exception e)
            {
                Console.Error.WriteLine(e.Message);
                return 1;
            }
        }
        var app = new Application();
        app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/UnTune-Setup;component/Theme.xaml") });
        Palette.Use(true);
        return app.Run(Window(app));
    }

    private static Window Window(Application app)
    {
        TextBlock Text(string style, string text, double size, Thickness margin) => new() { Style = (Style)app.FindResource(style), Text = text, FontSize = size, Margin = margin };
        var title = Text("Heading", "Install UnTune", 24, new Thickness(0, 18, 0, 0));
        title.FontFamily = (FontFamily)app.FindResource("Display");
        var detail = Text("Small", "Version " + Version + ". It takes a few seconds and needs no driver, no administrator and no restart.", 14, new Thickness(0, 6, 0, 0));
        detail.MinHeight = 40;
        var desktop = new CheckBox { Style = (Style)app.FindResource("Switch"), Content = "Put a shortcut on the desktop", IsChecked = true, Margin = new Thickness(0, 10, 0, 0) };
        var fill = new Border { Background = Palette.Get("Mint"), CornerRadius = new CornerRadius(3), HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
        var bar = new Border { Height = 6, CornerRadius = new CornerRadius(3), Background = Palette.Get("Off"), Child = fill, Margin = new Thickness(0, 27, 0, 17), Visibility = Visibility.Collapsed };
        var go = new Button { Style = (Style)app.FindResource("Main"), Content = "Install", Margin = new Thickness(0, 14, 0, 0), IsDefault = true };
        var stack = new StackPanel { Margin = new Thickness(32, 30, 32, 30) };
        foreach (UIElement e in new UIElement[] { new Image { Source = new BitmapImage(new Uri("pack://application:,,,/UnTune-Setup;component/icon128.png")), Width = 52, Height = 52, HorizontalAlignment = HorizontalAlignment.Left }, title, detail, desktop, bar, go })
            stack.Children.Add(e);
        var w = new Window
        {
            Title = "UnTune", Width = 440, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.CanMinimize, WindowStartupLocation = WindowStartupLocation.CenterScreen,
            Background = Palette.Get("Sky"), Content = stack, FontFamily = (FontFamily)app.FindResource("Text"), UseLayoutRounding = true,
        };
        bool done = false;
        go.Click += async (_, _) =>
        {
            if (done)
            {
                Process.Start(new ProcessStartInfo(Exe) { UseShellExecute = true, WorkingDirectory = Folder })?.Dispose();
                w.Close();
                return;
            }
            bool link = desktop.IsChecked == true;
            go.IsEnabled = false;
            title.Text = "Installing UnTune";
            desktop.Visibility = Visibility.Collapsed;
            bar.Visibility = Visibility.Visible;
            try
            {
                await Task.Run(() => Install(link, part => w.Dispatcher.BeginInvoke(new Action(() =>
                    fill.BeginAnimation(FrameworkElement.WidthProperty, new DoubleAnimation(part * bar.ActualWidth, TimeSpan.FromMilliseconds(160)))))));
                done = true;
                title.Text = "UnTune is ready";
                detail.Text = "You find it in the Start menu. Open it, press Start, and play something.";
                go.Content = "Open UnTune";
            }
            catch (Exception e)
            {
                title.Text = "UnTune was not installed";
                detail.Text = e.Message;
                desktop.Visibility = Visibility.Visible;
                bar.Visibility = Visibility.Collapsed;
                go.Content = "Try again";
            }
            go.IsEnabled = true;
        };
        return w;
    }

    private static void Install(bool desktop, Action<double> progress)
    {
        if (Environment.OSVersion.Version.Build is > 0 and < 19041) throw new Exception("UnTune needs Windows 10 version 2004 (May 2020) or newer.");
        if (EventWaitHandle.TryOpenExisting(@"Local\UnTune.Quit", out EventWaitHandle? leave))       // an older one is open: let it finish properly
        {
            using (leave) leave.Set();
            for (int i = 0; i < 100 && Mutex.TryOpenExisting(@"Local\UnTune.Running", out Mutex? m); i++)
            {
                m.Dispose();
                Thread.Sleep(100);
            }
            Thread.Sleep(500);                                                                       // its guard closes a moment later
        }
        Directory.CreateDirectory(Folder);
        using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("payload.zip")!)
        using (var zip = new ZipArchive(s))
        {
            long total = zip.Entries.Sum(e => e.Length), written = 0;
            var buffer = new byte[1 << 18];
            foreach (ZipArchiveEntry e in zip.Entries.Where(e => e.Name.Length > 0))
            {
                string to = Path.GetFullPath(Path.Combine(Folder, e.FullName));
                if (!to.StartsWith(Folder + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) throw new Exception("The installer is damaged. Please download it again.");
                Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                using Stream from = e.Open();
                using FileStream file = Create(to);
                for (int n; (n = from.Read(buffer, 0, buffer.Length)) > 0;)
                {
                    file.Write(buffer, 0, n);
                    written += n;
                    progress((double)written / total);
                }
            }
        }
        Link(Environment.SpecialFolder.Programs);
        if (desktop) Link(Environment.SpecialFolder.DesktopDirectory);
        using RegistryKey k = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\UnTune");
        k.SetValue("DisplayName", "UnTune");
        k.SetValue("DisplayVersion", Version);
        k.SetValue("Publisher", "Yusuf Yunus and Suhaib Adnaan");
        k.SetValue("DisplayIcon", Exe);
        k.SetValue("InstallLocation", Folder);
        k.SetValue("UninstallString", "\"" + Exe + "\" --uninstall");
        k.SetValue("EstimatedSize", (int)(new DirectoryInfo(Folder).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length) / 1024), RegistryValueKind.DWord);
        k.SetValue("NoModify", 1, RegistryValueKind.DWord);
        k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
        progress(1);
    }

    private static FileStream Create(string path)
    {
        for (int i = 0; ; i++)
        {
            try
            {
                return File.Create(path);
            }
            catch (IOException) when (i < 20)
            {
                Thread.Sleep(150);                                                                   // still held by the version that is closing
            }
        }
    }

    private static void Link(Environment.SpecialFolder where)
    {
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
        dynamic link = shell.CreateShortcut(Path.Combine(Environment.GetFolderPath(where), "UnTune.lnk"));
        link.TargetPath = Exe;
        link.WorkingDirectory = Folder;
        link.Description = "Removes the music and keeps the voice";
        link.Save();
    }
}
