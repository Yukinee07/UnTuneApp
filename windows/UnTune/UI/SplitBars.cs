using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using UnTune.Engine;

namespace UnTune.UI;

/// <summary>
/// The live picture. Every piece is one part of the sound, low notes on the left and high ones on the right.
/// Mint is the voice that stays, gold is the music: it is knocked off, jumps with the beat and flies away in small pieces. The numbers come from the model itself.
/// Each piece is painted once and then only copied into one bitmap, so the sound engine keeps its time. It draws only while something moves.
/// The same as shared/untune-bars.js.
/// </summary>
internal sealed unsafe class SplitBars : FrameworkElement
{
    private const int N = Separator.Bands, MostChips = 40, Side = 14;                      // Side: space at both walls of the tray
    private enum Colour { Mint, Gold, Rest }
    private sealed class Sprite { public int Wide, High; public int[] Px = []; }
    private sealed class Chip { public int B; public double X, Y = double.NaN, Vx, Vy, A, Va, S, T, End; }

    private readonly double[] all = new double[N], voice = new double[N], toAll = new double[N], toVoice = new double[N], gap = new double[N], speed = new double[N], poke = new double[N], top = new double[N];
    private readonly List<Chip> chips = [];
    private readonly Random dice = new();
    private readonly DispatcherTimer listen = new() { Interval = TimeSpan.FromMilliseconds(80) };       // sleeps, but hears when the sound begins
    private readonly Dictionary<(Colour, int), Sprite> sprites = [];
    private WriteableBitmap? picture;
    private Sprite? dark;
    private double level = -30, now, last, shown, seen = -1e9, born = -1, hello, wave = -1e9;
    private int greeting, drawnFrom;
    private bool moving, held, greeted, covered;

    public Func<LiveStats?> Source = () => null;

    public SplitBars()
    {
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible && !greeted && !Motion.Calm && Source() == null) greeting = 1;
            greeted |= IsVisible;
            Watch();
        };
        Unloaded += (_, _) => Watch();
        listen.Tick += (_, _) => { if (Loud(Source()) || (!Motion.Calm && Clock - wave > 2600)) Watch(); };
        System.Windows.Automation.AutomationProperties.SetName(this, "Live picture: gold is music that is taken out, mint is voice that stays");
    }

    private static double Clock => 1000.0 * System.Diagnostics.Stopwatch.GetTimestamp() / System.Diagnostics.Stopwatch.Frequency;
    private static double Db(float power) => 10 * Math.Log10(power + 1e-9) - 57;            // 0 dB is about the loudest there is
    private static double Clamp(double v) => Math.Max(0, Math.Min(1, v));
    private bool Seen => IsVisible && !covered && Window.GetWindow(this)?.WindowState != WindowState.Minimized;

    /// <summary>Something may have changed: draws until all is still again, and only while the window can be seen.</summary>
    public void Watch() => Run(Seen);

    private void Run(bool on)
    {
        listen.IsEnabled = !on && Seen && Source() != null;
        if (on == moving) return;
        moving = on;
        if (on) CompositionTarget.Rendering += Frame;
        else CompositionTarget.Rendering -= Frame;
    }

    /// <summary>The window is completely behind another one, so there is nothing to draw for.</summary>
    public bool Covered
    {
        set
        {
            if (covered == value) return;
            covered = value;
            Watch();
        }
    }

    /// <summary>The original is heard: the gold goes back on the mint.</summary>
    public bool Held
    {
        set
        {
            if (held == value) return;
            held = value;
            if (!held) for (int b = 0; b < N; b++) Kick(b, all[b] - voice[b]);
            Watch();
        }
    }

    /// <summary>Light or dark was changed.</summary>
    public void Redraw()
    {
        sprites.Clear();
        dark = null;
        InvalidateVisual();
        Watch();
    }

    /// <summary>Once, when the window opens: a sound with music in it, the music goes, the voice stays, then quiet.</summary>
    private void Greet()
    {
        double t = now - hello;
        if (greeting == 1)
        {
            hello = born = now + 200;                                                      // the window itself needs a moment to come up
            greeting = 2;
        }
        else if (greeting == 2 && t > 360)
        {
            for (int b = 0; b < N; b++)
            {
                double say = Math.Max(0, 0.75 * Math.Exp(-(b - 9) * (b - 9) / 22.0) + 0.5 * Math.Exp(-(b - 19) * (b - 19) / 9.0)), song = 0.42 + 0.3 * Math.Abs(Math.Sin(b * 0.9 + 0.5));
                toVoice[b] = say * 0.9;
                toAll[b] = Math.Min(0.96, Math.Max(song, toVoice[b] + 0.1));
            }
            greeting = 3;
        }
        else if (greeting == 3 && t > 980)
        {
            for (int b = 0; b < N; b++) Kick(b, 0.5 + 0.3 * dice.NextDouble());
            Array.Copy(toVoice, toAll, N);
            greeting = 4;
        }
        else if (greeting == 4 && t > 1880)
        {
            Quiet();
            greeting = 0;
        }
    }

    private void Quiet()
    {
        Array.Clear(toAll, 0, N);
        Array.Clear(toVoice, 0, N);
    }

    private static bool Loud(LiveStats? s)
    {
        if (s != null) foreach (float p in s.In) if (Db(p) > -88) return true;
        return false;
    }

    private void Show(LiveStats s)
    {
        double loudest = -75;
        for (int b = 0; b < N; b++) loudest = Math.Max(loudest, Db(s.In[b]) + 0.35 * b);
        level += (Math.Max(-48, loudest) - level) * (loudest > level ? 0.4 : 0.02);         // quiet and loud videos both fill the picture
        for (int b = 0; b < N; b++)
        {
            double was = toAll[b] - toVoice[b], tilt = 0.35 * b;                           // high notes are weaker by nature
            toAll[b] = Clamp((Db(s.In[b]) + tilt - level + 42) / 46);
            toVoice[b] = Math.Min(toAll[b], Clamp((Db(s.Voice[b]) + tilt - level + 42) / 46));
            double beat = toAll[b] - toVoice[b] - was;
            if (beat > 0.1 && !held) Kick(b, beat);
        }
    }

    /// <summary>A beat of music: its gold piece jumps, and sometimes a chip comes off.</summary>
    private void Kick(int b, double beat)
    {
        if (Motion.Calm) return;
        speed[b] += beat * 9;
        if (chips.Count < MostChips && dice.NextDouble() < beat * 1.6)
            chips.Add(new Chip { B = b, X = (dice.NextDouble() - 0.5) * 0.6, Vx = (dice.NextDouble() - 0.5) * 3.2, Vy = -(4 + dice.NextDouble() * 7), A = dice.NextDouble() * 3, Va = (dice.NextDouble() - 0.5) * 9, S = 0.34 + dice.NextDouble() * 0.3, End = 0.8 + dice.NextDouble() * 0.7 });
    }

    /// <summary>Nothing plays: the pieces rise under the pointer.</summary>
    private void Touch(double? x)
    {
        for (int b = 0; b < N; b++)
        {
            double d = x == null ? 99 : ((b + 0.5) / N - (x.Value - Side) / (ActualWidth - 2 * Side)) * N;
            poke[b] = 0.46 * Math.Exp(-d * d / 7);
        }
        Watch();
    }
    protected override void OnMouseMove(MouseEventArgs e) => Touch(e.GetPosition(this).X);
    protected override void OnMouseLeave(MouseEventArgs e) => Touch(null);

    private void Frame(object? sender, EventArgs e)
    {
        double t = Clock;
        if (t - last < 15) return;                                                         // at most 60 times per second
        if (!Draw(t)) Run(false);
    }

    protected override void OnDpiChanged(DpiScale was, DpiScale now) => InvalidateVisual();

    protected override void OnRender(DrawingContext g)
    {
        double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        int w = (int)Math.Round(ActualWidth * scale), h = (int)Math.Round(ActualHeight * scale);
        if (w < N * 3 || h < 20) return;
        if (picture == null || picture.PixelWidth != w || picture.PixelHeight != h || dark == null)
        {
            picture = new WriteableBitmap(w, h, 96 * scale, 96 * scale, PixelFormats.Pbgra32, null);
            sprites.Clear();
            drawnFrom = 0;
            Draw(Clock);
            Watch();
        }
        g.DrawImage(picture, new Rect(0, 0, w / scale, h / scale));
    }

    /// <summary>One picture. False: nothing moves any more.</summary>
    private bool Draw(double time)
    {
        if (picture == null) return false;
        now = time;
        double dt = Math.Max(0.001, Math.Min(0.05, (now - last) / 1000));
        last = now;
        LiveStats? s = Source();
        if (s != null) greeting = 0;
        if (Loud(s)) seen = now;
        if (greeting > 0) Greet();
        else if (s == null) Quiet();
        else if (now - shown > 38)
        {
            shown = now;
            Show(s);
        }
        bool quiet = now - seen > 700, still = Motion.Calm, busy = !quiet || greeting > 0;
        if (s != null && quiet && !still && now - wave > 2600) wave = now;                 // "I am listening"

        void Move(double[] x, double[] to)
        {
            for (int b = 0; b < N; b++)
            {
                double goal = quiet ? Math.Max(to[b], poke[b]) : to[b], k = still ? 5 : goal > x[b] ? 24 : 8;
                x[b] += (goal - x[b]) * (1 - Math.Exp(-k * dt));
                if (Math.Abs(goal - x[b]) > 0.002) busy = true;
                else x[b] = goal;
            }
        }
        Move(all, toAll);
        Move(voice, toVoice);

        int W = picture.PixelWidth, H = picture.PixelHeight;
        double scale = W / ActualWidth, side = Side * scale, step = (W - 2 * side) / N;
        int w = Math.Max(3, (int)Math.Round(step * 0.66)), half = w >> 1, floor = H - (int)Math.Round(w * 0.55), highest = H;
        double high = (H - w) * 0.8;
        if (dark?.High != w) dark = Shadow(w);
        picture.Lock();
        int* px = (int*)picture.BackBuffer;
        RtlZeroMemory(px + drawnFrom * W, (IntPtr)(4L * W * (H - drawnFrom)));
        for (int b = 0; b < N; b++)
        {
            int x = (int)Math.Round(side + b * step + (step - w) / 2);
            double size = 1, hop = 0;
            if (born >= 0)
            {
                double p = (now - born - b * 14) / 300;
                if (p < 1)
                {
                    busy = true;
                    if (p <= 0) continue;
                    size = 1 - Math.Pow(1 - p, 3) * Math.Cos(p * 5);
                }
            }
            double at = (now - wave - b * 32) / 520;
            if (at > 0 && at < 1) hop = Math.Pow(Math.Sin(at * Math.PI), 2) * w * 1.1;
            if (at < 1) busy = true;
            // the gold rests a little above the mint, jumps when kicked, and lies on it while the original is heard
            double goal = held ? -0.12 : 0.34;
            speed[b] += ((goal - gap[b]) * 210 - speed[b] * 15) * dt;
            gap[b] = Math.Max(-0.12, gap[b] + speed[b] * dt);
            double full = all[b] * high, kept = Math.Min(full, voice[b] * high), music = full - kept;
            if (music > 2 && (Math.Abs(speed[b]) > 0.02 || Math.Abs(goal - gap[b]) > 0.01)) busy = true;
            Put(px, W, H, dark, x - half, floor - half, 0, w, (int)(256 * (1 - hop / w * 0.5)));
            if (size != 1)
            {
                int d = (int)Math.Round(w * Clamp(Math.Max(0.1, size)));
                Piece(px, W, H, Colour.Rest, x, floor - d, w, d);
                top[b] = floor - d;
            }
            else
            {
                int h = (int)Math.Round(w + kept), y = floor - h - (int)Math.Round(hop);
                Piece(px, W, H, kept < w * 0.22 ? Colour.Rest : Colour.Mint, x, y, w, h);
                top[b] = y;
                if (music > w * 0.3)                                                       // what is left of the gold is a small ball, never a flat one
                {
                    int m = (int)Math.Round(Math.Max(w * 0.5, music - w * 0.34));
                    top[b] = Math.Max(0, y - (int)Math.Round(gap[b] * w) - m);
                    Piece(px, W, H, Colour.Gold, x, (int)top[b], w, m);
                }
            }
            highest = Math.Min(highest, (int)top[b]);
        }
        if (born >= 0 && now - born > 800) born = -1;
        for (int i = chips.Count - 1; i >= 0; i--)
        {
            Chip c = chips[i];
            if (double.IsNaN(c.Y)) (c.X, c.Y) = (side + (c.B + 0.5) * step + c.X * w, Math.Max(w, top[c.B]));
            c.T += dt;
            c.X += c.Vx * w * dt;
            c.Y += c.Vy * w * dt;
            c.Vy *= 1 - 0.5 * dt;
            c.A += c.Va * dt;
            double left = 1 - c.T / c.End;
            if (left > 0) highest = Math.Min(highest, Turned(px, W, H, Get(Colour.Gold, w), c.X, c.Y, c.A, c.S * w * Math.Min(1, left * 3), (int)(256 * Math.Min(1, left * 2.2))));
            else chips.RemoveAt(i);
            busy = true;
        }
        int from = Math.Max(0, Math.Min(highest, drawnFrom));
        drawnFrom = Math.Max(0, highest);
        picture.AddDirtyRect(new Int32Rect(0, from, W, H - from));
        picture.Unlock();
        return busy;
    }

    // ------------------------------------------------------------------ pieces
    private Sprite Get(Colour c, int w)
    {
        if (!sprites.TryGetValue((c, w), out Sprite? s)) sprites[(c, w)] = s = Paint(Palette.Of(c == Colour.Mint ? "PMint" : c == Colour.Gold ? "PGold" : "PRest"), w);
        return s;
    }

    private static Color See(byte r, byte g, byte b, double a) => Color.FromArgb((byte)Math.Round(255 * a), r, g, b);

    /// <summary>A glossy piece with round ends, three times as high as wide. Light from the top left.</summary>
    private static Sprite Paint(Color colour, int w)
    {
        var v = new DrawingVisual();
        DrawingContext g = v.RenderOpen();
        double r = w / 2.0, h = 3 * w;
        var box = new Rect(0, 0, w, h);
        Color White(double a) => See(255, 255, 255, a);
        Color Shade(double a) => See(0, 20, 14, a);
        LinearGradientBrush Along(double x, double y, params (double At, Color C)[] stops)
        {
            var over = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(x, y) };
            foreach ((double at, Color c) in stops) over.GradientStops.Add(new GradientStop(c, at));
            return over;
        }
        g.DrawRoundedRectangle(new SolidColorBrush(colour), null, box, r, r);
        g.DrawRoundedRectangle(Along(1, 0, (0, White(0.1)), (0.3, White(0.2)), (0.55, See(0, 0, 0, 0)), (0.88, Shade(0.36)), (1, Shade(0.24))), null, box, r, r);
        g.DrawRoundedRectangle(Along(0, 1, (0, White(0.26)), (0.2, White(0)), (0.82, Shade(0)), (1, Shade(0.4))), null, box, r, r);
        double thin = Math.Max(1, w * 0.13);
        g.DrawRoundedRectangle(new SolidColorBrush(White(0.4)), null, new Rect(w * 0.2, r * 0.9, thin, h - r * 1.9), thin / 2, thin / 2);
        g.DrawEllipse(new RadialGradientBrush(White(0.85), White(0)), null, new Point(w * 0.36, r * 0.62), r * 0.55, r * 0.55);
        g.Close();
        var b = new RenderTargetBitmap(w, 3 * w, 96, 96, PixelFormats.Pbgra32);
        b.Render(v);
        var s = new Sprite { Wide = w, High = 3 * w, Px = new int[3 * w * w] };
        b.CopyPixels(s.Px, 4 * w, 0);
        return s;
    }

    /// <summary>Where a piece touches the ground.</summary>
    private static Sprite Shadow(int w)
    {
        var s = new Sprite { Wide = 2 * w, High = w, Px = new int[2 * w * w] };
        for (int y = 0; y < w; y++)
            for (int x = 0; x < 2 * w; x++)
            {
                double u = (x + 0.5 - w) / w, v = 2 * (y + 0.5) / w - 1, r = Math.Sqrt(u * u + v * v), a = r < 0.5 ? 0.5 - 0.6 * r : Math.Max(0, 0.4 * (1 - r));
                s.Px[y * 2 * w + x] = (int)Math.Round(255 * a) << 24 | (int)Math.Round(24 * a) << 8 | (int)Math.Round(16 * a);
            }
        return s;
    }

    /// <summary>A piece of any height: both ends as they are, the middle stretched. Lower than wide, it is a smaller ball.</summary>
    private void Piece(int* px, int W, int H, Colour c, int x, int y, int w, int h)
    {
        if (h < w)
        {
            h = Math.Max(3, h);
            x += (w - h) >> 1;
            w = h;
        }
        Sprite s = Get(c, w);
        int half = w >> 1;
        Put(px, W, H, s, x, y, 0, half);
        fixed (int* row = &s.Px[w * w])                                                     // the middle is not see-through, so it is simply copied
            for (int k = Math.Max(half, -y); k < h - half && y + k < H; k++)
            {
                int* to = px + (y + k) * W + x;
                for (int i = 0; i < w; i++) to[i] = row[i];
            }
        Put(px, W, H, s, x, y + h - half, 3 * w - half, half);
    }

    /// <summary>Copies some rows of a sprite. part: 256 is all of it.</summary>
    private static void Put(int* px, int W, int H, Sprite s, int x, int y, int row, int rows, int part = 256)
    {
        int x0 = Math.Max(0, -x), x1 = Math.Min(s.Wide, W - x);
        fixed (int* from = s.Px)
            for (int k = Math.Max(0, -y); k < rows && y + k < H; k++)
            {
                int* a = from + (row + k) * s.Wide, b = px + (y + k) * W + x;
                for (int i = x0; i < x1; i++) Over(b + i, (uint)a[i], part);
            }
    }

    /// <summary>A small turned copy, s wide and 2.2 times as high. Returns its highest row.</summary>
    private static int Turned(int* px, int W, int H, Sprite p, double cx, double cy, double angle, double s, int part)
    {
        double sin = Math.Sin(angle), cos = Math.Cos(angle), reach = 1.25 * s + 1, k = p.Wide / Math.Max(0.5, s), l = p.High / Math.Max(1, 2.2 * s);
        int x0 = Math.Max(0, (int)(cx - reach)), x1 = Math.Min(W - 1, (int)(cx + reach)), y0 = Math.Max(0, (int)(cy - reach)), y1 = Math.Min(H - 1, (int)(cy + reach));
        fixed (int* from = p.Px)
            for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                {
                    double dx = x + 0.5 - cx, dy = y + 0.5 - cy, u = (cos * dx + sin * dy) * k + p.Wide / 2.0 - 0.5, v = (cos * dy - sin * dx) * l + p.High / 2.0 - 0.5;
                    if (u <= -1 || v <= -1 || u >= p.Wide || v >= p.High) continue;
                    int iu = (int)Math.Floor(u), iv = (int)Math.Floor(v), fu = (int)(256 * (u - iu)), fv = (int)(256 * (v - iv));
                    uint a = Mix(At(from, p, iu, iv), At(from, p, iu + 1, iv), fu), b = Mix(At(from, p, iu, iv + 1), At(from, p, iu + 1, iv + 1), fu);
                    Over(px + y * W + x, Mix(a, b, fv), part);
                }
        return y0;
    }

    private static uint At(int* from, Sprite p, int u, int v) => u < 0 || v < 0 || u >= p.Wide || v >= p.High ? 0 : (uint)from[v * p.Wide + u];

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static uint Scale(uint c, uint part) => (((c & 0xFF00FF) * part >> 8) & 0xFF00FF) | ((c >> 8 & 0xFF00FF) * part & 0xFF00FF00);
    private static uint Mix(uint a, uint b, int part) => Scale(a, (uint)(256 - part)) + Scale(b, (uint)part);

    /// <summary>One pixel over another, both with their transparency already in the colour.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Over(int* to, uint c, int part)
    {
        if (part < 256) c = Scale(c, (uint)part);
        uint a = c >> 24;
        if (a == 255) *to = (int)c;
        else if (a > 0) *to = (int)(c + Scale((uint)(*to), 256 - a));
    }

    [DllImport("kernel32.dll")] private static extern void RtlZeroMemory(int* at, IntPtr size);
}
