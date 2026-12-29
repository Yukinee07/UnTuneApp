using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using UnTune.Audio;
using UnTune.Engine;
using UnTune.UI;

internal static partial class Program
{
    private const BindingFlags Any = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static;
    private static int good, bad;

    [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr window, int message, IntPtr w, IntPtr l);

    private static void Check(string what, bool ok, string detail = "")
    {
        if (ok) good++;
        else bad++;
        Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}{(detail.Length > 0 ? ": " + detail : "")}");
    }

    private static IEnumerable<T> All<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            DependencyObject c = VisualTreeHelper.GetChild(root, i);
            if (c is T t) yield return t;
            foreach (T deep in All<T>(c)) yield return deep;
        }
    }

    private static T Field<T>(object of, string name) => (T)of.GetType().GetField(name, Any)!.GetValue(of);
    private static string Sound => $"in {w.engine.Stats.InDb:F1} dB, voice {w.engine.Stats.OutDb:F1} dB, delay {w.engine.Stats.DelayMs:F0} ms, gaps {w.engine.Stats.Gaps}";

    /// <summary>The balance of the player, as Windows has it. With a value: sets it.</summary>
    private static string Balance(float[]? to = null)
    {
        CoreAudio.Enumerator().EnumAudioEndpoints(EDataFlow.Render, 1, out IMMDeviceCollection list);
        list.GetCount(out int n);
        for (int d = 0; d < n; d++)
        {
            list.Item(d, out IMMDevice device);
            CoreAudio.Activate<IAudioSessionManager2>(device).GetSessionEnumerator(out IAudioSessionEnumerator all);
            all.GetCount(out int k);
            for (int i = 0; i < k; i++)
            {
                all.GetSession(i, out IAudioSessionControl2 c);
                c.GetProcessId(out uint pid);
                if (pid != player!.Id) continue;
                var f = to ?? new float[2];
                Guid me = Guid.Empty;
                if (to != null) ((IChannelAudioVolume)c).SetAllVolumes(2, f, ref me);
                else ((IChannelAudioVolume)c).GetAllVolumes(2, f);
                return string.Join(" ", f.Select(x => x.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)));
            }
        }
        return "no player";
    }

    private static void Toggle(CheckBox b)
    {
        b.IsChecked = b.IsChecked != true;
        Press(b);
    }

    private static readonly DependencyPropertyKey Over = (DependencyPropertyKey)typeof(UIElement).GetField("IsMouseOverPropertyKey", Any)!.GetValue(null), Dragging = (DependencyPropertyKey)typeof(Thumb).GetField("IsDraggingPropertyKey", Any)!.GetValue(null);
    private static void Pressed(ButtonBase b, bool on) => typeof(ButtonBase).GetMethod("SetIsPressed", Any)!.Invoke(b, [on]);

    /// <summary>The mouse comes, presses, lets go and leaves. Where is the part each time?</summary>
    private static string Touch(Control c, string part, Action<bool> press, Func<Transform, double> read)
    {
        var said = new List<string>();
        void Now()
        {
            Wait(330);
            said.Add(read(((FrameworkElement)c.Template.FindName(part, c)).RenderTransform).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture));
        }
        Now(); c.SetValue(Over, true); Now(); press(true); Now(); press(false); Now(); c.SetValue(Over, false); Now();
        return string.Join(" ", said);
    }

    private static void Mouse(UIElement e, RoutedEvent what) => e.RaiseEvent(new MouseButtonEventArgs(InputManager.Current.PrimaryMouseDevice, 0, MouseButton.Left) { RoutedEvent = what });

    /// <summary>Every control of the running window, with real sound. The switch that starts UnTune with Windows is left out, because it changes this PC.</summary>
    private static void Act()
    {
        w.Begin(false);
        Wait(600);
        Check("opens", w.IsVisible && w.Headline.Text == "Keep the voice, lose the music" && w.ProgramHint.Text.StartsWith("Every program") && w.engine.State == LiveState.Off, w.Footer.Text);
        string way = Touch(w.Power, "Face", on => Pressed(w.Power, on), t => t is TranslateTransform m ? m.Y : 0);
        Check("the key rises, goes down and comes back", way == "0 -2 5 -2 0", way);
        way = Touch(w.SettingsButton, "All", on => Pressed(w.SettingsButton, on), t => t is ScaleTransform m ? m.ScaleX : 1);
        Check("the icon key too", way == "1 1 0.92 1 1", way);
        Play();
        Press(w.Power);
        Check("Start", Until(() => w.engine.State == LiveState.On) && Until(() => w.engine.Stats.Sound && w.Headline.Text == "Removing the music"), w.PowerText.Text + ", " + w.Headline.Text);
        Wait(2500);
        Check("sound goes through", w.engine.Stats.InDb > -60 && w.engine.Stats.OutDb > -80, Sound);
        Check("two keys stand side by side", w.Compare.IsVisible && Math.Abs(w.Compare.ActualWidth - w.Power.ActualWidth) < 1.5, $"{w.Power.ActualWidth:F0} and {w.Compare.ActualWidth:F0}");
        Check("the player is turned down", Quiet.CountHeld().Item1 == 1, Quiet.CountHeld().ToString());

        bool Moves() { Wait(700); return Field<bool>(w.Bars, "moving"); }
        bool seen = Moves();
        var cover = new Window { WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual, Left = w.Left - 20, Top = w.Top - 20, Width = w.Width + 40, Height = w.Height + 40 };
        cover.Show();
        bool behind = Moves();
        cover.Close();
        bool again = Moves();
        w.WindowState = WindowState.Minimized;
        bool small = Moves();
        w.WindowState = WindowState.Normal;
        Check("the picture stops when nobody sees it", seen && !behind && again && !small && Moves(), $"seen {seen}, behind a window {behind}, seen again {again}, minimised {small}");

        Mouse(w.Compare, UIElement.PreviewMouseLeftButtonDownEvent);
        Wait(500);
        Check("hold: original", w.set.Original && w.Headline.Text == "This is the original" && Field<bool>(w.Logo, "whole") && Field<bool>(w.Bars, "held"), Sound);
        Mouse(w.Compare, UIElement.PreviewMouseLeftButtonUpEvent);
        Wait(400);
        Check("let go: voice alone", !w.set.Original && w.Headline.Text == "Removing the music" && !Field<bool>(w.Logo, "whole") && !Field<bool>(w.Bars, "held"), Sound);

        RadioButton[] presets = All<RadioButton>(w.Presets).ToArray();
        foreach (int i in new[] { 0, 2, 1 })
        {
            Press(presets[i]);
            Wait(700);
            (string name, int strength, int gaps, string about) = Settings.Presets[i];
            Check("preset " + name, w.Presets.Chosen == i && w.set.Strength == strength && w.set.Gaps == gaps && w.PresetHint.Text == about && w.engine.State == LiveState.On, Sound);
        }

        bool dark = Palette.Dark;
        Press(w.ThemeButton);
        Check("theme changes under a fading picture", Palette.Dark != dark && w.Before.IsVisible && w.set.Theme == (dark ? "light" : "dark"));
        Wait(700);
        Check("the picture is gone afterwards", !w.Before.IsVisible && w.Before.Source == null);
        Press(w.ThemeButton);
        Wait(500);

        Press(w.SettingsButton);
        Wait(500);
        Check("settings open", w.SettingsPage.IsVisible && !w.Home.IsVisible);
        Slider[] sliders = All<Slider>(w.Sliders).ToArray();
        Thumb ball = All<Thumb>(sliders[0]).First();
        way = Touch(ball, "Knob", on => ball.SetValue(Dragging, on), t => t is ScaleTransform m ? m.ScaleX : 1);
        Check("the ball of a slider grows and shrinks", way == "1 1.08 1.18 1.08 1", way);
        double[] to = [60, 30, 45, -4, 5, 120];
        for (int i = 0; i < 6; i++) sliders[i].Value = to[i];
        Wait(900);
        Settings s = w.set;
        Check("six sliders", (s.Removal, s.Gaps, s.Strength, s.Volume, s.Clarity, s.LowCut) == (60, 30, 45, -4, 5, 120) && w.engine.State == LiveState.On, $"{s.Removal} {s.Gaps} {s.Strength} {s.Volume} {s.Clarity} {s.LowCut}, {Sound}");
        Check("own sound has no preset", w.Presets.Chosen == -1 && w.PresetHint.Text.StartsWith("Your own sound"));
        Press(w.Reset);
        Wait(120);
        double at = sliders[0].Value;
        Wait(600);
        Check("recommended sound, sliders travel", (s.Removal, s.Gaps, s.Strength, s.Volume, s.Clarity, s.LowCut) == (100, 70, 0, 0, 0, 0) && sliders[0].Value == 100 && at is > 60 and < 100, $"first slider on its way at {at:F0}");
        RadioButton[] models = All<RadioButton>(w.ModelChoice).ToArray();
        foreach ((int i, string id, bool light) in new[] { (2, "light", true), (1, "best", false), (0, "auto", false) })
        {
            Press(models[i]);
            Check("model " + id, Until(() => w.engine.State == LiveState.On && w.engine.Stats.Light == light, 4000) && s.Model == id && w.ModelChoice.Chosen == i, w.engine.State + ", light " + w.engine.Stats.Light);
            Wait(900);
        }
        Check("still on after the models", Until(() => w.engine.Stats.Sound), Sound);
        CheckBox[] switches = All<CheckBox>(w.Switches).ToArray();
        Toggle(switches[1]);
        Check("switch: start as soon as it opens", s.StartLive);
        Toggle(switches[1]);
        Check("and off again", !s.StartLive);
        RadioButton[] outputs = All<RadioButton>(w.Outputs).ToArray();
        Check("devices", outputs.Length > 1 && outputs.Count(o => o.IsChecked == true) == 1, string.Join(", ", outputs.Select(o => o.Content + (o.IsChecked == true ? " (chosen)" : ""))));
        w.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(w)!, 0, Key.Escape) { RoutedEvent = Keyboard.KeyDownEvent });
        Wait(500);
        Check("Esc goes back", w.Home.IsVisible && !w.SettingsPage.IsVisible);

        CheckBox? row = All<CheckBox>(w.ProgramList).FirstOrDefault(c => AutomationProperties.GetName(c).EndsWith(" Bench"));
        Check("the player is in the list", row != null, string.Join(", ", All<CheckBox>(w.ProgramList).Select(c => AutomationProperties.GetName(c))));
        if (row != null)
        {
            Toggle(row);
            Wait(700);
            Check("program switched off", s.Skips("Bench.exe") && row.IsChecked == false, s.Skip + ", row says: " + All<TextBlock>(row).Last().Text);
            Toggle(row);
            Wait(700);
            Check("program switched on", !s.Skips("Bench.exe") && row.IsChecked == true, "row says: " + All<TextBlock>(row).Last().Text);
        }

        w.Close();
        Wait(500);
        Check("close keeps it going next to the clock, the picture stops", !w.IsVisible && !Moves() && w.engine.State == LiveState.On, Sound);
        w.Appear();
        Wait(500);
        Check("and it comes back", w.IsVisible && w.Headline.Text == "Removing the music");
        Press(w.Power);
        Check("Stop", Until(() => w.engine.State == LiveState.Off) && Until(() => w.PowerText.Text == "Start") && Quiet.CountHeld() == (0, 0), w.Headline.Text + ", turned down " + Quiet.CountHeld());
        Wait(500);
        Check("the second key is gone", !w.Compare.IsVisible && w.Power.ActualWidth > 300);
        Balance([1f, 0.4f]);
        SendMessage(new WindowInteropHelper(w).Handle, 0x0312, (IntPtr)1, IntPtr.Zero);
        Check("start again with the hotkey", Until(() => w.engine.State == LiveState.On && w.engine.Stats.Sound), Sound);
        Wait(1200);
        Check("no gaps", w.engine.Stats.Gaps == 0, Sound);

        player!.Kill();                                                                    // it closes while it is held, and opens again right after Stop
        Wait(500);
        Press(w.Power);
        Until(() => w.engine.State == LiveState.Off);
        Play();
        Wait(1800);
        Check("a program that closed while held is not quiet later", !player.HasExited && Quiet.CountHeld().Item1 == 0, "turned down " + Quiet.CountHeld());
        Check("and it has its own balance", Balance() == "1 0.4", Balance());
        Balance([1f, 1f]);
        Check("the journal is closed when that is done", Journal.Open && Until(() => !Journal.Open, 12_000));

        Motion.Asked = true;
        w.Page(true);
        Wait(40);
        Check("less motion: the page is there at once", w.SettingsPage.Opacity == 1 && Motion.Place(w.SettingsPage).X == 0 && !w.Home.IsVisible);
        w.Page(false);
        Press(w.ThemeButton);
        Check("less motion: no fade of the theme", !w.Before.IsVisible);
        Wait(40);
        Motion.Asked = null;

        Wait(1200);
        string[] saved = File.ReadAllLines(Path.Combine(a[2], "data", "settings.txt"));
        Check("settings are saved", saved.Contains("Theme=" + s.Theme) && saved.Contains("Gaps=70") && saved.Contains("Model=auto"), string.Join(" ", saved.Where(l => !l.StartsWith("Output") && !l.StartsWith("Learned"))));
        Check("no error in the window", w.NoteBox.ActualHeight < 1, w.Note.Text);
        w.Close();
        Check("close while off quits, everything is put back", Field<bool>(w, "quitting") && Quiet.CountHeld() == (0, 0), "turned down " + Quiet.CountHeld());
        Console.WriteLine($"{good} good, {bad} bad");
    }

    /// <summary>Other scales, sizes, long and foreign names, and what the mouse and the keyboard do to a key.</summary>
    private static void Sizes()
    {
        w.ShowActivated = true;
        w.Activate();
        Wait(2600);
        Save("a_off");
        w.Power.SetValue(Over, true);
        Wait(400);
        Save("b_hover");
        Pressed(w.Power, true);
        Wait(200);
        Save("b_pressed");
        Pressed(w.Power, false);
        w.Power.SetValue(Over, false);
        typeof(KeyboardNavigation).GetProperty("AlwaysShowFocusVisual", Any)!.SetValue(null, true);
        foreach ((string name, IInputElement e) in new (string, IInputElement)[] { ("key", w.Power), ("icon", w.SettingsButton), ("segment", All<RadioButton>(w.Presets).ElementAt(1)) })
        {
            Keyboard.Focus(e);
            Wait(300);
            Save("c_focus_" + name, (Visual)VisualTreeHelper.GetChild(w, 0));
        }
        Keyboard.ClearFocus();

        Play();
        w.engine.Start();
        Until(() => w.engine.State == LiveState.On && w.engine.Stats.Sound);
        Clock();
        MethodInfo row = typeof(MainWindow).GetMethod("Row", Any)!;
        foreach ((string name, string state) in new[] { ("مشغل الفيديو العربي", "Music removed"), ("网易云音乐 播放器", "Left as it is"), ("Pemain Muzik Bahasa Melayu yang mempunyai nama yang sangat panjang", "Protected, plays as it is") })
        {
            var made = ((CheckBox Box, TextBlock State))row.Invoke(w, [new ProgramInfo(name, @"C:\Windows\notepad.exe", name, true, false, false)]);
            (made.Box.IsChecked, made.Box.IsEnabled, made.State.Text) = (state[0] == 'M', state[0] != 'P', state);
            w.ProgramList.Children.Add(made.Box);
        }
        w.Height = 900;
        foreach (double scale in new[] { 1, 1.25, 1.5 })
        {
            Scale(scale);
            Wait(900);
            Save($"d_{100 * scale:F0}");
        }
        (w.Width, w.Height) = (380, 480);
        Wait(500);
        Save("e_small");
        w.Page(true);
        Wait(500);
        Save("e_small_settings");
        w.Page(false);
        (w.Width, w.Height) = (900, 900);
        Wait(900);
        Save("e_large");
        (w.Width, w.Height) = (432, 752);
        var tip = new ToolTip { Content = "Ctrl + Alt + U does the same from anywhere", PlacementTarget = w.Power, IsOpen = true };
        Wait(400);
        Save("f_tip", (Visual)PresentationSource.FromVisual(tip)!.RootVisual);
        tip.IsOpen = false;
        foreach (bool dark in new[] { true, false })
        {
            if (Palette.Dark != dark) Press(w.ThemeButton);
            System.Windows.Forms.ContextMenuStrip menu = Field<System.Windows.Forms.NotifyIcon>(w, "tray").ContextMenuStrip;
            menu.Show(100, 100);
            menu.Items[1].Select();
            Wait(300);
            using var b = new System.Drawing.Bitmap(menu.Width, menu.Height);
            menu.DrawToBitmap(b, new System.Drawing.Rectangle(0, 0, menu.Width, menu.Height));
            b.Save(Path.Combine(a[2], "g_menu_" + (dark ? "dark" : "light") + ".png"));
            menu.Close();
        }
    }
}
