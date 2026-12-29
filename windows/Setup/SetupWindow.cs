using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Shell;
using UnTune.UI;

namespace UnTune.Setup;

/// <summary>The one window of the installer, in the look of UnTune. It is given what to do, so the tests can show it without installing.</summary>
internal sealed class SetupWindow : Window
{
    private readonly StackPanel page = new() { Margin = new Thickness(28, 26, 28, 26) };
    private readonly Mark logo = new() { Width = 60, Height = 60, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(-7, 0, 0, 0) };
    private readonly TextBlock title, detail, word;
    private readonly CheckBox desktop;
    private readonly Well meter;
    private readonly Grid mint = new() { HorizontalAlignment = HorizontalAlignment.Left, Width = 24 };
    private readonly Button go;
    private bool done;

    public SetupWindow(string version, Func<bool, Action<double>, Task> install, Action open)
    {
        (Title, Width, ResizeMode, WindowStartupLocation, UseLayoutRounding) = ("UnTune", 440, ResizeMode.CanMinimize, WindowStartupLocation.CenterScreen, true);
        SetResourceReference(FontFamilyProperty, "Text");
        SetResourceReference(BackgroundProperty, "Ground");
        TextOptions.SetTextRenderingMode(this, TextRenderingMode.Grayscale);
        WindowChrome.SetWindowChrome(this, new WindowChrome { CaptionHeight = 56, ResizeBorderThickness = new Thickness(0), GlassFrameThickness = new Thickness(0, 0, 0, 1), CornerRadius = new CornerRadius(0), UseAeroCaptionButtons = false });

        title = new TextBlock { Style = Of("Title"), Text = "Install UnTune", Margin = new Thickness(0, 14, 0, 0) };
        detail = new TextBlock { Style = Of("Small"), Text = "Version " + version + ". It takes a few seconds and needs no driver, no administrator and no restart.", Margin = new Thickness(0, 6, 0, 0), MinHeight = 40 };
        AutomationProperties.SetLiveSetting(title, AutomationLiveSetting.Polite);
        desktop = new CheckBox { Style = Of("Switch"), Content = "Put a shortcut on the desktop", IsChecked = true };

        // the gold tube that the mint takes over
        var tubes = new Grid { Height = 24, Margin = new Thickness(5) };
        tubes.Children.Add(Tube("TubeGold"));
        var shade = new UI.Drop { Radius = 12, Blur = 6, Down = 0 };
        shade.SetResourceReference(UI.Drop.ShadeProperty, "Drop");
        mint.Children.Add(shade);
        mint.Children.Add(Tube("Tube"));
        tubes.Children.Add(mint);
        meter = new Well { Radius = 17, Child = tubes, VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };
        meter.SetResourceReference(Well.FillProperty, "Sunken");
        meter.SetResourceReference(Well.LowProperty, "WellLow");

        word = new TextBlock { Text = "Install" };
        go = new Button { Style = Of("Main"), Content = word, IsDefault = true, Margin = new Thickness(0, 14, 0, 6) };
        var middle = new Grid { MinHeight = 46, Margin = new Thickness(0, 12, 0, 0) };
        middle.Children.Add(desktop);
        middle.Children.Add(meter);
        foreach (UIElement e in new UIElement[] { logo, title, detail, middle, go }) page.Children.Add(e);

        var all = new Grid();
        var grain = new Rectangle { IsHitTestVisible = false };
        grain.SetResourceReference(Shape.FillProperty, "Grain");
        var keys = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 8, 10, 0) };
        keys.Children.Add(Sign("\uE921", "Minimize", () => WindowState = WindowState.Minimized));
        keys.Children.Add(Sign("\uE8BB", "Close", Close));
        foreach (UIElement e in new UIElement[] { grain, page, keys }) all.Children.Add(e);
        var frame = new Border { BorderThickness = new Thickness(1), Child = all };
        frame.SetResourceReference(Border.BackgroundProperty, "Sky");
        frame.SetResourceReference(Border.BorderBrushProperty, "Line");
        Content = frame;
        Fit();
        SourceInitialized += (_, _) => Round();
        go.Click += async (_, _) =>
        {
            if (done)
            {
                open();
                Close();
                return;
            }
            bool link = desktop.IsChecked == true;
            go.IsEnabled = false;
            Swap(true);
            Motion.Say(title, "Installing UnTune");
            try
            {
                await install(link, part => Dispatcher.BeginInvoke(new Action(() => mint.Go(WidthProperty, null, 24 + part * Math.Max(0, tubes.ActualWidth - 24), 200))));
                done = true;
                Say("UnTune is ready", "You find it in the Start menu. Open it, press Start, and play something.", "Open UnTune");
            }
            catch (Exception e)
            {
                Swap(false);
                Say("UnTune was not installed", e.Message, "Try again");
            }
            go.IsEnabled = true;
        };
    }

    private Style Of(string name) => (Style)Application.Current.FindResource(name);

    private static Border Tube(string colour)
    {
        var b = new Border { CornerRadius = new CornerRadius(12) };
        b.SetResourceReference(Border.BackgroundProperty, colour);
        return b;
    }

    private Button Sign(string sign, string name, Action pressed)
    {
        var b = new Button { Style = Of("Icon"), Content = sign, FontSize = 11 };
        AutomationProperties.SetName(b, name);
        WindowChrome.SetIsHitTestVisibleInChrome(b, true);
        b.Click += (_, _) => pressed();
        return b;
    }

    /// <summary>The meter takes the place of the switch, and back. While it works, the gold piece is still in the logo.</summary>
    private void Swap(bool working)
    {
        logo.Whole = working;
        mint.BeginAnimation(WidthProperty, null);
        (desktop.Visibility, meter.Visibility) = working ? (Visibility.Collapsed, Visibility.Visible) : (Visibility.Visible, Visibility.Collapsed);
        Motion.Enter(working ? meter : desktop, 0, 10, 260);
    }

    private void Say(string head, string text, string key)
    {
        logo.Whole = false;
        Motion.Say(title, head);
        Motion.Say(detail, text);
        Motion.Say(word, key);
        Fit();
    }

    /// <summary>As high as its words need.</summary>
    private void Fit()
    {
        page.Measure(new Size(Width - 2, double.PositiveInfinity));
        Height = Math.Ceiling(page.DesiredSize.Height) + 2;
    }

    private void Round()
    {
        int round = 2;
        DwmSetWindowAttribute(new WindowInteropHelper(this).Handle, 33, ref round, 4);
    }

    [System.Runtime.InteropServices.DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr window, int what, ref int value, int size);
}
