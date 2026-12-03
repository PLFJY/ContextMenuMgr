using System.Runtime.InteropServices;
using System.Diagnostics;
using ContextMenuMgr.Contracts;

namespace ContextMenuMgr.TrayHost;

/// <summary>A short-lived, message-driven popup for tray commands and checked preferences. All calls run on the tray thread.</summary>
internal sealed partial class FluentTrayMenu : IDisposable
{
    internal const int ClassicMenuMessage = 0x8000 + 2;
    private const string ClassName = "ContextMenuMgr.TrayHost.FluentMenu";
    private static readonly WindowProcedure Procedure = Dispatch;
    private static FluentTrayMenu? _current;
    private static bool _registered;
    private readonly nint _owner;
    private readonly IReadOnlyList<TrayMenuItem> _items;
    private readonly string _accessibleAction;
    private readonly TrayHostLogger _logger;
    private nint _window;
    private TrayMenuComposition? _renderer;
    private TrayMenuLayout _layout;
    private long _entranceStarted;
    private int _left, _top;
    private bool _opensUpward;
    private volatile bool _entranceActive, _closed;
    private volatile int _selected = -1;
    private int _pressed = -1;
    private bool _ready, _opening = true;
    private TrayMenuFrame CurrentFrame => TrayMenuMotion.At(_layout.Height, _opensUpward,
        _entranceActive ? ElapsedEntranceMilliseconds() : TrayMenuMotion.DurationMs);
    internal bool NeedsClassicFallback { get; private set; }

    private FluentTrayMenu(nint owner, IReadOnlyList<TrayMenuItem> items, string accessibleAction, TrayHostLogger logger)
    {
        _owner = owner;
        _items = items;
        _accessibleAction = accessibleAction;
        _logger = logger;
    }

    // No menu HWND, GDI resource, watcher, or instance exists before this call.
    // True also consumes a cancellation during opening; only failure requests the classic fallback.
    internal static bool TryOpen(nint owner, IReadOnlyList<TrayMenuItem> items,
        string accessibleAction, TrayHostLogger logger, bool keyboard, out FluentTrayMenu? menu)
    {
        menu = null;
        var contrast = new HighContrast { Size = (uint)Marshal.SizeOf<HighContrast>() };
        if (!SystemParametersInfo(0x42, contrast.Size, ref contrast, 0) || (contrast.Flags & 1) != 0
            || !SystemParametersInfo(0x46, 0, out int reader, 0) || reader != 0)
            return false;

        if (_current is not null) return false;
        var candidate = new FluentTrayMenu(owner, items, accessibleAction, logger);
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
        catch (Exception error)
        {
            bool canceled = candidate._closed && !candidate.NeedsClassicFallback;
            if (!canceled) candidate.LogFallback(error.ToString());
            candidate.Dispose();
            menu = null;
            return canceled;
        }
        finally
        {
            if (previousDpi != 0) SetThreadDpiAwarenessContext(previousDpi);
        }
    }

    private bool Open(bool keyboard)
    {
        if (!GetPhysicalCursorPos(out Point anchor)) return OpenFailed("GetPhysicalCursorPos");
        if (keyboard)
        {
            var icon = new NotifyIconIdentifier { Size = (uint)Marshal.SizeOf<NotifyIconIdentifier>(), Window = _owner, Id = 1 };
            if (Shell_NotifyIconGetRect(ref icon, out Rect bounds) == 0)
                anchor = new Point { X = (bounds.Left + bounds.Right) / 2, Y = bounds.Top };
        }
        var monitor = new MonitorInfo { Size = (uint)Marshal.SizeOf<MonitorInfo>() };
        if (!GetMonitorInfo(MonitorFromPoint(anchor, 2), ref monitor)) return OpenFailed("GetMonitorInfo");
        if (!_registered)
        {
            var wc = new WindowClass
            {
                Size = (uint)Marshal.SizeOf<WindowClass>(),
                Procedure = Marshal.GetFunctionPointerForDelegate(Procedure), Instance = GetModuleHandle(null),
                Cursor = LoadCursor(0, 32512), Name = ClassName
            };
            if (RegisterClassEx(ref wc) == 0) return OpenFailed("RegisterClassEx");
            _registered = true;
        }

        // Create hidden at the target monitor to obtain its actual DPI without changing process awareness.
        _window = CreateWindowEx(0x00200080, ClassName, "Context Menu Manager Plus", unchecked((int)0x80000000),
            anchor.X, anchor.Y, 1, 1, _owner, 0, GetModuleHandle(null), 0);
        if (_closed)
        {
            if (_window != 0) DestroyWindow(_window);
            _window = 0;
            return false;
        }
        if (_window == 0) return OpenFailed("CreateWindowEx");
        _current = this;
        uint dpi = GetDpiForWindow(_window);
        if (dpi == 0) return OpenFailed("GetDpiForWindow");
        var renderer = TrayMenuComposition.Create(_window, dpi, _items);
        // USER32/COM initialization can reenter the owner and cancel this opening.
        if (_closed) { renderer.Dispose(); return false; }
        _renderer = renderer;
        _layout = renderer.Layout;
        int margin = renderer.Margin;
        if (!_layout.Fits(monitor.Work.Left + margin, monitor.Work.Top + margin,
            monitor.Work.Right - margin, monitor.Work.Bottom - margin)) return false;

        // Read only this interactive TrayHost user's theme; no managed registry wrapper or persistent key.
        uint themeSize = 4;
        bool dark = RegGetValue(unchecked((nint)(int)0x80000001),
            @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme",
            0x10, 0, out int light, ref themeSize) == 0 && light == 0; // RRF_RT_REG_DWORD
        // The compositor draws/animates the border and shadow. HWND keeps its final padded bounds.
        uint noTransitions = 1, corner = 1, nonClientRendering = 1;
        _ = DwmSetWindowAttribute(_window, 3, ref noTransitions, 4);
        _ = DwmSetWindowAttribute(_window, 33, ref corner, 4);
        _ = DwmSetWindowAttribute(_window, 2, ref nonClientRendering, 4);
        if (_closed) return false;

        (_left, _top) = _layout.Place(anchor.X, anchor.Y, monitor.Work.Left + margin, monitor.Work.Top + margin,
            monitor.Work.Right - margin, monitor.Work.Bottom - margin);
        _opensUpward = _top + _layout.Height <= anchor.Y;
        _entranceActive = SystemParametersInfo(0x1042, 0, out int clientAnimation, 0) && clientAnimation != 0
            && SystemParametersInfo(0x1002, 0, out int menuAnimation, 0) && menuAnimation != 0;
        if (_closed) return false;
        _selected = keyboard ? 0 : -1;
        renderer.Build(dark, _opensUpward, _entranceActive, _selected);
        if (_closed) return false;
        _ready = true;
        if (!SetWindowPos(_window, -1, _left - margin, _top - margin,
            _layout.Width + 2 * margin, _layout.Height + 2 * margin, 0x110)) return OpenFailed("SetWindowPos");
        if (_closed) return false; // SWP_NOACTIVATE | SWP_NOCOPYBITS; still hidden.
        ShowWindow(_window, 5);
        if (_closed) return false;
        UpdateWindow(_window);
        if (_closed) return false;
        if (!SetForegroundWindow(_window)) return OpenFailed("SetForegroundWindow");
        if (_closed) return false;
        SetFocus(_window);
        if (_closed) return false;
        SetCapture(_window);
        if (GetCapture() != _window) return OpenFailed("SetCapture");
        if (_entranceActive)
        {
            long started = Stopwatch.GetTimestamp();
            Volatile.Write(ref _entranceStarted, started);
            renderer.StartEntrance(_opensUpward, started);
        }
        _opening = false;
        NotifyAccessibilityOpened();
        return !_closed;
    }

    private void FinishEntrance()
    {
        if (!_entranceActive) return;
        _entranceActive = false;
        if (_closed) return;
        try { _renderer?.FinishEntrance(); }
        catch (Exception error) { if (!_closed) { LogFallback(error.ToString()); FallBack(); } }
    }

    private double ElapsedEntranceMilliseconds()
    {
        long started = Volatile.Read(ref _entranceStarted);
        return started == 0 ? 0 : Stopwatch.GetElapsedTime(started).TotalMilliseconds;
    }

    private int HitTest(int x, int y)
    {
        var frame = CurrentFrame;
        int margin = _renderer?.Margin ?? 0;
        return frame.HitTest(_layout, x - margin, y - margin - frame.TopOffset);
    }

    private void Select(int index)
    {
        if (index >= 0 && !_items[index].Enabled) index = -1;
        if (_selected == index) return;
        _selected = index;
        RenderSelection();
        NotifyAccessibilityFocus();
    }

    private void RenderSelection()
    {
        if (_closed || !_ready) return;
        try { _renderer?.UpdateSelection(_selected, _pressed); }
        catch (Exception error) { if (!_closed) { LogFallback(error.ToString()); FallBack(); } }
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
        catch (Exception error)
        {
            // Never unwind managed exceptions through USER32. Rendering failures use the native fallback.
            if (!menu._closed)
            {
                menu.LogFallback(error.ToString());
                menu.FallBack();
            }
            return 0;
        }
    }

    private nint HandleMessage(uint message, nint wParam, nint lParam)
    {
        switch (message)
        {
            case AccessibilitySelectMessage:
                int selection = (int)lParam, flags = (int)wParam;
                if (selection <= 0 || selection > _items.Count || !_items[selection - 1].Enabled || flags == 0 || (flags & ~3) != 0)
                    return unchecked((int)0x80070057); // E_INVALIDARG
                FinishEntrance();
                if (_closed) return unchecked((int)0x800401FD);
                Select(selection - 1);
                if (_closed) return unchecked((int)0x800401FD);
                if ((flags & 1) != 0) SetFocus(_window);
                return 0;
            case AccessibilityInvokeMessage:
                int child = (int)wParam;
                if (child > 0 && child <= _items.Count && _items[child - 1].Enabled)
                {
                    Select(child - 1);
                    Activate();
                }
                return 0;
            case 0x14: // No GDI redirection bitmap; DirectComposition owns the pixels.
                return 1;
            case 0xF:
                nint paintWindow = _window;
                BeginPaint(paintWindow, out var paint);
                EndPaint(paintWindow, ref paint);
                if (_ready && !_closed) _renderer?.CheckDevice();
                return 0;
            case 0x200:
                Select(HitTest(unchecked((short)(long)lParam), unchecked((short)((long)lParam >> 16))));
                return 0;
            case 0x201:
                _pressed = HitTest(unchecked((short)(long)lParam), unchecked((short)((long)lParam >> 16)));
                int margin = _renderer?.Margin ?? 0;
                int mouseX = unchecked((short)(long)lParam) - margin, mouseY = unchecked((short)((long)lParam >> 16)) - margin;
                var frame = CurrentFrame;
                if (mouseX < 0 || mouseY < frame.TopOffset || mouseX >= _layout.Width || mouseY >= frame.TopOffset + frame.Height) Dispose();
                else { Select(_pressed); RenderSelection(); }
                return 0;
            case 0x202:
                int hit = HitTest(unchecked((short)(long)lParam), unchecked((short)((long)lParam >> 16)));
                int pressed = _pressed;
                _pressed = -1;
                if (hit >= 0 && hit == pressed) { Select(hit); Activate(); }
                else RenderSelection();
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
            case 0x3D: // A query is not evidence of a screen reader. UIA can use the system MSAA proxy.
                if (unchecked((int)(long)lParam) == -4 && _ready && !_closed)
                    return GetAccessibilityObject(wParam);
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

    private bool OpenFailed(string stage)
    {
        LogFallback(stage);
        return false;
    }

    private void LogFallback(string detail) =>
        _ = _logger.LogAsync(RuntimeLogLevel.Warning, $"Fluent tray menu failed; using native menu. Detail={detail}");

    public void Dispose()
    {
        if (_closed) return;
        _closed = true;
        NotifyAccessibilityClosed();
        _entranceActive = false;
        ReleaseResources();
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
        _renderer?.Dispose();
        _renderer = null;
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
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint SendMessage(nint window, int message, nint wParam, nint lParam);
    [DllImport("user32.dll")] private static extern nint SetThreadDpiAwarenessContext(nint context);
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(nint window);
    [DllImport("user32.dll")] private static extern bool GetPhysicalCursorPos(out Point point);
    [DllImport("user32.dll")] private static extern nint MonitorFromPoint(Point point, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool GetMonitorInfo(nint monitor, ref MonitorInfo info);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool SystemParametersInfo(uint action, uint param, ref HighContrast value, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool SystemParametersInfo(uint action, uint param, out int value, uint flags);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")] private static extern bool ShowWindow(nint window, int command);
    [DllImport("user32.dll")] private static extern bool UpdateWindow(nint window);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint window);
    [DllImport("user32.dll")] private static extern nint SetFocus(nint window);
    [DllImport("user32.dll")] private static extern nint SetCapture(nint window);
    [DllImport("user32.dll")] private static extern nint GetCapture();
    [DllImport("user32.dll")] private static extern bool ReleaseCapture();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint LoadCursor(nint instance, nint name);
    [DllImport("user32.dll")] private static extern nint BeginPaint(nint window, out PaintStruct paint);
    [DllImport("user32.dll")] private static extern bool EndPaint(nint window, ref PaintStruct paint);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern nint GetModuleHandle(string? name);
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(nint window, uint attribute, ref uint value, uint size);
}
