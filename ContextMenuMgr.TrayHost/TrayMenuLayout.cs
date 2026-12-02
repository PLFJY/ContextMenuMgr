using System;

namespace ContextMenuMgr.TrayHost;

internal sealed record TrayMenuItem(int Command, string Label, bool Enabled = true,
    bool? Checked = null, bool SeparatorBefore = false);

/// <summary>Physical-pixel layout shared by drawing, animation and hit testing.</summary>
internal readonly record struct TrayMenuLayout(int Width, int Height, int Padding, int ItemHeight,
    int Separator, int Inset, int Radius, int CheckWidth, int[] ItemTops)
{
    internal static int Scale(int dip, uint dpi) => Math.Max(1, (int)((dip * dpi + 48) / 96));

    internal static TrayMenuLayout Create(uint dpi, int textWidth, int textHeight, IReadOnlyList<TrayMenuItem> items)
    {
        int padding = Scale(4, dpi), inset = Scale(12, dpi), separator = Scale(9, dpi);
        int itemHeight = Math.Max(Scale(32, dpi), textHeight + Scale(12, dpi));
        int checkWidth = Scale(24, dpi), top = padding;
        var itemTops = new int[items.Count];
        for (int index = 0; index < items.Count; index++)
        {
            if (items[index].SeparatorBefore) top += separator;
            itemTops[index] = top;
            top += itemHeight;
        }
        return new(Math.Max(Scale(180, dpi), textWidth + checkWidth + 2 * (padding + inset)),
            top + padding, padding, itemHeight, separator, inset, Scale(4, dpi), checkWidth, itemTops);
    }

    internal int HitTest(int x, int y)
    {
        if (x < Padding || x >= Width - Padding) return -1;
        for (int index = 0; index < ItemTops.Length; index++)
            if (y >= ItemTops[index] && y < ItemTops[index] + ItemHeight) return index;
        return -1;
    }

    internal bool Fits(int left, int top, int right, int bottom) => Width <= right - left && Height <= bottom - top;

    internal (int X, int Y) Place(int anchorX, int anchorY, int left, int top, int right, int bottom)
    {
        int x = Math.Clamp(anchorX, left, right - Width);
        int y = anchorY - Height;
        if (y < top) y = anchorY;
        return (x, Math.Clamp(y, top, bottom - Height));
    }
}
