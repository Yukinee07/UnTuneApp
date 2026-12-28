using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using UnTune.Audio;
using UnTune.Engine;
using Forms = System.Windows.Forms;

namespace UnTune.UI;

public partial class MainWindow : Window
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    internal readonly Settings set = Settings.Load();
    internal readonly LiveEngine engine;
    private readonly DispatcherTimer clock = new() { Interval = TimeSpan.FromMilliseconds(300) }, save = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly Forms.NotifyIcon tray = new();
    private readonly System.Drawing.Icon iconOn, iconOff;
    private readonly Forms.ToolStripMenuItem trayPower = new("Start");
    private readonly Dictionary<string, ImageSource?> icons = new(StringComparer.OrdinalIgnoreCase);
    private string shown = "", message = "";
    private bool quitting, filling, toldAboutTray;

    public MainWindow()
    {
        engine = new LiveEngine(set);
        Palette.Use(set.Theme != "light");
        InitializeComponent();
        iconOn = Paint(true);
        iconOff = Paint(false);

        Bars.Source = () => engine.State == LiveState.On ? engine.Stats : null;
        StateChanged += (_, _) => Bars.Watch();
        engine.Changed += () => Dispatcher.BeginInvoke(new Action(() =>
        {
            Render();
            Tick();
        }));
        clock.Tick += (_, _) => Tick();
        save.Tick += (_, _) =>
        {
            save.Stop();
            set.Save();
        };

        Power.Click += (_, _) => Toggle();
        MinButton.Click += (_, _) => WindowState = WindowState.Minimized;
        CloseButton.Click += (_, _) => Close();
        ThemeButton.Click += (_, _) =>
        {
            set.Theme = Palette.Dark ? "light" : "dark";
            Palette.Use(!Palette.Dark);
            ThemeButton.Content = Palette.Dark ? "\uE706" : "\uE708";
            Bars.Redraw();
            Later();
        };
        ThemeButton.Content = Palette.Dark ? "\uE706" : "\uE708";
        SettingsButton.Click += (_, _) => Page(SettingsPage.Visibility != Visibility.Visible);
        Back.Click += (_, _) => Page(false);
        KeyDown += (_, e) => { if (e.Key == Key.Escape && SettingsPage.Visibility == Visibility.Visible) Page(false); };

        // hold to hear the original, with the mouse, a finger or the space bar
        void Original(bool on)
        {
            if (set.Original == on) return;
            set.Original = on;
            Render();
        }
        Compare.PreviewMouseLeftButtonDown += (_, _) => Original(true);
        Compare.PreviewMouseLeftButtonUp += (_, _) => Original(false);
        Compare.LostMouseCapture += (_, _) => Original(false);
        Compare.LostKeyboardFocus += (_, _) => Original(false);
        Compare.PreviewKeyDown += (_, e) => { if (e.Key is Key.Space or Key.Enter) Original(true); };
        Compare.PreviewKeyUp += (_, e) => { if (e.Key is Key.Space or Key.Enter) Original(false); };

        foreach ((string name, int strength, int gaps, string about) in Settings.Presets)
        {
            var b = new RadioButton { Style = (Style)FindResource("Segment"), Content = name, GroupName = "preset", ToolTip = about };
            b.Click += (_, _) =>
            {
                set.Strength = strength;
                set.Gaps = gaps;
                Later();
                Render();
                FillSettings();
            };
            Presets.Children.Add(b);
        }
        FillSettings();
        SetupTray();
        Render();
        Tick();
    }

    // ------------------------------------------------------------------ start and end
    public void Begin(bool hidden)
    {
        var helper = new WindowInteropHelper(this);
        helper.EnsureHandle();
        HwndSource.FromHwnd(helper.Handle)!.AddHook(Messages);
        RegisterHotKey(helper.Handle, 1, 0x0003 | 0x4000, 0x55);                          // Ctrl + Alt + U
        int round = 2;
        DwmSetWindowAttribute(helper.Handle, 33, ref round, 4);
        SystemEvents.PowerModeChanged += (_, e) => { if (e.Mode == PowerModes.Resume) engine.Rebuild(); };
        if (!hidden) Show();
        Tick();
        clock.Start();
        if (set.StartLive) engine.Start();
    }

    public void Appear()
    {
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        Topmost = true;
        Topmost = false;
    }

    public void Quit()
    {
        if (quitting) return;
        quitting = true;
        tray.Visible = false;
        engine.Dispose();
        set.Save();
        Application.Current.Shutdown();
    }

    public void Fail(Exception e)
    {
        message = "Something went wrong in the window: " + e.Message;
        try
        {
            File.AppendAllText(Path.Combine(Settings.Folder, "errors.txt"), DateTime.Now.ToString("s") + " " + e + Environment.NewLine);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        base.OnClosing(e);
        if (quitting) return;
        e.Cancel = true;
        if (set.CloseToTray && (engine.State is LiveState.On or LiveState.Starting))
        {
            Hide();
            if (!toldAboutTray && !set.SeenWelcome) tray.ShowBalloonTip(4000, "UnTune is still on", "It stays here, next to the clock. Right-click it to stop or quit.", Forms.ToolTipIcon.None);
            toldAboutTray = set.SeenWelcome = true;
            Later();
        }
        else Quit();
    }

    private IntPtr Messages(IntPtr window, int message, IntPtr w, IntPtr l, ref bool handled)
    {
        if (message == 0x0312) Toggle();                                                  // the hotkey
        if (message == 0x0011) engine.Stop();                                             // Windows is about to sign out: put everything back
        return IntPtr.Zero;
    }

    private void Toggle()
    {
        if (engine.State is LiveState.On or LiveState.Starting) System.Threading.Tasks.Task.Run(engine.Stop);
        else engine.Start();
        Render();
    }

    private void Later()
    {
        save.Stop();
        save.Start();
    }

    // ------------------------------------------------------------------ what the window says
    private void Render()
    {
        bool on = engine.State is LiveState.On or LiveState.Starting;
        Power.Content = on ? "Stop" : "Start";
        Power.Style = (Style)FindResource(on ? "Outline" : "Main");
        Compare.Visibility = engine.State == LiveState.On ? Visibility.Visible : Visibility.Collapsed;
        trayPower.Text = on ? "Stop" : "Start";
        tray.Icon = on ? iconOn : iconOff;
        tray.Text = on ? "UnTune is on" : "UnTune is off";
        foreach ((RadioButton b, int i) in Presets.Children.OfType<RadioButton>().Select((b, i) => (b, i)))
            b.IsChecked = Settings.Presets[i].Strength == set.Strength && Settings.Presets[i].Gaps == set.Gaps;
        PresetHint.Text = Settings.Presets.Where(p => p.Strength == set.Strength && p.Gaps == set.Gaps).Select(p => p.About).FirstOrDefault() ?? "Your own sound, from Settings.";
        Words();
    }

    private void Words()
    {
        LiveStats s = engine.Stats;
        (string head, string detail) = engine.State switch
        {
            LiveState.Starting => ("Getting ready", "This takes about a second."),
            LiveState.Error => ("UnTune could not go on", engine.Error),
            LiveState.On when set.Original => ("This is the original", "Let go to hear the voice alone."),
            LiveState.On when s.Sound => ("Removing the music", "You hear the voices. The volume keys and the volume mixer work as usual."),
            LiveState.On => ("Ready when you are", "Play a video, a stream or a game. UnTune hears it by itself."),
            _ => ("Keep the voice, lose the music", "Press Start, then play anything on this PC. It works on this computer only. Nothing is uploaded."),
        };
        if (Headline.Text != head) Headline.Text = head;
        if (Detail.Text != detail) Detail.Text = detail;
        string note = message.Length > 0 ? message : engine.State == LiveState.On ? s.Note : "";
        Note.Text = note;
        NoteBox.Visibility = note.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        string model = s.Light ? "Light V19" : "V19", gaps = s.Gaps == 0 ? "no gaps" : s.Gaps == 1 ? "1 gap" : s.Gaps + " gaps";
        Footer.Text = engine.State != LiveState.On ? "Version " + Version + ", V19 model" :
            string.IsNullOrEmpty(s.Device) ? model + ", waiting for sound" : $"Delay {s.DelayMs:F0} ms, {gaps}, {model}, {s.Device}";
    }

    private static string Version => Assembly.GetExecutingAssembly().GetName().Version!.ToString(3);

    internal void Tick()
    {
        if (!IsVisible) return;
        Words();
        ProgramInfo[] list = engine.Programs.Where(p => p.Active || p.Skipped).ToArray();
        string now = engine.State + "\n" + string.Join("\n", list.Select(p => p.Exe + p.Active + p.Skipped + p.Blocked));
        if (now == shown) return;
        shown = now;
        ProgramList.Children.Clear();
        foreach (ProgramInfo p in list) ProgramList.Children.Add(Row(p));
        ProgramHint.Text = engine.State != LiveState.On ? "Every program is cleaned. When UnTune is on you can leave out the ones you choose, such as a call." :
            list.Length == 0 ? "Programs appear here when they play something." : "Switch a program off to hear it as it is.";
    }

    private UIElement Row(ProgramInfo p)
    {
        var line = new DockPanel();
        line.Children.Add(new Image { Source = IconOf(p.Path), Width = 22, Height = 22, Margin = new Thickness(0, 0, 12, 0) });
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        words.Children.Add(new TextBlock { Style = (Style)FindResource("Base"), Text = p.Name, TextWrapping = TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis });
        words.Children.Add(new TextBlock { Style = (Style)FindResource("Small"), FontSize = 12, LineHeight = 16, Text = p.Blocked ? "Protected, plays as it is" : p.Skipped ? "Left as it is" : "Music removed" });
        line.Children.Add(words);
        var box = new CheckBox { Style = (Style)FindResource("Switch"), Content = line, IsChecked = !p.Skipped, IsEnabled = !p.Blocked, MinHeight = 46 };
        AutomationProperties.SetName(box, "Remove the music of " + p.Name);
        box.Click += (_, _) =>
        {
            set.SetSkip(p.Exe, box.IsChecked != true);
            Later();
            engine.Refresh();
        };
        return box;
    }

    private ImageSource? IconOf(string path)
    {
        if (icons.TryGetValue(path, out ImageSource? known)) return known;
        try
        {
            using System.Drawing.Icon? i = System.Drawing.Icon.ExtractAssociatedIcon(path);
            if (i != null)
            {
                BitmapSource b = Imaging.CreateBitmapSourceFromHIcon(i.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                b.Freeze();
                return icons[path] = b;
            }
        }
        catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException or COMException) { }
        return icons[path] = null;
    }

    // ------------------------------------------------------------------ settings
    internal void Page(bool settings)
    {
        if (settings) FillSettings();
        SettingsPage.Visibility = settings ? Visibility.Visible : Visibility.Collapsed;
        Home.Visibility = settings ? Visibility.Collapsed : Visibility.Visible;
        if (settings) Back.Focus();
        else SettingsButton.Focus();
    }

    private void FillSettings()
    {
        if (filling) return;
        filling = true;
        Sliders.Children.Clear();
        Slide("Music removal", "100% is the voice alone. Lower it to let some of the music back in.", 0, 100, 5, set.Removal, v => set.Removal = v, v => v + "%");
        Slide("Cleaner pauses", "Turns the last bit of music down while nobody speaks.", 0, 100, 5, set.Gaps, v => set.Gaps = v, v => v == 0 ? "Off" : v + "%");
        Slide("Extra removal", "Takes out more, but the voice gets thinner.", 0, 100, 5, set.Strength, v => set.Strength = v, v => v == 0 ? "Off" : v + "%");
        Slide("Voice volume", "", -12, 12, 1, set.Volume, v => set.Volume = v, v => (v > 0 ? "+" : "") + v + " dB");
        Slide("Voice clarity", "Lifts the part of the voice that makes words easy to follow.", 0, 8, 1, set.Clarity, v => set.Clarity = v, v => v == 0 ? "Off" : "+" + v + " dB");
        Slide("Bass cut", "Removes low rumble and leftover bass.", 0, 200, 10, set.LowCut, v => set.LowCut = v, v => v < 30 ? "Off" : "below " + v + " Hz");

        Outputs.Children.Clear();
        List<(string Id, string Name)> found = [];
        var t = new System.Threading.Thread(() => { try { found = LiveEngine.Outputs(); } catch (AudioException) { } });
        t.SetApartmentState(System.Threading.ApartmentState.MTA);
        t.Start();
        t.Join(2000);
        foreach ((string id, string name) in found.Where(o => !LiveEngine.IsCable(o.Name) || o.Id == set.Output).Prepend(("", "The device Windows uses")))
        {
            var b = new RadioButton { Style = (Style)FindResource("Choice"), Content = name, GroupName = "output", IsChecked = set.Output == id };
            b.Click += (_, _) =>
            {
                set.Output = id;
                Later();
                engine.Refresh();
            };
            Outputs.Children.Add(b);
        }

        ModelChoice.Children.Clear();
        foreach ((string id, string name) in new[] { ("auto", "Automatic"), ("best", "V19"), ("light", "Light V19") })
        {
            var b = new RadioButton { Style = (Style)FindResource("Segment"), Content = name, GroupName = "model", IsChecked = set.Model == id };
            b.Click += (_, _) =>
            {
                set.Model = id;
                Later();
                engine.Refresh();
            };
            ModelChoice.Children.Add(b);
        }

        Switches.Children.Clear();
        Switch("Open UnTune when Windows starts", set.StartWithWindows, on =>
        {
            set.StartWithWindows = on;
            using RegistryKey k = Registry.CurrentUser.CreateSubKey(RunKey);
            if (on) k.SetValue("UnTune", "\"" + Program.Exe + "\" --tray");
            else k.DeleteValue("UnTune", false);
        });
        Switch("Start removing music as soon as it opens", set.StartLive, on => set.StartLive = on);
        Switch("Keep going when the window is closed", set.CloseToTray, on => set.CloseToTray = on);
        About.Text = $"UnTune {Version}. Made by Yusuf Yunus and Suhaib Adnaan at IIUM. The model, V19, runs on this PC, so your sound never leaves it.";
        filling = false;
    }

    private void Slide(string name, string about, int from, int to, int step, int value, Action<int> put, Func<int, string> say)
    {
        var head = new Grid { Margin = new Thickness(0, 14, 0, 0) };
        head.Children.Add(new TextBlock { Style = (Style)FindResource("Heading"), FontSize = 14, Text = name });
        var number = new TextBlock { Style = (Style)FindResource("Value"), Text = say(value) };
        head.Children.Add(number);
        var s = new Slider { Minimum = from, Maximum = to, TickFrequency = step, SmallChange = step, LargeChange = step * 2, Value = value };
        AutomationProperties.SetName(s, name);
        s.ValueChanged += (_, e) =>
        {
            int v = (int)Math.Round(e.NewValue);
            put(v);
            number.Text = say(v);
            Later();
            Render();
        };
        Sliders.Children.Add(head);
        Sliders.Children.Add(s);
        if (about.Length > 0) Sliders.Children.Add(new TextBlock { Style = (Style)FindResource("Small"), Text = about });
    }

    private void Switch(string name, bool on, Action<bool> put)
    {
        var b = new CheckBox { Style = (Style)FindResource("Switch"), Content = name, IsChecked = on };
        b.Click += (_, _) =>
        {
            put(b.IsChecked == true);
            Later();
        };
        Switches.Children.Add(b);
    }

    private void Reset_Click(object sender, RoutedEventArgs e)
    {
        var fresh = new Settings();
        (set.Removal, set.Gaps, set.Strength, set.Volume, set.Clarity, set.LowCut) = (fresh.Removal, fresh.Gaps, fresh.Strength, fresh.Volume, fresh.Clarity, fresh.LowCut);
        Later();
        FillSettings();
        Render();
    }

    // ------------------------------------------------------------------ next to the clock
    private void SetupTray()
    {
        var menu = new Forms.ContextMenuStrip();
        trayPower.Click += (_, _) => Toggle();
        menu.Items.Add(trayPower);
        menu.Items.Add("Open UnTune", null, (_, _) => Appear());
        menu.Items.Add("Quit", null, (_, _) => Quit());
        tray.ContextMenuStrip = menu;
        tray.MouseClick += (_, e) => { if (e.Button == Forms.MouseButtons.Left) Appear(); };
        tray.Icon = iconOff;
        tray.Text = "UnTune is off";
        tray.Visible = true;
    }

    /// <summary>The tray picture: the mark of the logo, in colour while UnTune is on and grey while it is off.</summary>
    private static System.Drawing.Icon Paint(bool on)
    {
        using var b = new System.Drawing.Bitmap(32, 32);
        using (System.Drawing.Graphics g = System.Drawing.Graphics.FromImage(b))
        {
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            var grey = System.Drawing.Color.FromArgb(150, 160, 156);
            using var u = new System.Drawing.Pen(on ? System.Drawing.Color.FromArgb(94, 234, 176) : grey, 7.4f)
            { StartCap = System.Drawing.Drawing2D.LineCap.Round, EndCap = System.Drawing.Drawing2D.LineCap.Round };
            using var piece = new System.Drawing.Pen(on ? System.Drawing.Color.FromArgb(255, 176, 46) : grey, 7.4f)
            { StartCap = System.Drawing.Drawing2D.LineCap.Round, EndCap = System.Drawing.Drawing2D.LineCap.Round };
            using var path = new System.Drawing.Drawing2D.GraphicsPath();
            path.AddLine(4.6f, 8.2f, 4.6f, 19.2f); path.AddArc(4.6f, 11f, 16.4f, 16.4f, 180, -180); path.AddLine(21f, 19.2f, 21f, 18.6f);
            g.DrawPath(u, path); g.DrawLine(piece, 24.4f, 8.4f, 25.8f, 5.2f);
        }
        IntPtr h = b.GetHicon();
        var icon = (System.Drawing.Icon)System.Drawing.Icon.FromHandle(h).Clone();
        DestroyIcon(h);
        return icon;
    }

    [DllImport("user32.dll")] private static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] private static extern bool DestroyIcon(IntPtr icon);
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr window, int what, ref int value, int size);
}
