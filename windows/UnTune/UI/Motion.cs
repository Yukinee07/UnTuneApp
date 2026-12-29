using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace UnTune.UI;

/// <summary>A movement given by the same four numbers as cubic-bezier in the web version. It may overshoot, which WPF's own KeySpline can not.</summary>
internal abstract class Curve : EasingFunctionBase
{
    private readonly double x1, y1, x2, y2;

    protected Curve(double x1, double y1, double x2, double y2)
    {
        (this.x1, this.y1, this.x2, this.y2) = (x1, y1, x2, y2);
        EasingMode = EasingMode.EaseIn;
    }

    private static double At(double a, double b, double t) => ((1 - t) * (1 - t) * 3 * a + (1 - t) * 3 * b * t + t * t) * t;

    protected override double EaseInCore(double x)
    {
        if (Motion.Calm || x >= 1) return 1;                                               // less motion: everything is at its end at once
        double low = 0, high = 1, t = x;
        for (int i = 0; i < 22; i++)
        {
            if (At(x1, x2, t) < x) low = t;
            else high = t;
            t = (low + high) / 2;
        }
        return At(y1, y2, t);
    }

    protected override Freezable CreateInstanceCore() => (Freezable)Activator.CreateInstance(GetType(), true);
}

internal sealed class Ease : Curve { public Ease() : base(0.2, 0.7, 0.2, 1) { } }
internal sealed class Spring : Curve { public Spring() : base(0.3, 1.5, 0.5, 1) { } }
internal sealed class Glide : Curve { public Glide() : base(0.3, 1.32, 0.5, 1) { } }

internal static class Motion
{
    public static readonly Curve Ease = new Ease(), Spring = new Spring(), Glide = new Glide();

    /// <summary>For tests: true or false instead of what Windows says.</summary>
    internal static bool? Asked = null;
    /// <summary>The user asked Windows for less motion.</summary>
    public static bool Calm => Asked ?? !SystemParameters.ClientAreaAnimation;

    public static void Go(this IAnimatable what, DependencyProperty p, double? from, double to, int ms, Curve? how = null, Action? done = null)
    {
        var a = new DoubleAnimation { From = from, To = to, Duration = TimeSpan.FromMilliseconds(Calm ? 1 : ms), EasingFunction = how ?? Ease };
        if (done != null) a.Completed += (_, _) => done();
        what.BeginAnimation(p, a);
    }

    public static TranslateTransform Place(UIElement e)
    {
        if (e.RenderTransform is not TranslateTransform t || t.IsFrozen) e.RenderTransform = t = new TranslateTransform();
        return t;
    }

    /// <summary>Comes in from a side: x and y are where it starts.</summary>
    public static void Enter(UIElement e, double x, double y, int ms, Curve? how = null)
    {
        TranslateTransform t = Place(e);
        if (x != 0) t.Go(TranslateTransform.XProperty, x, 0, ms, how);
        if (y != 0) t.Go(TranslateTransform.YProperty, y, 0, ms, how);
        e.Go(UIElement.OpacityProperty, 0, 1, Math.Min(ms, 260));
    }

    /// <summary>New words come up from below. The text is there at once, only its look moves.</summary>
    public static void Say(TextBlock t, string text)
    {
        if (t.Text == text) return;
        bool first = t.Text.Length == 0;
        t.Text = text;
        if (!first && t.IsVisible) Enter(t, 0, 0.45 * t.FontSize, 260);
    }
}
