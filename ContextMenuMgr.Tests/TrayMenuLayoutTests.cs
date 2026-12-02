using ContextMenuMgr.TrayHost;
using Xunit;

namespace ContextMenuMgr.Tests;

public sealed class TrayMenuLayoutTests
{
    [Theory]
    [InlineData(96)]
    [InlineData(120)]
    [InlineData(144)]
    [InlineData(192)]
    public void FontFallbackAndLongLabelsFitWithoutMakingSeparatorSelectable(uint dpi)
    {
        var layout = TrayMenuLayout.Create(dpi, 583, 41, [new(1, "Open"), new(2, "Exit", SeparatorBefore: true)]);
        Assert.True(layout.Width - 2 * (layout.Padding + layout.Inset) >= 583);
        Assert.True(layout.ItemHeight >= 41 + TrayMenuLayout.Scale(12, dpi));
        for (int y = 0; y < layout.Height; y++)
        {
            int hit = layout.HitTest(layout.Width / 2, y);
            if (y < layout.Padding || y >= layout.Height - layout.Padding
                || (y >= layout.Padding + layout.ItemHeight && y < layout.Padding + layout.ItemHeight + layout.Separator))
                Assert.Equal(-1, hit);
            else Assert.Equal(y < layout.Padding + layout.ItemHeight ? 0 : 1, hit);
            Assert.Equal(-1, layout.HitTest(-1, y));
            Assert.Equal(-1, layout.HitTest(layout.Width, y));
        }
    }

    [Theory]
    [InlineData(96)]
    [InlineData(144)]
    [InlineData(192)]
    public void FiveCommandsKeepBothSeparatorsOutsideHitTargetsAndReserveCheckGutter(uint dpi)
    {
        TrayMenuItem[] items = [new(1, "Open"), new(3, "New", Checked: true, SeparatorBefore: true),
            new(4, "Open With", Enabled: false), new(5, "WPS", Checked: false), new(2, "Exit", SeparatorBefore: true)];
        var layout = TrayMenuLayout.Create(dpi, 400, 26, items);
        Assert.True(layout.Width - 2 * (layout.Padding + layout.Inset) - layout.CheckWidth >= 400);
        int p = layout.Padding, h = layout.ItemHeight, s = layout.Separator;
        int[] tops = [p, p + h + s, p + 2 * h + s, p + 3 * h + s, p + 4 * h + 2 * s];
        Assert.Equal(p + 5 * h + 2 * s + p, layout.Height);
        for (int y = 0; y < layout.Height; y++)
        {
            int expected = Array.FindIndex(tops, top => y >= top && y < top + h);
            Assert.Equal(expected, layout.HitTest(layout.Width / 2, y));
        }
    }

    [Theory]
    [InlineData(-1920, -1080, 0, 0)]
    [InlineData(1920, -2160, 5760, 0)]
    public void OpeningFromAnyWorkAreaEdgeStaysInsideTargetMonitor(int left, int top, int right, int bottom)
    {
        var layout = TrayMenuLayout.Create(144, 300, 26, [new(1, "Open"), new(2, "Exit", SeparatorBefore: true)]);
        Assert.True(layout.Fits(left, top, right, bottom));
        foreach (int anchorX in new[] { left - 20, left, right, right + 20 })
        foreach (int anchorY in new[] { top - 20, top, bottom, bottom + 20 })
        {
            var (x, y) = layout.Place(anchorX, anchorY, left, top, right, bottom);
            Assert.InRange(x, left, right - layout.Width);
            Assert.InRange(y, top, bottom - layout.Height);
        }
        Assert.Equal(top, layout.Place(left, top, left, top, right, bottom).Y);
        Assert.Equal(bottom - layout.Height, layout.Place(right, bottom, left, top, right, bottom).Y);
    }

    [Fact]
    public void LabelsLargerThanWorkAreaRequireNativeFallback()
    {
        var layout = TrayMenuLayout.Create(192, 2000, 100, [new(1, "Open"), new(2, "Exit", SeparatorBefore: true)]);
        Assert.False(layout.Fits(-1920, 0, 0, 1080));
        Assert.False(layout.Fits(0, 0, 3840, layout.Height - 1));
    }
}
