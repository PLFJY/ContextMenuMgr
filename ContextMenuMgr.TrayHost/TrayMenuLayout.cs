using System;

namespace ContextMenuMgr.TrayHost;

/// <summary>Physical-pixel layout for the fixed two-command menu; measurements include font fallback.</summary>
internal readonly record struct TrayMenuLayout(int Width, int Height, int Padding, int ItemHeight,
    int Separator, int Inset, int Radius)
{
    internal static int Scale(int dip, uint dpi) => Math.Max(1, (int)((dip * dpi + 48) / 96));

    internal static TrayMenuLayout Create(uint dpi, int textWidth, int textHeight)
    {
        int padding = Scale(4, dpi), inset = Scale(12, dpi), separator = Scale(9, dpi);
        int itemHeight = Math.Max(Scale(32, dpi), textHeight + Scale(12, dpi));
        return new(Math.Max(Scale(180, dpi), textWidth + 2 * (padding + inset)),
            2 * padding + 2 * itemHeight + separator, padding, itemHeight, separator, inset, Scale(4, dpi));
    }

    internal int HitTest(int x, int y)
    {
        if (x < Padding || x >= Width - Padding) return -1;
        y -= Padding;
        if (y >= 0 && y < ItemHeight) return 0;
        y -= ItemHeight + Separator;
        return y >= 0 && y < ItemHeight ? 1 : -1;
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
