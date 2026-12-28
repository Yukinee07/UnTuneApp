using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Windows;
using Microsoft.Win32;

namespace UnTune;

/// <summary>Started by "Installed apps" in Windows. Removes everything the installer made, and nothing else.</summary>
internal static class Uninstall
{
    public const string Entry = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\UnTune";

    public static int Run()
    {
        bool ask = Environment.GetEnvironmentVariable("UNTUNE_QUIET") == null;
        if (ask && MessageBox.Show("Remove UnTune from this PC?", "UnTune", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return 1;
        CloseRunning();
        Program.Restore();
        foreach (Environment.SpecialFolder f in new[] { Environment.SpecialFolder.Programs, Environment.SpecialFolder.DesktopDirectory })
        {
            string link = Path.Combine(Environment.GetFolderPath(f), "UnTune.lnk");
            if (File.Exists(link)) File.Delete(link);
        }
        using (RegistryKey? run = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true)) run?.DeleteValue("UnTune", false);
        using RegistryKey? entry = Registry.CurrentUser.OpenSubKey(Entry);
        string? installed = entry?.GetValue("InstallLocation") as string;
        Registry.CurrentUser.DeleteSubKeyTree(Entry, false);
        foreach (string mine in new[] { "settings.txt", "held.txt", "errors.txt" })
        {
            string p = Path.Combine(Engine.Settings.Folder, mine);
            if (File.Exists(p)) File.Delete(p);
        }
        try
        {
            Directory.Delete(Engine.Settings.Folder);                       // only when it is empty
        }
        catch (IOException) { }
        // the program cannot delete itself while it runs, so a small command does it a moment later, and only in the folder the installer made
        string here = Path.GetDirectoryName(Program.Exe)!;
        if (installed != null && string.Equals(Path.GetFullPath(installed), Path.GetFullPath(here), StringComparison.OrdinalIgnoreCase))
            Process.Start(new ProcessStartInfo("cmd.exe", "/c ping -n 3 127.0.0.1 >nul & rmdir /s /q \"" + here + "\"")
            { CreateNoWindow = true, UseShellExecute = false, WorkingDirectory = Path.GetTempPath() })?.Dispose();
        if (ask) MessageBox.Show("UnTune was removed. The sound of your programs is back to normal.", "UnTune");
        return 0;
    }

    /// <summary>Asks a running UnTune to stop and waits until the sound of all programs is back.</summary>
    public static bool CloseRunning()
    {
        if (!EventWaitHandle.TryOpenExisting(Program.Leave, out EventWaitHandle? leave)) return true;
        using (leave) leave.Set();
        for (int i = 0; i < 100 && Program.Running(); i++) Thread.Sleep(100);
        return !Program.Running();
    }
}
