using ContextMenuMgr.TrayHost;
using Xunit;

namespace ContextMenuMgr.Tests;

public sealed class TrayMenuMotionTests
{
    [Theory]
    [InlineData(0, 100)]
    [InlineData(31.25, 150)]
    [InlineData(125, 189)]
    [InlineData(250, 200)]
    public void MenuTransitionUsesHalfHeightAndWinUiCubicBezier(double elapsed, int height)
    {
        var up = TrayMenuMotion.At(200, true, elapsed);
        var down = TrayMenuMotion.At(200, false, elapsed);
        Assert.Equal(height, up.Height);
        Assert.Equal(up.Height, down.Height);
        Assert.Equal(200, up.TopOffset + up.Height); // Upward opening keeps the anchor edge fixed.
        Assert.Equal(0, up.ContentOffset);
        Assert.Equal(0, down.TopOffset);
        Assert.Equal(down.Height - 200, down.ContentOffset); // Translate, do not scale glyphs.
    }

    [Theory]
    [InlineData(81)]
    [InlineData(122)]
    [InlineData(162)]
    public void DelayedFramesStayMonotonicInsideFinalBoundsAndFinishExactly(int height)
    {
        int previous = 0;
        foreach (double elapsed in new[] { -20d, 0, 7, 38, 96, 173, 249, 250, 700 })
        {
            var up = TrayMenuMotion.At(height, true, elapsed);
            Assert.InRange(up.Height, (height + 1) / 2, height);
            Assert.True(up.Height >= previous);
            Assert.InRange(up.TopOffset, 0, height - up.Height);
            previous = up.Height;
        }
        Assert.Equal(new TrayMenuFrame(height, 0, 0), TrayMenuMotion.At(height, true, 700));
        Assert.Equal(new TrayMenuFrame(height, 0, 0), TrayMenuMotion.At(height, false, 700));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void InputUsesVisibleTranslatedContentAndNeverSelectsClippedRows(bool upward)
    {
        var layout = TrayMenuLayout.Create(144, 300, 26,
            [new(1, "Open"), new(3, "New", SeparatorBefore: true), new(4, "Open With"),
                new(5, "WPS"), new(2, "Exit", SeparatorBefore: true)]);
        foreach (double elapsed in new[] { 0d, 31.25, 125, 250 })
        {
            var frame = TrayMenuMotion.At(layout.Height, upward, elapsed);
            for (int item = 0; item < layout.ItemTops.Length; item++)
            {
                int logicalY = layout.ItemTops[item] + layout.ItemHeight / 2;
                int visibleY = logicalY + frame.ContentOffset;
                Assert.Equal(visibleY >= 0 && visibleY < frame.Height ? item : -1,
                    frame.HitTest(layout, layout.Width / 2, visibleY));
            }
            int separator = layout.Padding + layout.ItemHeight + layout.Separator / 2 + frame.ContentOffset;
            Assert.Equal(-1, frame.HitTest(layout, layout.Width / 2, separator));
            Assert.Equal(-1, frame.HitTest(layout, layout.Width / 2, frame.Height));
            Assert.Equal(-1, frame.HitTest(layout, -1, 1));
        }
    }
}
