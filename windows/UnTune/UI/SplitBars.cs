using System;
using System.Windows;
using System.Windows.Media;
using UnTune.Engine;

namespace UnTune.UI;

/// <summary>
/// The live picture. Every bar is one part of the sound, low notes on the left and high ones on the right.
/// Mint is the voice that stays, gold is the music that was taken out. It is drawn from the numbers of the model itself.
/// </summary>
internal sealed class SplitBars : FrameworkElement
{
    private readonly double[] all = new double[Separator.Bands], voice = new double[Separator.Bands];
    private double top = -30;
    private bool moving;
    private TimeSpan last;

    public Func<LiveStats?> Source = () => null;

    public SplitBars()
    {
        IsVisibleChanged += (_, _) => Watch();
        Unloaded += (_, _) => Watch();
        Height = 168;
        SnapsToDevicePixels = false;
        System.Windows.Automation.AutomationProperties.SetName(this, "Live picture: gold is music that is taken out, mint is voice that stays");
    }

    /// <summary>Draws only while there is something to see.</summary>
    public void Watch()
    {
        bool want = IsVisible && Window.GetWindow(this)?.WindowState != WindowState.Minimized;
        if (want == moving) return;
        moving = want;
        if (want) CompositionTarget.Rendering += Frame;
        else CompositionTarget.Rendering -= Frame;
    }

    private static double Db(float power) => 10 * Math.Log10(power + 1e-9) - 57;            // 0 dB is about the loudest there is

    private void Frame(object? sender, EventArgs e)
    {
        TimeSpan now = ((RenderingEventArgs)e).RenderingTime;
        double dt = Math.Min(0.1, (now - last).TotalSeconds);
        if (dt < 0.015) return;                                                            // at most 60 times per second
        last = now;
        LiveStats? s = Source();
        double loudest = -75, change = 0;
        for (int b = 0; b < all.Length; b++)
            if (s != null) loudest = Math.Max(loudest, Db(s.In[b]) + 0.35 * b);
        top += (Math.Max(-48, loudest) - top) * (loudest > top ? 0.25 : 0.01);              // quiet and loud videos both fill the picture
        for (int b = 0; b < all.Length; b++)
        {
            double a = 0, v = 0;
            if (s != null)
            {
                double tilt = 0.35 * b;                                                    // high notes are weaker by nature
                a = Clamp((Db(s.In[b]) + tilt - top + 42) / 46);
                v = Math.Min(a, Clamp((Db(s.Voice[b]) + tilt - top + 42) / 46));
            }
            change += Move(all, b, a, dt) + Move(voice, b, v, dt);
        }
        if (change > 0.0005) InvalidateVisual();
    }

    private static double Move(double[] x, int i, double to, double dt)
    {
        double from = x[i], speed = to > from ? 26 : 9;
        x[i] += (to - from) * (1 - Math.Exp(-speed * dt));
        return Math.Abs(x[i] - from);
    }

    private static double Clamp(double v) => Math.Max(0, Math.Min(1, v));

    protected override void OnRender(DrawingContext g)
    {
        int n = all.Length;
        double step = ActualWidth / n, w = Math.Max(3, step * 0.56), h = ActualHeight, r = w / 2;
        Brush mint = Palette.Get("Mint"), gold = Palette.Get("Gold"), rest = Palette.Get("Off");
        for (int b = 0; b < n; b++)
        {
            double x = b * step + (step - w) / 2, full = all[b] * (h - w), kept = Math.Min(full, voice[b] * (h - w));
            if (full < 2)
            {
                g.DrawRoundedRectangle(rest, null, new Rect(x, h - w, w, w), r, r);
                continue;
            }
            double keptHeight = kept + w;
            if (full - kept > w * 0.7)
            {
                double gapTop = h - full - w, gapHeight = full - kept - 3;                  // the gold part ends 3 pixels above the mint part
                if (gapHeight > 0) g.DrawRoundedRectangle(gold, null, new Rect(x, gapTop, w, Math.Max(w * 0.6, gapHeight)), r, Math.Min(r, gapHeight / 2));
            }
            else keptHeight = full + w;
            g.DrawRoundedRectangle(kept < 1.5 && full - kept > w * 0.7 ? rest : mint, null, new Rect(x, h - keptHeight, w, keptHeight), r, r);
        }
    }

    public void Redraw() => InvalidateVisual();
}
