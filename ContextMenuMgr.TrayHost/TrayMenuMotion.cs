using System;

namespace ContextMenuMgr.TrayHost;

// Motion model adapted from Microsoft's MenuPopupThemeTransition (MIT):
// microsoft/microsoft-ui-xaml, 565adfeba6d2b6efba8bd23d9f4a8badb35b3b52,
// dxaml/xcp/dxaml/lib/{MenuPopupThemeTransition_Partial.h,LayoutTransition_partial.cpp,MenuFlyout_Partial.cpp}.
// See Notices/Microsoft-UI-Xaml-LICENSE.MIT (also embedded in the TrayHost assembly).
internal static class TrayMenuMotion
{
    internal const double DurationMs = 250;

    internal static TrayMenuFrame At(int fullHeight, bool opensUpward, double elapsedMs)
    {
        double progress = Math.Clamp(elapsedMs / DurationMs, 0, 1);
        // cubic-bezier(0,0,0,1): x=u^3, y=3u^2-2u^3; solve x directly, without iteration.
        double parameter = Math.Cbrt(progress);
        double eased = Math.Clamp(3 * parameter * parameter - 2 * progress, 0, 1);
        int height = Math.Clamp((int)Math.Round(fullHeight * (0.5 + 0.5 * eased), MidpointRounding.AwayFromZero), 1, fullHeight);
        int remaining = fullHeight - height;
        return new(height, opensUpward ? remaining : 0, opensUpward ? 0 : -remaining);
    }
}

/// <summary>Client viewport and unscaled content translation, relative to the final popup rectangle.</summary>
internal readonly record struct TrayMenuFrame(int Height, int TopOffset, int ContentOffset)
{
    internal int HitTest(TrayMenuLayout layout, int x, int y) => y >= 0 && y < Height
        ? layout.HitTest(x, y - ContentOffset)
        : -1;
}
