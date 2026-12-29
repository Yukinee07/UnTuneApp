using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace UnTune.UI;

/// <summary>The menu next to the clock, in the colours of the window.</summary>
internal sealed class TrayMenu : ToolStripProfessionalRenderer
{
    private static Color Of(string name)
    {
        System.Windows.Media.Color c = Palette.Of(name);
        return Color.FromArgb(c.A, c.R, c.G, c.B);
    }

    public static ContextMenuStrip Make()
    {
        var menu = new ContextMenuStrip { Renderer = new TrayMenu(), ShowImageMargin = false, Font = new Font("Segoe UI", 10f), Padding = new Padding(4, 6, 4, 6) };
        menu.ItemAdded += (_, e) => e.Item.Padding = new Padding(6, 5, 6, 5);
        menu.Opening += (_, _) =>
        {
            int round = 2;
            menu.BackColor = Of("Surface");
            MainWindow.DwmSetWindowAttribute(menu.Handle, 33, ref round, 4);
        };
        return menu;
    }

    protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e) => e.Graphics.Clear(Of("Surface"));

    protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
    {
        using var p = new Pen(Of("Line"));
        e.Graphics.DrawRectangle(p, 0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
    }

    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
    {
        if (!e.Item.Selected) return;
        Rectangle r = new(4, 1, Math.Min(e.Item.Width, e.ToolStrip!.ClientSize.Width - e.Item.Bounds.X) - 9, e.Item.Height - 3);
        int d = r.Height * 2 / 5;
        using var path = new GraphicsPath();
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        using var b = new SolidBrush(Of(Palette.Dark ? "Raised" : "Sunken"));
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        e.Graphics.FillPath(b, path);
    }

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        e.TextColor = Of("Ink");
        base.OnRenderItemText(e);
    }
}
