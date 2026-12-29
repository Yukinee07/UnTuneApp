using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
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
        return app.Run(new SetupWindow(Version, (link, progress) => Task.Run(() => Install(link, progress)),
            () => Process.Start(new ProcessStartInfo(Exe) { UseShellExecute = true, WorkingDirectory = Folder })?.Dispose()));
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
