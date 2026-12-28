using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;

namespace UnTune.UI;

/// <summary>The colours of UnTune: gold is music, mint is voice.</summary>
internal static class Palette
{
    private static readonly Dictionary<string, (string Dark, string Light)> Colours = new()
    {
        ["Ground"] = ("#0B1110", "#F3F7F5"), ["GroundTop"] = ("#10201B", "#E4F3EC"), ["Surface"] = ("#121A18", "#FFFFFF"), ["Sunken"] = ("#0D1513", "#E8EFEB"),
        ["Raised"] = ("#22302B", "#FFFFFF"), ["Line"] = ("#20302A", "#D8E3DD"), ["Off"] = ("#2C3B36", "#C9D6CF"), ["Knob"] = ("#F2F8F5", "#FFFFFF"),
        ["Ink"] = ("#EAF4EF", "#10201A"), ["Muted"] = ("#93A9A0", "#54685F"), ["Mint"] = ("#5EEAB0", "#17B47E"), ["MintText"] = ("#5EEAB0", "#0A7A53"),
        ["OnMint"] = ("#06231A", "#03170F"), ["Gold"] = ("#FFBE54", "#E8A01C"), ["Alert"] = ("#2C2413", "#FFF4DC"), ["AlertLine"] = ("#5A4718", "#EBCB84"),
    };

    public static bool Dark { get; private set; } = true;

    public static void Use(bool dark)
    {
        Dark = dark;
        ResourceDictionary r = Application.Current.Resources;
        foreach (KeyValuePair<string, (string Dark, string Light)> c in Colours)
        {
            var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(dark ? c.Value.Dark : c.Value.Light));
            b.Freeze();
            r[c.Key] = b;
        }
        var sky = new LinearGradientBrush(((SolidColorBrush)r["GroundTop"]).Color, ((SolidColorBrush)r["Ground"]).Color, 90) { GradientStops = { [1] = { Offset = 0.55 } } };
        sky.Freeze();
        r["Sky"] = sky;
    }

    public static Brush Get(string name) => (Brush)Application.Current.Resources[name];
}
