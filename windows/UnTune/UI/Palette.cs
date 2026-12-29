using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;

namespace UnTune.UI;

/// <summary>
/// The colours of UnTune, the same as in shared/theme.css. One light from the top left: the ground is matte, everything to press or to hear is glossy.
/// Gold is music, mint is voice.
/// </summary>
internal static class Palette
{
    private static readonly Dictionary<string, (string Dark, string Light)> Colours = new()
    {
        ["Ground"] = ("#0B3A2E", "#CFEEDE"), ["Lit"] = ("#11503F", "#E4F8EE"), ["Surface"] = ("#11493A", "#E9F8F1"), ["Sunken"] = ("#072A21", "#B4DDC9"),
        ["SunkenTop"] = ("#06251D", "#A8D2BE"), ["Raised"] = ("#1C6551", "#FFFFFF"), ["Line"] = ("#1F5F4D", "#A5D4BE"), ["Rest"] = ("#2B6B58", "#9CCDB6"),
        ["Ink"] = ("#F1FBF5", "#06281E"), ["Muted"] = ("#B3D6C7", "#2C5647"), ["Mint"] = ("#74F2BB", "#0A7F55"), ["MintText"] = ("#8DF6C8", "#076B47"),
        ["OnMint"] = ("#04251B", "#FFFFFF"), ["Gold"] = ("#FFB733", "#F39A00"), ["OnGold"] = ("#2B1A00", "#2B1A00"), ["NoteBack"] = ("#355A39", "#EAEACD"),
        // the edge under a key, and the pieces of the live picture
        ["Edge"] = ("#2FA679", "#054F33"), ["EdgeQuiet"] = ("#06241C", "#9FCFB8"), ["EdgeGroove"] = ("#06241C", "#86BDA3"),
        ["PMint"] = ("#4FE8A4", "#12B878"), ["PGold"] = ("#FFAB1F", "#FF9D0A"), ["PRest"] = ("#2C7A63", "#96CBB2"), ["Knob"] = ("#F6FFFA", "#FFFFFF"), ["KnobEdge"] = ("#8FC3AD", "#6FAE92"),
        // light and shade, see-through
        ["Shine"] = ("#6BFFFFFF", "#4DFFFFFF"), ["ShineQuiet"] = ("#17FFFFFF", "#FFFFFFFF"), ["Gloss"] = ("#80FFFFFF", "#80FFFFFF"), ["Drop"] = ("#4D00140E", "#33064630"),
        ["WellTop"] = ("#4D000000", "#33064630"), ["WellLow"] = ("#0DFFFFFF", "#BFFFFFFF"), ["GrooveTop"] = ("#42000000", "#42000000"), ["Hover"] = ("#1AF1FBF5", "#1A06281E"),
    };

    public static bool Dark { get; private set; } = true;

    public static void Use(bool dark)
    {
        Dark = dark;
        ResourceDictionary r = Application.Current.Resources;
        foreach (KeyValuePair<string, (string Dark, string Light)> c in Colours) r[c.Key] = Frozen(new SolidColorBrush((Color)ColorConverter.ConvertFromString(dark ? c.Value.Dark : c.Value.Light)));
        // the light falls on the top of every face
        r["MintFace"] = Down((0, Mix("Mint", Colors.White, 0.14)), (0.55, Of("Mint")));
        r["QuietFace"] = Down((0, Mix("Surface", Colors.White, 0.05)), (0.55, Of("Surface")));
        r["RaisedFace"] = Down((0, Mix("Raised", Colors.White, 0.06)), (0.6, Of("Raised")));
        r["Well"] = Down((0, Of("SunkenTop")), (0.6, Of("Sunken")));
        r["Tube"] = Down((0, Mix("PMint", Colors.White, 0.12)), (0.28, Mix("PMint", Colors.White, 0.5)), (0.52, Of("PMint")), (1, Mix("PMint", Colors.Black, 0.22)));
        r["TubeGold"] = Down((0, Mix("PGold", Colors.White, 0.12)), (0.28, Mix("PGold", Colors.White, 0.5)), (0.52, Of("PGold")), (1, Mix("PGold", Colors.Black, 0.22)));
        r["Ball"] = Round(0.36, 0.28, 0.76, (0.12, Colors.White), (0.45, Of("Knob")), (1, Of("KnobEdge")));
        r["MintBall"] = Round(0.34, 0.28, 0.8, (0, Mix("PMint", Colors.White, 0.85)), (0.38, Of("PMint")));
        r["GoldBall"] = Round(0.34, 0.28, 0.8, (0, Mix("PGold", Colors.White, 0.85)), (0.38, Of("PGold")));
        r["Sky"] = Frozen(new RadialGradientBrush { Center = new Point(0.12, -0.12), GradientOrigin = new Point(0.12, -0.12), RadiusX = 1.3, RadiusY = 0.9, GradientStops = Stops((0, Of("Lit")), (0.7, Of("Ground"))) });
    }

    public static Brush Get(string name) => (Brush)Application.Current.Resources[name];
    public static Color Of(string name) => ((SolidColorBrush)Get(name)).Color;

    private static Color Mix(string name, Color with, double part)
    {
        Color c = Of(name);
        byte M(byte a, byte b) => (byte)Math.Round(a + (b - a) * part);
        return Color.FromRgb(M(c.R, with.R), M(c.G, with.G), M(c.B, with.B));
    }

    private static GradientStopCollection Stops(params (double At, Color Colour)[] stops) => new(stops.Select(s => new GradientStop(s.Colour, s.At)));
    private static Brush Down(params (double At, Color Colour)[] stops) => Frozen(new LinearGradientBrush(Stops(stops), 90));
    private static Brush Round(double x, double y, double r, params (double At, Color Colour)[] stops) =>
        Frozen(new RadialGradientBrush(Stops(stops)) { Center = new Point(x, y), GradientOrigin = new Point(x, y), RadiusX = r, RadiusY = r });
    private static Brush Frozen(Brush b)
    {
        b.Freeze();
        return b;
    }
}
