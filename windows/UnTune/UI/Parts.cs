using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace UnTune.UI;

/// <summary>
/// The soft shadows of the look, painted once and then stretched: ends as they are, the middle in between.
/// WPF's own shadow effect would be calculated again each time something near it moves.
/// </summary>
internal static class Shades
{
    private static readonly Dictionary<(int, int, double, double, double, Color, Color, bool, double), BitmapSource> made = [];

    /// <summary>inner: the box is a hole and the light from above does not reach its upper wall. Else the box stands on the ground.</summary>
    public static void Paint(DrawingContext g, Size size, double radius, double blur, double down, Color dark, Color low, bool inner, double scale)
    {
        int w = (int)Math.Round(size.Width * scale), h = (int)Math.Round(size.Height * scale), pad = inner ? 0 : (int)Math.Ceiling(1.5 * blur * scale), end = (int)Math.Ceiling((radius + 1.5 * blur + (inner ? down : 0)) * scale);
        if (w < 2 || h < 2) return;
        int tw = Math.Min(w, 2 * end + 1), th = Math.Min(h, 2 * end + 1);
        var key = (tw, th, radius, blur, down, dark, low, inner, scale);
        if (!made.TryGetValue(key, out BitmapSource? all)) made[key] = all = Make(tw, th, pad, radius * scale, blur * scale, (int)Math.Round(down * scale), dark, low, inner, scale);
        (int From, int Size, double To, double Long)[] Cut(int full, int tile) => tile == full ? [(0, tile + 2 * pad, -pad, full + 2 * pad)] :
            [(0, pad + end, -pad, pad + end), (pad + end, 1, end, full - 2 * end), (pad + end + 1, pad + end, full - end, pad + end)];
        double y0 = inner ? 0 : Math.Round(down * scale);
        foreach (var y in Cut(h, th))
            foreach (var x in Cut(w, tw))
                g.DrawImage(x.Size == all.PixelWidth && y.Size == all.PixelHeight ? all : Part(all, new Int32Rect(x.From, y.From, x.Size, y.Size)), new Rect(x.To / scale, (y.To + y0) / scale, x.Long / scale, y.Long / scale));
    }

    private static readonly Dictionary<(BitmapSource, Int32Rect), BitmapSource> parts = [];
    private static BitmapSource Part(BitmapSource b, Int32Rect r)
    {
        if (parts.TryGetValue((b, r), out BitmapSource? p)) return p;
        p = new CroppedBitmap(b, r);
        p.Freeze();
        return parts[(b, r)] = p;
    }

    private static BitmapSource Make(int w, int h, int pad, double r, double blur, int down, Color dark, Color low, bool inner, double scale)
    {
        int room = pad + (int)Math.Ceiling(1.5 * blur) + down + 2, W = w + 2 * room, H = h + 2 * room;
        var box = new float[W * H];
        for (int y = 0; y < H; y++)
            for (int x = 0; x < W; x++)
            {
                double qx = Math.Abs(x + 0.5 - W / 2.0) - (w / 2.0 - r), qy = Math.Abs(y + 0.5 - H / 2.0) - (h / 2.0 - r);
                double far = Math.Sqrt(Math.Max(qx, 0) * Math.Max(qx, 0) + Math.Max(qy, 0) * Math.Max(qy, 0)) + Math.Min(Math.Max(qx, qy), 0) - r;
                box[y * W + x] = (float)Math.Max(0, Math.Min(1, 0.5 - far));
            }
        float[] soft = Blur(Blur(box, W, H, blur / 2, 1), W, H, blur / 2, W);
        int ow = w + 2 * pad, oh = h + 2 * pad, off = room - pad, line = Math.Max(1, (int)Math.Round(1.5 * scale));
        var px = new byte[4 * ow * oh];
        for (int y = 0; y < oh; y++)
            for (int x = 0; x < ow; x++)
            {
                int i = (y + off) * W + x + off, o = 4 * (y * ow + x);
                double a, b = 0;
                if (inner)
                {
                    a = box[i] * (1 - soft[i - down * W]) * dark.A / 255;
                    b = Math.Max(0, box[i] - box[i + line * W]) * low.A / 255 * (1 - a);
                }
                else a = soft[i] * dark.A / 255.0;
                px[o] = (byte)Math.Round(dark.B * a + low.B * b);
                px[o + 1] = (byte)Math.Round(dark.G * a + low.G * b);
                px[o + 2] = (byte)Math.Round(dark.R * a + low.R * b);
                px[o + 3] = (byte)Math.Round(255 * (a + b));
            }
        BitmapSource s = BitmapSource.Create(ow, oh, 96, 96, PixelFormats.Pbgra32, null, px, 4 * ow);
        s.Freeze();
        return s;
    }

    private static float[] Blur(float[] x, int w, int h, double sigma, int step)
    {
        int n = (int)Math.Ceiling(3 * sigma), length = step == 1 ? w : h;
        float[] k = Enumerable.Range(-n, 2 * n + 1).Select(i => (float)Math.Exp(-i * i / (2 * sigma * sigma))).ToArray(), y = new float[x.Length];
        float sum = k.Sum();
        for (int i = 0; i < x.Length; i++)
        {
            int at = step == 1 ? i % w : i / w;
            float v = 0;
            for (int j = -n; j <= n; j++) if (at + j >= 0 && at + j < length) v += k[j + n] * x[i + j * step];
            y[i] = v / sum;
        }
        return y;
    }

    public static DependencyProperty Dp<TOwner, T>(string name, T value) => DependencyProperty.Register(name, typeof(T), typeof(TOwner), new FrameworkPropertyMetadata(value, FrameworkPropertyMetadataOptions.AffectsRender));
}

/// <summary>The soft shadow of something that stands on the ground.</summary>
internal sealed class Drop : FrameworkElement
{
    public static readonly DependencyProperty RadiusProperty = Shades.Dp<Drop, double>("Radius", 16), BlurProperty = Shades.Dp<Drop, double>("Blur", 18), DownProperty = Shades.Dp<Drop, double>("Down", 12), ShadeProperty = Shades.Dp<Drop, SolidColorBrush?>("Shade", null);
    public double Radius { get => (double)GetValue(RadiusProperty); set => SetValue(RadiusProperty, value); }
    public double Blur { get => (double)GetValue(BlurProperty); set => SetValue(BlurProperty, value); }
    public double Down { get => (double)GetValue(DownProperty); set => SetValue(DownProperty, value); }
    public SolidColorBrush? Shade { get => (SolidColorBrush?)GetValue(ShadeProperty); set => SetValue(ShadeProperty, value); }

    public Drop() => IsHitTestVisible = false;
    protected override void OnDpiChanged(DpiScale was, DpiScale now) => InvalidateVisual();
    protected override void OnRender(DrawingContext g)
    {
        if (Shade != null) Shades.Paint(g, RenderSize, Radius, Blur, Down, Shade.Color, default, false, VisualTreeHelper.GetDpi(this).DpiScaleX);
    }
}

/// <summary>Something sunken: a groove for keys, or the tray in which the pieces of the live picture stand.</summary>
internal sealed class Well : Decorator
{
    public static readonly DependencyProperty RadiusProperty = Shades.Dp<Well, double>("Radius", 16), BlurProperty = Shades.Dp<Well, double>("Blur", 5), DownProperty = Shades.Dp<Well, double>("Down", 3), FillProperty = Shades.Dp<Well, Brush?>("Fill", null),
        GrainProperty = Shades.Dp<Well, Brush?>("Grain", null), TopProperty = Shades.Dp<Well, SolidColorBrush?>("Top", null), LowProperty = Shades.Dp<Well, SolidColorBrush?>("Low", null);
    public double Radius { get => (double)GetValue(RadiusProperty); set => SetValue(RadiusProperty, value); }
    public double Blur { get => (double)GetValue(BlurProperty); set => SetValue(BlurProperty, value); }
    public double Down { get => (double)GetValue(DownProperty); set => SetValue(DownProperty, value); }
    public Brush? Fill { get => (Brush?)GetValue(FillProperty); set => SetValue(FillProperty, value); }
    public Brush? Grain { get => (Brush?)GetValue(GrainProperty); set => SetValue(GrainProperty, value); }
    public SolidColorBrush? Top { get => (SolidColorBrush?)GetValue(TopProperty); set => SetValue(TopProperty, value); }
    public SolidColorBrush? Low { get => (SolidColorBrush?)GetValue(LowProperty); set => SetValue(LowProperty, value); }

    protected override void OnDpiChanged(DpiScale was, DpiScale now) => InvalidateVisual();
    protected override void OnRender(DrawingContext g)
    {
        var all = new Rect(RenderSize);
        g.DrawRoundedRectangle(Fill, null, all, Radius, Radius);
        if (Grain != null) g.DrawRoundedRectangle(Grain, null, all, Radius, Radius);
        if (Top != null) Shades.Paint(g, RenderSize, Radius, Blur, Down, Top.Color, Low?.Color ?? default, true, VisualTreeHelper.GetDpi(this).DpiScaleX);
    }
}

/// <summary>What the templates in Theme.xaml read from a control.</summary>
internal static class Look
{
    /// <summary>1: the key is mint. 0: it is a quiet one. In between while it changes.</summary>
    public static readonly DependencyProperty MintProperty = DependencyProperty.RegisterAttached("Mint", typeof(double), typeof(Look), new PropertyMetadata(1.0));
    public static double GetMint(DependencyObject o) => (double)o.GetValue(MintProperty);
    public static void SetMint(DependencyObject o, double v) => o.SetValue(MintProperty, v);

    /// <summary>How far the sign on an icon button is turned, in degrees.</summary>
    public static readonly DependencyProperty AngleProperty = DependencyProperty.RegisterAttached("Angle", typeof(double), typeof(Look), new PropertyMetadata(0.0));
    public static double GetAngle(DependencyObject o) => (double)o.GetValue(AngleProperty);
    public static void SetAngle(DependencyObject o, double v) => o.SetValue(AngleProperty, v);

    // Where a part of a template should be. It travels there by itself, so the triggers only say the goal.
    // (Animations in the triggers do not work for this: the one of a later trigger stays on top for ever.)
    /// <summary>Height, in px down: below 0 the part is lifted, above 0 it is pressed.</summary>
    public static readonly DependencyProperty DownProperty = Goal("Down", 0, (e, v) => Motion.Place(e).Go(TranslateTransform.YProperty, null, v, v > 0 ? 60 : 130));
    public static double GetDown(DependencyObject o) => (double)o.GetValue(DownProperty);
    public static void SetDown(DependencyObject o, double v) => o.SetValue(DownProperty, v);

    /// <summary>How well it can be seen, 0 to 1.</summary>
    public static readonly DependencyProperty LightProperty = Goal("Light", 1, (e, v) => e.Go(UIElement.OpacityProperty, null, v, 160));
    public static double GetLight(DependencyObject o) => (double)o.GetValue(LightProperty);
    public static void SetLight(DependencyObject o, double v) => o.SetValue(LightProperty, v);

    /// <summary>Size, 1 is as it is.</summary>
    public static readonly DependencyProperty BigProperty = Goal("Big", 1, (e, v) =>
    {
        if (e.RenderTransform is not ScaleTransform t || t.IsFrozen) e.RenderTransform = t = new ScaleTransform();
        t.Go(ScaleTransform.ScaleXProperty, null, v, 200, Motion.Spring);
        t.Go(ScaleTransform.ScaleYProperty, null, v, 200, Motion.Spring);
    });
    public static double GetBig(DependencyObject o) => (double)o.GetValue(BigProperty);
    public static void SetBig(DependencyObject o, double v) => o.SetValue(BigProperty, v);

    private static DependencyProperty Goal(string name, double start, Action<UIElement, double> go) =>
        DependencyProperty.RegisterAttached(name, typeof(double), typeof(Look), new PropertyMetadata(start, (o, e) => go((UIElement)o, (double)e.NewValue)));

    public static void TurnOnHover(UIElement b, double degrees)
    {
        b.MouseEnter += (_, _) => b.Go(AngleProperty, null, degrees, 420, Motion.Spring);
        b.MouseLeave += (_, _) => b.Go(AngleProperty, null, 0, 420, Motion.Spring);
    }
}

/// <summary>The logo without its ground. While the original is heard, the gold piece is back in its place.</summary>
internal sealed class Mark : Viewbox
{
    private readonly RotateTransform turn = new(24, 376, 143);
    private readonly TranslateTransform move = new(6, -14);
    private bool whole;

    public Mark()
    {
        var c = new Canvas { Width = 512, Height = 512 };
        Path Line(string d, double thick, string? colour, byte light = 0)
        {
            var p = new Path { Data = Geometry.Parse(d), StrokeThickness = thick, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round };
            if (colour != null) p.SetResourceReference(Shape.StrokeProperty, colour);
            else p.Stroke = new SolidColorBrush(Color.FromArgb(light, 255, 255, 255));
            return p;
        }
        c.Children.Add(Line("M130,145 V283 A100,100 0 0 0 330,283 V277", 92, "PMint"));
        c.Children.Add(Line("M112,140 V283 A118,118 0 0 0 138,357", 15, null, 128));
        var piece = new Canvas { RenderTransform = new TransformGroup { Children = { turn, move } } };
        piece.Children.Add(Line("M376,125 V161", 92, "PGold"));
        piece.Children.Add(Line("M360,122 V160", 15, null, 140));
        c.Children.Add(piece);
        Child = c;
    }

    public bool Whole
    {
        set
        {
            if (whole == value) return;
            whole = value;
            turn.Go(RotateTransform.AngleProperty, null, value ? 0 : 24, 460, Motion.Spring);
            move.Go(TranslateTransform.XProperty, null, value ? -46 : 6, 460, Motion.Spring);
            move.Go(TranslateTransform.YProperty, null, value ? 62 : -14, 460, Motion.Spring);
        }
    }
}

/// <summary>One of several: a single raised key that slides in a groove to the chosen name.</summary>
internal sealed class Segments : Grid
{
    private readonly System.Windows.Controls.Primitives.UniformGrid names = new() { Rows = 1, Margin = new Thickness(5, 5, 5, 8) };
    private readonly ContentControl key = new() { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(5, 5, 0, 8), Focusable = false, IsHitTestVisible = false, Opacity = 0 };
    private readonly TranslateTransform at = new();
    private readonly string group = Guid.NewGuid().ToString();
    private int chosen = -1;

    public Segments()
    {
        var groove = new Well();
        groove.SetResourceReference(Well.FillProperty, "Sunken");
        groove.SetResourceReference(Well.TopProperty, "WellTop");
        groove.SetResourceReference(Well.LowProperty, "WellLow");
        key.SetResourceReference(StyleProperty, "GrooveKey");
        key.RenderTransform = at;
        Children.Add(groove);
        Children.Add(key);
        Children.Add(names);
        names.SizeChanged += (_, _) =>
        {
            key.Width = names.Children.Count == 0 ? 0 : names.ActualWidth / names.Children.Count;
            Put(false);
        };
    }

    public void Add(string name, string? about, Action pressed)
    {
        var b = new RadioButton { Content = name, GroupName = group, ToolTip = about };
        b.SetResourceReference(StyleProperty, "Segment");
        b.Click += (_, _) => pressed();
        names.Children.Add(b);
    }

    /// <summary>-1: none of them.</summary>
    public int Chosen
    {
        get => chosen;
        set
        {
            foreach ((RadioButton b, int i) in names.Children.OfType<RadioButton>().Select((b, i) => (b, i))) b.IsChecked = i == value;
            if (value == chosen) return;
            bool slides = chosen >= 0 && value >= 0;
            key.Go(OpacityProperty, null, value < 0 ? 0 : 1, 160);
            chosen = value;
            Put(slides);
        }
    }

    private void Put(bool slides)
    {
        if (chosen < 0 || key.Width is 0 or double.NaN) return;
        at.Go(TranslateTransform.XProperty, null, chosen * key.Width, slides && IsVisible ? 380 : 1, Motion.Glide);
    }
}

/// <summary>Two keys side by side. The second one grows out of the first: Share 0 shows only the first, at 1 both are equal.</summary>
internal sealed class Pair : Panel
{
    private const double Gap = 12;
    public static readonly DependencyProperty ShareProperty = DependencyProperty.Register("Share", typeof(double), typeof(Pair), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsMeasure));
    public double Share { get => (double)GetValue(ShareProperty); set => SetValue(ShareProperty, value); }

    private (double First, double Second) Parts(double w)
    {
        double second = Math.Max(0, Share * (w - Gap) / 2);
        return (Math.Max(0, w - second - Share * Gap), second);
    }

    protected override Size MeasureOverride(Size room)
    {
        (double first, double second) = Parts(room.Width);
        InternalChildren[0].Measure(new Size(first, room.Height));
        InternalChildren[1].Measure(new Size(second, room.Height));
        return new Size(room.Width, Math.Max(InternalChildren[0].DesiredSize.Height, InternalChildren[1].DesiredSize.Height));
    }

    protected override Size ArrangeOverride(Size size)
    {
        (double first, double second) = Parts(size.Width);
        InternalChildren[0].Arrange(new Rect(0, 0, first, size.Height));
        InternalChildren[1].Arrange(new Rect(size.Width - second, 0, second, size.Height));
        return size;
    }
}

/// <summary>Something that opens downwards: Share 0 is closed, 1 is open.</summary>
internal sealed class Unfold : Decorator
{
    public static readonly DependencyProperty ShareProperty = DependencyProperty.Register("Share", typeof(double), typeof(Unfold), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsMeasure));
    private bool open;

    public Unfold() => ClipToBounds = true;
    protected override Size MeasureOverride(Size room)
    {
        Child.Measure(new Size(room.Width, double.PositiveInfinity));
        return new Size(Child.DesiredSize.Width, Child.DesiredSize.Height * Math.Max(0, (double)GetValue(ShareProperty)));
    }
    protected override Size ArrangeOverride(Size size)
    {
        Child.Arrange(new Rect(0, 0, size.Width, Child.DesiredSize.Height));
        return size;
    }

    public bool Open
    {
        set
        {
            if (open == value) return;
            open = value;
            Child.Visibility = Visibility.Visible;
            this.Go(ShareProperty, null, value ? 1 : 0, 340, null, () => { if (!open) Child.Visibility = Visibility.Collapsed; });
            if (value) Motion.Enter(Child, 0, -8, 320, Motion.Spring);
            else Child.Go(OpacityProperty, null, 0, 160);
        }
    }
}

/// <summary>The mouse wheel moves the page softly. A touchpad does that by itself.</summary>
internal sealed class Scroll : ScrollViewer
{
    private static readonly DependencyProperty AtProperty = DependencyProperty.Register("At", typeof(double), typeof(Scroll), new PropertyMetadata(0.0, (o, e) => ((Scroll)o).ScrollToVerticalOffset((double)e.NewValue)));
    private double goal;
    private int last;

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        if (e.Handled || Motion.Calm || Math.Abs(e.Delta) < 100 || ScrollableHeight <= 0)
        {
            base.OnMouseWheel(e);
            return;
        }
        e.Handled = true;
        if (unchecked(e.Timestamp - last) > 260) goal = VerticalOffset;
        last = e.Timestamp;
        goal = Math.Max(0, Math.Min(ScrollableHeight, goal - 0.7 * e.Delta));
        this.Go(AtProperty, VerticalOffset, goal, 260);
    }
}
