using System.Runtime.InteropServices;
using System.Diagnostics;

namespace ContextMenuMgr.TrayHost;

/// <summary>A short-lived, message-driven popup for tray commands and checked preferences. All calls run on the tray thread.</summary>
internal sealed class FluentTrayMenu : IDisposable
{
    internal const int ClassicMenuMessage = 0x8000 + 2;
    private const int EntranceTimerId = 1;
    private const uint EntranceFrameIntervalMs = 16;
    private const string ClassName = "ContextMenuMgr.TrayHost.FluentMenu";
    private static readonly WindowProcedure Procedure = Dispatch;
    private static FluentTrayMenu? _current;
    private static bool _registered;
    private readonly nint _owner;
    private readonly IReadOnlyList<TrayMenuItem> _items;
    private nint _window, _font, _buffer, _bitmap, _oldBitmap;
    private TrayMenuLayout _layout;
    private TrayMenuFrame _frame;
    private nuint _entranceTimer;
    private long _entranceStarted;
    private int _left, _top;
    private bool _opensUpward, _entranceActive;
    private int _selected = -1, _pressed = -1;
    private uint _background, _foreground, _border, _hover, _down;
    private bool _closed, _ready, _painting, _bufferDirty = true, _opening = true;
    internal bool NeedsClassicFallback { get; private set; }

    private FluentTrayMenu(nint owner, IReadOnlyList<TrayMenuItem> items)
    {
        _owner = owner;
        _items = items;
    }

    // No menu HWND, GDI resource, watcher, or instance exists before this call.
    // True also consumes a cancellation during opening; only failure requests the classic fallback.
    internal static bool TryOpen(nint owner, IReadOnlyList<TrayMenuItem> items,
        bool keyboard, out FluentTrayMenu? menu)
    {
        menu = null;
        var contrast = new HighContrast { Size = (uint)Marshal.SizeOf<HighContrast>() };
        if (!SystemParametersInfo(0x42, contrast.Size, ref contrast, 0) || (contrast.Flags & 1) != 0
            || !SystemParametersInfo(0x46, 0, out int reader, 0) || reader != 0)
            return false;

        if (_current is not null) return false;
        var candidate = new FluentTrayMenu(owner, items);
        menu = candidate; // Publish ownership before USER32 can reenter the tray owner during opening.
        nint previousDpi = SetThreadDpiAwarenessContext(-4); // Only popup creation; never changes owner/process DPI.
        try
        {
            if (previousDpi == 0 || !candidate.Open(keyboard))
            {
                bool canceled = candidate._closed && !candidate.NeedsClassicFallback;
                candidate.Dispose();
                menu = null;
                return canceled;
            }
            menu = candidate;
            return true;
        }
        catch (Exception)
        {
            candidate.Dispose();
            menu = null;
            return false;
        }
        finally
        {
            if (previousDpi != 0) SetThreadDpiAwarenessContext(previousDpi);
        }
    }

    private bool Open(bool keyboard)
    {
        if (!GetPhysicalCursorPos(out Point anchor)) return false;
        if (keyboard)
        {
            var icon = new NotifyIconIdentifier { Size = (uint)Marshal.SizeOf<NotifyIconIdentifier>(), Window = _owner, Id = 1 };
            if (Shell_NotifyIconGetRect(ref icon, out Rect bounds) == 0)
                anchor = new Point { X = (bounds.Left + bounds.Right) / 2, Y = bounds.Top };
        }
        var monitor = new MonitorInfo { Size = (uint)Marshal.SizeOf<MonitorInfo>() };
        if (!GetMonitorInfo(MonitorFromPoint(anchor, 2), ref monitor)) return false;
        if (!_registered)
        {
            var wc = new WindowClass
            {
                Size = (uint)Marshal.SizeOf<WindowClass>(), // DWM supplies decoration for the current viewport; no separate legacy shadow.
                Procedure = Marshal.GetFunctionPointerForDelegate(Procedure), Instance = GetModuleHandle(null),
                Cursor = LoadCursor(0, 32512), Name = ClassName
            };
            if (RegisterClassEx(ref wc) == 0) return false;
            _registered = true;
        }

        // Create hidden at the target monitor to obtain its actual DPI without changing process awareness.
        _window = CreateWindowEx(0x80, ClassName, "Context Menu Manager Plus", unchecked((int)0x80000000),
            anchor.X, anchor.Y, 1, 1, _owner, 0, GetModuleHandle(null), 0);
        if (_closed)
        {
            if (_window != 0) DestroyWindow(_window);
            _window = 0;
            return false;
        }
        if (_window == 0) return false;
        _current = this;
        uint dpi = GetDpiForWindow(_window);
        if (dpi == 0) return false;
        int Scale(int value) => TrayMenuLayout.Scale(value, dpi);
        _font = CreateFont(-Scale(14), 0, 0, 0, 400, 0, 0, 0, 1, 0, 0, 5, 0, "Segoe UI");
        if (_font == 0) return false;

        int textWidth = 0, textHeight = 0;
        nint layoutWindow = _window;
        nint dc = GetDC(layoutWindow);
        if (dc == 0) return false;
        try
        {
            if (_closed) return false;
            nint oldFont = SelectObject(dc, _font);
            if (oldFont == 0 || oldFont == -1) return false;
            try
            {
                foreach (var item in _items)
                {
                    var label = item.Label;
                    if (!GetTextExtentPoint32(dc, label, label.Length, out Size size)) return false;
                    textWidth = Math.Max(textWidth, size.Width);
                    textHeight = Math.Max(textHeight, size.Height);
                }
            }
            finally { SelectObject(dc, oldFont); }
            _layout = TrayMenuLayout.Create(dpi, textWidth, textHeight, _items);
            // Native menus supply scrolling/accessibility if text cannot fit this work area.
            if (!_layout.Fits(monitor.Work.Left, monitor.Work.Top, monitor.Work.Right, monitor.Work.Bottom))
                return false;
            _buffer = CreateCompatibleDC(dc);
            if (_buffer == 0) return false;
            _bitmap = CreateCompatibleBitmap(dc, _layout.Width, _layout.Height);
            if (_bitmap == 0) return false;
            _oldBitmap = SelectObject(_buffer, _bitmap);
            if (_oldBitmap == 0 || _oldBitmap == -1) return false;
        }
        finally { ReleaseDC(layoutWindow, dc); }

        // Read only this interactive TrayHost user's theme; no managed registry wrapper or persistent key.
        uint themeSize = 4;
        bool dark = RegGetValue(unchecked((nint)(int)0x80000001),
            @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme",
            0x10, 0, out int light, ref themeSize) == 0 && light == 0; // RRF_RT_REG_DWORD
        _background = dark ? 0x002C2C2Cu : 0x00F9F9F9u;
        _foreground = dark ? 0x00FFFFFFu : 0x001A1A1Au;
        _border = dark ? 0x00454545u : 0x00D8D8D8u;
        _hover = dark ? 0x003D3D3Du : 0x00EEEEEEu;
        _down = dark ? 0x00333333u : 0x00E4E4E4u;
        // One real HWND changes size with the animated border. Disable implicit DWM transitions so
        // compositor decoration follows that viewport instead of adding a second show/resize effect.
        uint noTransitions = 1, corner = 2, useDark = dark ? 1u : 0u, nonClientRendering = 2;
        _ = DwmSetWindowAttribute(_window, 3, ref noTransitions, 4);
        _ = DwmSetWindowAttribute(_window, 20, ref useDark, 4);
        _ = DwmSetWindowAttribute(_window, 34, ref _border, 4);
        _ = DwmSetWindowAttribute(_window, 33, ref corner, 4);
        _ = DwmSetWindowAttribute(_window, 2, ref nonClientRendering, 4);
        if (_closed) return false;

        (_left, _top) = _layout.Place(anchor.X, anchor.Y, monitor.Work.Left, monitor.Work.Top, monitor.Work.Right, monitor.Work.Bottom);
        _opensUpward = _top + _layout.Height <= anchor.Y;
        _entranceActive = SystemParametersInfo(0x1042, 0, out int clientAnimation, 0) && clientAnimation != 0
            && SystemParametersInfo(0x1002, 0, out int menuAnimation, 0) && menuAnimation != 0;
        if (_closed) return false;
        _frame = TrayMenuMotion.At(_layout.Height, _opensUpward, _entranceActive ? 0 : TrayMenuMotion.DurationMs);
        _selected = keyboard ? 0 : -1;
        // Draw the complete initial viewport before showing it; text is never scaled.
        RenderFrame(0);
        if (_closed) return false;
        _ready = true;
        if (!SetWindowPos(_window, -1, _left, _top + _frame.TopOffset, _layout.Width, _frame.Height, 0x110)) return false;
        if (_closed) return false; // SWP_NOACTIVATE | SWP_NOCOPYBITS; still hidden.
        ShowWindow(_window, 5);
        if (_closed) return false;
        UpdateWindow(_window);
        if (_closed || !SetForegroundWindow(_window) || _closed) return false;
        SetFocus(_window);
        if (_closed) return false;
        SetCapture(_window);
        if (GetCapture() != _window) return false;
        if (_entranceActive)
        {
            _entranceStarted = Stopwatch.GetTimestamp();
            _entranceTimer = SetTimer(_window, (nuint)EntranceTimerId, EntranceFrameIntervalMs, 0);
            if (_entranceTimer == 0) FinishEntrance(); // An unavailable timer must not prevent opening.
        }
        _opening = false;
        return !_closed;
    }

    private void AdvanceEntrance()
    {
        if (!_entranceActive || _closed) return;
        double elapsed = Stopwatch.GetElapsedTime(_entranceStarted).TotalMilliseconds;
        if (elapsed >= TrayMenuMotion.DurationMs)
        {
            FinishEntrance();
            return;
        }
        ApplyFrame(TrayMenuMotion.At(_layout.Height, _opensUpward, elapsed));
    }

    private void FinishEntrance()
    {
        if (!_entranceActive) return;
        StopEntrance();
        if (!_closed) ApplyFrame(TrayMenuMotion.At(_layout.Height, _opensUpward, TrayMenuMotion.DurationMs));
    }

    private void StopEntrance()
    {
        nuint timer = _entranceTimer;
        _entranceTimer = 0;
        _entranceActive = false;
        if (timer != 0 && _window != 0) KillTimer(_window, timer);
    }

    private void ApplyFrame(TrayMenuFrame frame)
    {
        if (_closed || _frame == frame) return;
        _frame = frame;
        _bufferDirty = true;
        // Window geometry, background/border and text clipping are committed together. Do not copy
        // stale pixels into the expanded client area; WM_WINDOWPOSCHANGED paints synchronously.
        if (!SetWindowPos(_window, 0, _left, _top + frame.TopOffset, _layout.Width, frame.Height, 0x114))
            throw new InvalidOperationException("Menu viewport update failed.");
        if (!_closed)
        {
            InvalidateRect(_window, 0, false);
            UpdateWindow(_window);
        }
    }

    private void Select(int index)
    {
        if (index >= 0 && !_items[index].Enabled) index = -1;
        if (_selected == index) return;
        _selected = index;
        Invalidate();
    }

    private void Invalidate()
    {
        _bufferDirty = true;
        if (!_closed) InvalidateRect(_window, 0, false);
    }

    private void MoveSelection(int direction, bool fromEdge = false)
    {
        int index = fromEdge || _selected < 0 ? (direction > 0 ? -1 : 0) : _selected;
        for (int count = 0; count < _items.Count; count++)
        {
            index = (index + direction + _items.Count) % _items.Count;
            if (_items[index].Enabled) { Select(index); return; }
        }
        Select(-1);
    }

    private void Activate()
    {
        if (_closed || _selected < 0 || !_items[_selected].Enabled) return;
        int command = _items[_selected].Command;
        Dispose(); // No native resources/capture remain when the owner runs a command.
        PostMessage(_owner, 0x111, command, 0);
    }

    private static nint Dispatch(nint window, uint message, nint wParam, nint lParam)
    {
        var menu = _current;
        if (menu is null || menu._window != window || menu._closed) return DefWindowProc(window, message, wParam, lParam);
        try
        {
            if (message == 0x82) // WM_NCDESTROY: the OS is already destroying this HWND.
            {
                _current = null;
                menu._window = 0;
                menu.Dispose();
                return DefWindowProc(window, message, wParam, lParam);
            }
            return menu.HandleMessage(message, wParam, lParam);
        }
        catch (Exception)
        {
            // Never unwind managed exceptions through USER32. Rendering failures use the native fallback.
            menu.FallBack();
            return 0;
        }
    }

    private nint HandleMessage(uint message, nint wParam, nint lParam)
    {
        switch (message)
        {
            case 0x113: // WM_TIMER belongs only to this popup, never to the tray owner's recovery timer.
                if (wParam == (nint)EntranceTimerId && _entranceTimer != 0) AdvanceEntrance();
                return 0;
            case 0x14: // WM_ERASEBKGND must provide pixels, rather than acknowledge an unpainted first frame.
                if (_ready && !_painting) RenderFrame(wParam);
                return 1;
            case 0x318: // WM_PRINTCLIENT: accessibility/capture sees the same prepared viewport.
                if (_ready && !_painting) RenderFrame(wParam);
                return 0;
            case 0xF:
                if (_ready && !_painting) RenderFrame(0, beginPaint: true);
                return 0;
            case 0x47: // WM_WINDOWPOSCHANGED: paint synchronously as the window becomes visible.
                nint result = DefWindowProc(_window, message, wParam, lParam);
                if (_ready && !_closed && !_painting) UpdateWindow(_window);
                return result;
            case 0x200:
                Select(_frame.HitTest(_layout, unchecked((short)(long)lParam), unchecked((short)((long)lParam >> 16))));
                return 0;
            case 0x201:
                _pressed = _frame.HitTest(_layout, unchecked((short)(long)lParam), unchecked((short)((long)lParam >> 16)));
                int mouseX = unchecked((short)(long)lParam), mouseY = unchecked((short)((long)lParam >> 16));
                if (mouseX < 0 || mouseY < 0 || mouseX >= _layout.Width || mouseY >= _frame.Height) Dispose();
                else { Select(_pressed); Invalidate(); }
                return 0;
            case 0x202:
                int hit = _frame.HitTest(_layout, unchecked((short)(long)lParam), unchecked((short)((long)lParam >> 16)));
                int pressed = _pressed;
                _pressed = -1;
                if (hit >= 0 && hit == pressed) { Select(hit); Activate(); }
                else Invalidate();
                return 0;
            case 0x204: case 0x207: case 0x20B: Dispose(); return 0; // Other mouse buttons dismiss.
            case 0x100:
                if (((long)lParam & (1L << 30)) != 0) return 0; // Ignore auto-repeat.
                if (wParam != 0x1B) FinishEntrance(); // Keyboard navigation operates on the final, stable menu.
                if (_closed) return 0;
                switch ((int)wParam)
                {
                    case 0x26: MoveSelection(-1); break;
                    case 0x28: MoveSelection(1); break;
                    case 0x24: MoveSelection(1, fromEdge: true); break;
                    case 0x23: MoveSelection(-1, fromEdge: true); break;
                    case 0x0D: case 0x20: Activate(); break;
                    case 0x1B: Dispose(); break;
                }
                return 0;
            case 0x104: Dispose(); return 0; // Alt/system navigation.
            case 0x6: if ((wParam & 0xFFFF) == 0) Dispose(); return 0;
            case 0x8: case 0x1F: case 0x215: case 0x10: // Focus, cancel mode, capture loss, close.
            case 0x1A: case 0x15: case 0x31A: case 0x2E0: case 0x7E: // Settings/theme/DPI/display changed: reopen at new settings.
                Dispose(); return 0;
            case 0x3D: // WM_GETOBJECT: assistive clients (including Narrator, which needn't set SPI_GETSCREENREADER).
                if ((int)lParam is -4 or -25)
                {
                    FallBack();
                    return 0;
                }
                break;
        }
        return DefWindowProc(_window, message, wParam, lParam);
    }

    private void FallBack()
    {
        if (_closed) return;
        NeedsClassicFallback = true;
        Dispose();
        if (!_opening) PostMessage(_owner, ClassicMenuMessage, 0, 0);
    }

    private void RenderFrame(nint target, bool beginPaint = false)
    {
        if (_closed || _painting) return;
        _painting = true;
        nint paintWindow = _window;
        PaintStruct paint = default;
        try
        {
            if (beginPaint)
            {
                target = BeginPaint(paintWindow, out paint);
                if (target == 0) throw new InvalidOperationException("BeginPaint failed.");
            }
            if (_closed) return;
            if (_bufferDirty)
            {
                DrawBuffer();
                _bufferDirty = false;
            }
            if (!_closed && target != 0 && !BitBlt(target, 0, 0, _layout.Width, _frame.Height, _buffer, 0, 0, 0xCC0020))
                throw new InvalidOperationException("BitBlt failed.");
        }
        finally
        {
            if (beginPaint && target != 0) EndPaint(paintWindow, ref paint);
            _painting = false;
            if (_closed) ReleaseResources();
        }
    }

    private void DrawBuffer()
    {
        nint oldFont = SelectObject(_buffer, _font);
        nint oldBrush = SelectObject(_buffer, GetStockObject(18)); // Shared DC_BRUSH / DC_PEN, never delete.
        nint oldPen = SelectObject(_buffer, GetStockObject(19));
        int savedClip = 0;
        try
        {
            if (oldFont == 0 || oldFont == -1 || oldBrush == 0 || oldBrush == -1 || oldPen == 0 || oldPen == -1)
                throw new InvalidOperationException("GDI selection failed.");
            SetDCBrushColor(_buffer, _background);
            SetDCPenColor(_buffer, _border);
            if (!Rectangle(_buffer, 0, 0, _layout.Width, _frame.Height))
                throw new InvalidOperationException("Background drawing failed.");
            savedClip = SaveDC(_buffer);
            if (savedClip == 0 || IntersectClipRect(_buffer, 1, 1, _layout.Width - 1, _frame.Height - 1) == 0)
                throw new InvalidOperationException("Content clipping failed.");
            SetBkMode(_buffer, 1);
            SetTextColor(_buffer, _foreground);
            for (int index = 0; index < _items.Count; index++)
            {
                int top = _layout.ItemTops[index] + _frame.ContentOffset;
                var item = _items[index];
                if (item.SeparatorBefore)
                {
                    SetDCPenColor(_buffer, _border);
                    int separatorY = top - _layout.Separator / 2;
                    MoveToEx(_buffer, _layout.Padding + _layout.Inset, separatorY, 0);
                    LineTo(_buffer, _layout.Width - _layout.Padding - _layout.Inset, separatorY);
                }
                if (_selected == index)
                {
                    uint fill = _pressed == index ? _down : _hover;
                    SetDCBrushColor(_buffer, fill);
                    SetDCPenColor(_buffer, fill);
                    if (!RoundRect(_buffer, _layout.Padding, top, _layout.Width - _layout.Padding, top + _layout.ItemHeight, 2 * _layout.Radius, 2 * _layout.Radius))
                        throw new InvalidOperationException("Selection drawing failed.");
                }
                uint textColor = item.Enabled ? _foreground : _border;
                SetTextColor(_buffer, textColor);
                if (item.Checked == true)
                {
                    SetDCPenColor(_buffer, textColor);
                    int x = _layout.Padding + _layout.Inset, y = top + _layout.ItemHeight / 2;
                    int step = Math.Max(2, _layout.CheckWidth / 6);
                    MoveToEx(_buffer, x, y, 0);
                    LineTo(_buffer, x + step, y + step);
                    LineTo(_buffer, x + 3 * step, y - step);
                }
                var text = new Rect { Left = _layout.Padding + _layout.Inset + _layout.CheckWidth, Top = top,
                    Right = _layout.Width - _layout.Padding - _layout.Inset, Bottom = top + _layout.ItemHeight };
                if (DrawText(_buffer, item.Label, -1, ref text, 0x20 | 0x4 | 0x800) == 0)
                    throw new InvalidOperationException("DrawText failed."); // DT_SINGLELINE | VCENTER | NOPREFIX
            }
        }
        finally
        {
            if (savedClip != 0) RestoreDC(_buffer, savedClip);
            if (oldPen != 0 && oldPen != -1) SelectObject(_buffer, oldPen);
            if (oldBrush != 0 && oldBrush != -1) SelectObject(_buffer, oldBrush);
            if (oldFont != 0 && oldFont != -1) SelectObject(_buffer, oldFont);
        }
    }

    public void Dispose()
    {
        if (_closed) return;
        _closed = true;
        StopEntrance();
        if (!_painting) ReleaseResources();
    }

    private void ReleaseResources()
    {
        nint window = _window;
        _window = 0;
        if (window != 0)
        {
            if (ReferenceEquals(_current, this)) _current = null; // Detach before reentrant destruction/capture messages.
            if (GetCapture() == window) ReleaseCapture();
            DestroyWindow(window);
        }
        if (_buffer != 0 && _oldBitmap != 0 && _oldBitmap != -1) SelectObject(_buffer, _oldBitmap);
        if (_buffer != 0) DeleteDC(_buffer);
        if (_bitmap != 0) DeleteObject(_bitmap);
        if (_font != 0) DeleteObject(_font);
        _font = _buffer = _bitmap = _oldBitmap = 0;
    }

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate nint WindowProcedure(nint window, uint message, nint wParam, nint lParam);
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WindowClass
    {
        public uint Size, Style;
        public nint Procedure;
        public int ClassExtra, WindowExtra;
        public nint Instance, Icon, Cursor, Background;
        public string? MenuName, Name;
        public nint SmallIcon;
    }
    [StructLayout(LayoutKind.Sequential)] private struct NotifyIconIdentifier { public uint Size; public nint Window; public uint Id; public Guid Guid; }
    [StructLayout(LayoutKind.Sequential)] private struct Point { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct Size { public int Width, Height; }
    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct MonitorInfo { public uint Size; public Rect Monitor, Work; public uint Flags; }
    [StructLayout(LayoutKind.Sequential)] private struct HighContrast { public uint Size, Flags; public nint Scheme; }
    [StructLayout(LayoutKind.Sequential)]
    private struct PaintStruct
    {
        public nint DC;
        public int Erase;
        public Rect Paint;
        public int Restore, IncUpdate;
        public uint Reserved0, Reserved1, Reserved2, Reserved3, Reserved4, Reserved5, Reserved6, Reserved7;
    }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)] private static extern int RegGetValue(nint key, string subKey, string value, uint flags, nint type, out int data, ref uint size);
    [DllImport("shell32.dll")] private static extern int Shell_NotifyIconGetRect(ref NotifyIconIdentifier icon, out Rect rect);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern ushort RegisterClassEx(ref WindowClass windowClass);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint CreateWindowEx(int exStyle, string className, string name, int style, int x, int y, int width, int height, nint owner, nint menu, nint instance, nint param);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(nint window);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint DefWindowProc(nint window, uint message, nint wParam, nint lParam);
    [DllImport("user32.dll")] private static extern bool PostMessage(nint window, int message, nint wParam, nint lParam);
    [DllImport("user32.dll")] private static extern nint SetThreadDpiAwarenessContext(nint context);
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(nint window);
    [DllImport("user32.dll")] private static extern bool GetPhysicalCursorPos(out Point point);
    [DllImport("user32.dll")] private static extern nint MonitorFromPoint(Point point, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool GetMonitorInfo(nint monitor, ref MonitorInfo info);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool SystemParametersInfo(uint action, uint param, ref HighContrast value, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool SystemParametersInfo(uint action, uint param, out int value, uint flags);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")] private static extern nuint SetTimer(nint window, nuint id, uint interval, nint callback);
    [DllImport("user32.dll")] private static extern bool KillTimer(nint window, nuint id);
    [DllImport("user32.dll")] private static extern bool ShowWindow(nint window, int command);
    [DllImport("user32.dll")] private static extern bool UpdateWindow(nint window);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint window);
    [DllImport("user32.dll")] private static extern nint SetFocus(nint window);
    [DllImport("user32.dll")] private static extern nint SetCapture(nint window);
    [DllImport("user32.dll")] private static extern nint GetCapture();
    [DllImport("user32.dll")] private static extern bool ReleaseCapture();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint LoadCursor(nint instance, nint name);
    [DllImport("user32.dll")] private static extern bool InvalidateRect(nint window, nint rect, bool erase);
    [DllImport("user32.dll")] private static extern nint GetDC(nint window);
    [DllImport("user32.dll")] private static extern int ReleaseDC(nint window, nint dc);
    [DllImport("user32.dll")] private static extern nint BeginPaint(nint window, out PaintStruct paint);
    [DllImport("user32.dll")] private static extern bool EndPaint(nint window, ref PaintStruct paint);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int DrawText(nint dc, string text, int count, ref Rect rect, uint format);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern nint GetModuleHandle(string? name);
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(nint window, uint attribute, ref uint value, uint size);
    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)] private static extern nint CreateFont(int height, int width, int escapement, int orientation, int weight, uint italic, uint underline, uint strikeout, uint charset, uint outPrecision, uint clipPrecision, uint quality, uint pitch, string face);
    [DllImport("gdi32.dll")] private static extern nint SelectObject(nint dc, nint obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint obj);
    [DllImport("gdi32.dll")] private static extern nint GetStockObject(int index);
    [DllImport("gdi32.dll")] private static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(nint dc);
    [DllImport("gdi32.dll")] private static extern nint CreateCompatibleBitmap(nint dc, int width, int height);
    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)] private static extern bool GetTextExtentPoint32(nint dc, string text, int count, out Size size);
    [DllImport("gdi32.dll")] private static extern uint SetDCBrushColor(nint dc, uint color);
    [DllImport("gdi32.dll")] private static extern uint SetDCPenColor(nint dc, uint color);
    [DllImport("gdi32.dll")] private static extern uint SetTextColor(nint dc, uint color);
    [DllImport("gdi32.dll")] private static extern int SetBkMode(nint dc, int mode);
    [DllImport("gdi32.dll")] private static extern int SaveDC(nint dc);
    [DllImport("gdi32.dll")] private static extern bool RestoreDC(nint dc, int saved);
    [DllImport("gdi32.dll")] private static extern int IntersectClipRect(nint dc, int left, int top, int right, int bottom);
    [DllImport("gdi32.dll")] private static extern bool Rectangle(nint dc, int left, int top, int right, int bottom);
    [DllImport("gdi32.dll")] private static extern bool RoundRect(nint dc, int left, int top, int right, int bottom, int width, int height);
    [DllImport("gdi32.dll")] private static extern bool MoveToEx(nint dc, int x, int y, nint previous);
    [DllImport("gdi32.dll")] private static extern bool LineTo(nint dc, int x, int y);
    [DllImport("gdi32.dll")] private static extern bool BitBlt(nint dc, int x, int y, int width, int height, nint source, int sx, int sy, uint operation);
}
