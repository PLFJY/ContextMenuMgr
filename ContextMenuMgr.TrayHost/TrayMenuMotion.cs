using System;

namespace ContextMenuMgr.TrayHost;

// Motion model adapted from Microsoft's MenuPopupThemeTransition (MIT):
// microsoft/microsoft-ui-xaml, 565adfeba6d2b6efba8bd23d9f4a8badb35b3b52,
// dxaml/xcp/dxaml/lib/{MenuPopupThemeTransition_Partial.h,LayoutTransition_partial.cpp,MenuFlyout_Partial.cpp}.
// See Notices/Microsoft-UI-Xaml-LICENSE.MIT (also embedded in the TrayHost assembly).
internal static class TrayMenuMotion
{
    internal const double DurationMs = 250;
    internal static readonly IReadOnlyList<TrayMenuMotionSegment> Segments = CreateSegments();

    // DirectComposition accepts polynomials in elapsed seconds, not CSS Bezier control points.
    // Hermite intervals distributed as u^3 approximate the same easing without frame callbacks.
    private static TrayMenuMotionSegment[] CreateSegments()
    {
        const int count = 64;
        double seconds = DurationMs / 1000;
        var segments = new TrayMenuMotionSegment[count];
        for (int i = 0; i < count; i++)
        {
            double u0 = (double)i / count, u1 = (double)(i + 1) / count;
            double t0 = u0 * u0 * u0, t1 = u1 * u1 * u1, dt = (t1 - t0) * seconds;
            double y0 = 3 * u0 * u0 - 2 * t0, y1 = 3 * u1 * u1 - 2 * t1;
            double m0 = i == 0 ? (y1 - y0) / dt : (2 / u0 - 2) / seconds;
            double m1 = (2 / u1 - 2) / seconds;
            segments[i] = new(t0 * seconds, (float)y0, (float)m0,
                (float)((3 * (y1 - y0) / dt - 2 * m0 - m1) / dt),
                (float)((2 * (y0 - y1) / dt + m0 + m1) / (dt * dt)));
        }
        return segments;
    }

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

internal readonly record struct TrayMenuMotionSegment(double StartSeconds, float Constant, float Linear, float Quadratic, float Cubic);

/// <summary>Client viewport and unscaled content translation, relative to the final popup rectangle.</summary>
internal readonly record struct TrayMenuFrame(int Height, int TopOffset, int ContentOffset)
{
    internal int HitTest(TrayMenuLayout layout, int x, int y) => y >= 0 && y < Height
        ? layout.HitTest(x, y - ContentOffset)
        : -1;
}
