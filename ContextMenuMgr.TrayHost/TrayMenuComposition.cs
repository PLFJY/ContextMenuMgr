using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Direct2D;
using Windows.Win32.Graphics.Direct2D.Common;
using Windows.Win32.Graphics.Direct3D;
using Windows.Win32.Graphics.Direct3D11;
using Windows.Win32.Graphics.DirectComposition;
using Windows.Win32.Graphics.DirectWrite;
using Windows.Win32.Graphics.Dxgi;
using Windows.Win32.Graphics.Dxgi.Common;

namespace ContextMenuMgr.TrayHost;

/// <summary>Popup-scoped hardware surfaces and a retained compositor tree. No render thread or frame timer.</summary>
[SupportedOSPlatform("windows10.0.17763")]
internal sealed class TrayMenuComposition : IDisposable
{
    private readonly List<object> _resources = [];
    private readonly HashSet<object> _owned = new(ReferenceEqualityComparer.Instance);
    private readonly IReadOnlyList<TrayMenuItem> _items;
    private readonly List<IDWriteTextLayout> _text = [];
    private ID3D11Device _hardware = null!;
    private IDCompositionDesktopDevice _device = null!;
    private IDCompositionTarget _target = null!;
    private IDCompositionRectangleClip _outerClip = null!, _innerClip = null!;
    private IDCompositionVisual2 _content = null!;
    private IDCompositionSurface _contentSurface = null!;
    private bool _dark, _disposed;
    private int _operations;
    internal TrayMenuLayout Layout { get; private set; }
    internal int Margin { get; private set; }

    private TrayMenuComposition(IReadOnlyList<TrayMenuItem> items) => _items = items;

    internal static TrayMenuComposition Create(nint window, uint dpi, IReadOnlyList<TrayMenuItem> items)
    {
        var renderer = new TrayMenuComposition(items);
        try { renderer.Initialize(window, dpi); return renderer; }
        catch { renderer.Dispose(); throw; }
    }

    private T Own<T>(T value) where T : class
    {
        if (_owned.Add(value)) _resources.Add(value);
        return value;
    }

    private void Initialize(nint window, uint dpi)
    {
        // Intentionally no WARP/reference/software-device retry. Failure uses the host's native menu.
        PInvoke.D3D11CreateDevice(null, D3D_DRIVER_TYPE.D3D_DRIVER_TYPE_HARDWARE, default,
            D3D11_CREATE_DEVICE_FLAG.D3D11_CREATE_DEVICE_BGRA_SUPPORT, [], 7,
            out var hardware, out var immediate).ThrowOnFailure();
        _hardware = Own(hardware);
        Own(immediate);
        PInvoke.D2D1CreateDevice((IDXGIDevice)hardware, null, out var drawing).ThrowOnFailure();
        Own(drawing);
        PInvoke.DCompositionCreateDevice3(drawing, out IDCompositionDesktopDevice compositor).ThrowOnFailure();
        _device = Own(compositor);
        _device.CreateTargetForHwnd(new HWND(window), true, out var target);
        _target = Own(target);
        PInvoke.DWriteCreateFactory(DWRITE_FACTORY_TYPE.DWRITE_FACTORY_TYPE_SHARED, out IDWriteFactory fonts).ThrowOnFailure();
        Own(fonts);
        fonts.CreateTextFormat("Segoe UI", null, DWRITE_FONT_WEIGHT.DWRITE_FONT_WEIGHT_NORMAL,
            DWRITE_FONT_STYLE.DWRITE_FONT_STYLE_NORMAL, DWRITE_FONT_STRETCH.DWRITE_FONT_STRETCH_NORMAL,
            TrayMenuLayout.Scale(14, dpi), CultureInfo.CurrentUICulture.Name, out var format);
        Own(format);
        format.SetWordWrapping(DWRITE_WORD_WRAPPING.DWRITE_WORD_WRAPPING_NO_WRAP);
        format.SetParagraphAlignment(DWRITE_PARAGRAPH_ALIGNMENT.DWRITE_PARAGRAPH_ALIGNMENT_CENTER);
        int width = 0, height = 0;
        foreach (var item in _items)
        {
            fonts.CreateTextLayout(item.Label, (uint)item.Label.Length, format, 32768, 32768, out var text);
            _text.Add(Own(text));
            text.GetMetrics(out var metrics);
            width = Math.Max(width, (int)Math.Ceiling(metrics.widthIncludingTrailingWhitespace));
            height = Math.Max(height, (int)Math.Ceiling(metrics.height));
        }
        Layout = TrayMenuLayout.Create(dpi, width, height, items: _items);
        Margin = TrayMenuLayout.Scale(16, dpi);
        foreach (var text in _text)
        {
            text.SetMaxWidth(Layout.Width - 2 * (Layout.Padding + Layout.Inset) - Layout.CheckWidth);
            text.SetMaxHeight(Layout.ItemHeight);
        }
    }

    internal void Build(bool dark, bool upward, bool animated, int selected)
    {
        using var operation = Enter();
        _dark = dark;
        var root = Visual();
        root.SetOffsetX(Margin);
        root.SetOffsetY(Margin);
        _outerClip = Clip(0);
        _innerClip = Clip(1);
        var border = Solid(dark ? 0x454545u : 0xD8D8D8u);
        var shadowShape = Visual();
        shadowShape.SetContent(border);
        shadowShape.SetClip(_outerClip);
        var shadow = Visual();
        shadow.AddVisual(shadowShape, true, null);
        ((IDCompositionDevice3)_device).CreateShadowEffect(out var effect);
        Own(effect);
        effect.SetStandardDeviation(Margin / 4f);
        var shadowColor = new D2D_VECTOR_4F { x = 0, y = 0, z = 0, w = dark ? 0.4f : 0.22f };
        unsafe { effect.SetColor(&shadowColor); }
        shadow.SetEffect(effect);
        shadow.SetOffsetY(Margin / 4f);
        root.AddVisual(shadow, false, null);
        var outline = Visual();
        outline.SetContent(border);
        outline.SetClip(_outerClip);
        root.AddVisual(outline, false, null);
        var background = Visual();
        background.SetContent(Solid(dark ? 0x2C2C2Cu : 0xF9F9F9u));
        background.SetClip(_innerClip);
        root.AddVisual(background, false, null);
        var contentClip = Visual();
        contentClip.SetClip(_innerClip);
        _content = Visual();
        _contentSurface = Surface();
        DrawContent(selected, -1);
        _content.SetContent(_contentSurface);
        contentClip.AddVisual(_content, true, null);
        root.AddVisual(contentClip, false, null);
        SetViewport(upward, animated ? Layout.Height / 2f : 0);
        _target.SetRoot(root);
        _device.Commit();
    }

    private IDCompositionVisual2 Visual()
    {
        _device.CreateVisual(out var visual);
        return Own(visual);
    }

    private IDCompositionRectangleClip Clip(float inset)
    {
        _device.CreateRectangleClip(out var clip);
        Own(clip);
        clip.SetLeft(inset);
        clip.SetRight(Layout.Width - inset);
        float radius = Math.Max(0, Layout.Radius * 2 - inset);
        clip.SetTopLeftRadiusX(radius); clip.SetTopLeftRadiusY(radius);
        clip.SetTopRightRadiusX(radius); clip.SetTopRightRadiusY(radius);
        clip.SetBottomLeftRadiusX(radius); clip.SetBottomLeftRadiusY(radius);
        clip.SetBottomRightRadiusX(radius); clip.SetBottomRightRadiusY(radius);
        return clip;
    }

    private IDCompositionSurface Surface()
    {
        _device.CreateSurface((uint)Layout.Width, (uint)Layout.Height,
            DXGI_FORMAT.DXGI_FORMAT_B8G8R8A8_UNORM, DXGI_ALPHA_MODE.DXGI_ALPHA_MODE_PREMULTIPLIED, out var surface);
        return Own(surface);
    }

    private IDCompositionSurface Solid(uint rgb)
    {
        var surface = Surface();
        Draw(surface, context => Clear(context, Color(rgb)));
        return surface;
    }

    private unsafe void Draw(IDCompositionSurface surface, Action<ID2D1DeviceContext> draw)
    {
        Guid iid = typeof(ID2D1DeviceContext).GUID;
        System.Drawing.Point offset;
        surface.BeginDraw(null, &iid, out object update, &offset);
        try
        {
            var context = Own((ID2D1DeviceContext)update);
            context.SetDpi(96, 96); // Layout/surfaces/window all use physical pixels.
            var transform = new D2D_MATRIX_3X2_F { _11 = 1, _22 = 1, _31 = offset.X, _32 = offset.Y };
            context.SetTransform(&transform);
            context.SetTextAntialiasMode(D2D1_TEXT_ANTIALIAS_MODE.D2D1_TEXT_ANTIALIAS_MODE_GRAYSCALE);
            draw(context); // BeginDraw/EndDraw belong to the composition surface, not this context.
        }
        finally { surface.EndDraw(); }
    }

    private static D2D1_COLOR_F Color(uint rgb) => new()
    {
        r = ((rgb >> 16) & 255) / 255f, g = ((rgb >> 8) & 255) / 255f, b = (rgb & 255) / 255f, a = 1
    };

    private static unsafe void Clear(ID2D1DeviceContext context, D2D1_COLOR_F color) => context.Clear(&color);

    private unsafe void DrawContent(int selected, int pressed)
    {
        Draw(_contentSurface, context =>
        {
            Clear(context, default);
            context.CreateSolidColorBrush(Color(0), null, out var brush);
            try
            {
                uint foreground = _dark ? 0xFFFFFFu : 0x1A1A1Au, border = _dark ? 0x454545u : 0xD8D8D8u;
                for (int i = 0; i < _items.Count; i++)
                {
                    float top = Layout.ItemTops[i];
                    var item = _items[i];
                    if (item.SeparatorBefore)
                    {
                        brush.SetColor(Color(border));
                        float y = top - Layout.Separator / 2f;
                        context.DrawLine(new() { x = Layout.Padding + Layout.Inset, y = y },
                            new() { x = Layout.Width - Layout.Padding - Layout.Inset, y = y }, brush, 1, null);
                    }
                    if (selected == i)
                    {
                        brush.SetColor(Color(pressed == i ? (_dark ? 0x333333u : 0xE4E4E4u) : (_dark ? 0x3D3D3Du : 0xEEEEEEu)));
                        var rounded = new D2D1_ROUNDED_RECT
                        {
                            rect = new() { left = Layout.Padding, top = top, right = Layout.Width - Layout.Padding, bottom = top + Layout.ItemHeight },
                            radiusX = Layout.Radius, radiusY = Layout.Radius
                        };
                        context.FillRoundedRectangle(&rounded, brush);
                    }
                    brush.SetColor(Color(item.Enabled ? foreground : border));
                    if (item.Checked == true)
                    {
                        float x = Layout.Padding + Layout.Inset, y = top + Layout.ItemHeight / 2f;
                        int step = Math.Max(2, Layout.CheckWidth / 6);
                        context.DrawLine(new() { x = x, y = y }, new() { x = x + step, y = y + step }, brush, 1.5f, null);
                        context.DrawLine(new() { x = x + step, y = y + step }, new() { x = x + 3 * step, y = y - step }, brush, 1.5f, null);
                    }
                    context.DrawTextLayout(new() { x = Layout.Padding + Layout.Inset + Layout.CheckWidth, y = top },
                        _text[i], brush, D2D1_DRAW_TEXT_OPTIONS.D2D1_DRAW_TEXT_OPTIONS_CLIP);
                }
            }
            finally { Marshal.ReleaseComObject(brush); }
        });
    }

    internal void UpdateSelection(int selected, int pressed)
    {
        using var operation = Enter();
        CheckDevice();
        DrawContent(selected, pressed);
        _device.Commit();
    }

    internal void CheckDevice()
    {
        using var operation = Enter();
        _hardware.GetDeviceRemovedReason();
    }

    private void SetViewport(bool upward, float remaining)
    {
        _outerClip.SetTop(upward ? remaining : 0);
        _outerClip.SetBottom(upward ? Layout.Height : Layout.Height - remaining);
        _innerClip.SetTop((upward ? remaining : 0) + 1);
        _innerClip.SetBottom((upward ? Layout.Height : Layout.Height - remaining) - 1);
        _content.SetOffsetY(upward ? remaining : -remaining);
    }

    internal void StartEntrance(bool upward, long started)
    {
        using var operation = Enter();
        var inner = Curve(upward ? Layout.Height / 2f + 1 : Layout.Height / 2f - 1,
            upward ? 1 : Layout.Height - 1, started);
        if (upward)
        {
            var remaining = Curve(Layout.Height / 2f, 0, started);
            _outerClip.SetTop(remaining);
            _innerClip.SetTop(inner);
            _content.SetOffsetY(remaining);
        }
        else
        {
            _outerClip.SetBottom(Curve(Layout.Height / 2f, Layout.Height, started));
            _innerClip.SetBottom(inner);
            _content.SetOffsetY(Curve(-Layout.Height / 2f, 0, started));
        }
        _device.Commit();
    }

    private IDCompositionAnimation Curve(float start, float end, long started)
    {
        _device.CreateAnimation(out var animation);
        Own(animation);
        animation.SetAbsoluteBeginTime(started);
        foreach (var segment in TrayMenuMotion.Segments)
        {
            float delta = end - start;
            animation.AddCubic(segment.StartSeconds, start + delta * segment.Constant,
                delta * segment.Linear, delta * segment.Quadratic, delta * segment.Cubic);
        }
        animation.End(TrayMenuMotion.DurationMs / 1000, end);
        return animation;
    }

    internal void FinishEntrance()
    {
        using var operation = Enter();
        CheckDevice();
        SetViewport(false, 0);
        _device.Commit();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_operations == 0) ReleaseResources();
    }

    private Operation Enter()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _operations++;
        return new(this);
    }

    private readonly struct Operation(TrayMenuComposition owner) : IDisposable
    {
        public void Dispose()
        {
            if (--owner._operations == 0 && owner._disposed) owner.ReleaseResources();
        }
    }

    private void ReleaseResources()
    {
        // All RCWs are private to this popup. Casts and BeginDraw may return the same COM identity.
        for (int i = _resources.Count - 1; i >= 0; i--) Marshal.FinalReleaseComObject(_resources[i]);
        _resources.Clear();
        _owned.Clear();
        _text.Clear();
    }
}
