using System.Runtime.InteropServices;
using System.Collections.Concurrent;
using ContextMenuMgr.Contracts;

namespace ContextMenuMgr.TrayHost;

/// <summary>
/// Represents the native Tray Host.
/// </summary>
internal sealed class NativeTrayHost : IDisposable
{
    private const string WindowClassName = "ContextMenuMgr.TrayHost.NativeWindow";

    private const int WM_DESTROY = 0x0002;
    private const int WM_COMMAND = 0x0111;
    private const int WM_USER = 0x0400;
    private const int WM_NULL = 0x0000;
    private const int WM_TIMER = 0x0113;
    private const int WindowActionMessage = 0x8000 + 1; // WM_APP + 1
    private const int RecoveryTimerId = 1;
    private const int RecoveryRetryCount = 5;
    private const uint RecoveryRetryIntervalMs = 1000;

    private const int WM_LBUTTONUP = 0x0202;
    private const int WM_RBUTTONUP = 0x0205;
    private const int WM_CONTEXTMENU = 0x007B;

    private const uint NIF_MESSAGE = 0x00000001;
    private const uint NIF_ICON = 0x00000002;
    private const uint NIF_TIP = 0x00000004;
    private const uint NIF_STATE = 0x00000008;
    private const uint NIF_INFO = 0x00000010;

    private const int NIM_ADD = 0x00000000;
    private const int NIM_MODIFY = 0x00000001;
    private const int NIM_DELETE = 0x00000002;
    private const int NIM_SETVERSION = 0x00000004;

    private const int NOTIFYICON_VERSION_4 = 4;
    private const uint NIIF_INFO = 0x00000001;
    private const uint NIS_HIDDEN = 0x00000001;

    private const int NIN_BALLOONUSERCLICK = WM_USER + 5;
    private const int NIN_SELECT = WM_USER + 0;
    private const int NIN_KEYSELECT = WM_USER + 1;

    private const uint TPM_LEFTALIGN = 0x0000;
    private const uint TPM_BOTTOMALIGN = 0x0020;
    private const uint TPM_RIGHTBUTTON = 0x0002;
    private const uint TPM_RETURNCMD = 0x0100;

    private const uint MF_STRING = 0x0000;
    private const uint MF_SEPARATOR = 0x0800;

    private const int WS_EX_LAYERED = 0x00080000;
    private const int WS_EX_NOACTIVATE = 0x08000000;
    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private const int WS_EX_TRANSPARENT = 0x00000020;
    private const int WS_OVERLAPPED = 0x00000000;

    private const int MenuCmdShowMainWindow = 1001;
    private const int MenuCmdExit = 1002;
    private const int MenuCmdNewMenuItems = 1003;
    private const int MenuCmdOpenWith = 1004;
    private const int MenuCmdWpsOpenWith = 1005;

    private static readonly uint TrayCallbackMessage = WM_USER + 1;

    private readonly Action _showMainWindow;
    private readonly Action _exitApplication;
    private readonly Action _balloonClicked;
    private readonly TrayHostLogger _logger;
    private readonly ConcurrentDictionary<int, Action> _windowActions = new();
    private int _nextWindowActionId;
    private string _tooltip;
    private readonly Func<string, string> _translate;
    private readonly Func<CancellationToken, Task<InterceptionSettings>> _loadInterceptionSettings;
    private readonly Func<string, bool, CancellationToken, Task<InterceptionSettings>> _setInterceptionSetting;
    private readonly CancellationTokenSource _settingsCts = new();
    private InterceptionSettings? _interceptionSettings;
    private bool _interceptionBusy, _menuLoading;
    private int _menuGeneration;
    private IReadOnlyList<TrayMenuItem> _menuItems = [];
    private readonly string? _iconPath;

    private IntPtr _hwnd;
    private FluentTrayMenu? _fluentMenu;
    private bool _trackingClassicMenu;
    private bool _openingMenu;
    private bool _closing;
    private readonly uint _taskbarCreatedMessage;
    private bool _initialized;
    private volatile bool _disposed;
    private bool _trayIconAdded;
    private bool _usesVersion4Callbacks;
    private bool _trayIconVisible;
    private bool _hasPendingNotificationClick;
    private int _recoveryRetriesRemaining;

    private string? _pendingBalloonTitle;
    private string? _pendingBalloonMessage;

    private readonly WndProcDelegate _wndProc;

    /// <summary>
    /// Initializes a new instance of the <see cref="NativeTrayHost"/> class.
    /// </summary>
    public NativeTrayHost(
        string? iconPath,
        Func<string, string> translate,
        Func<CancellationToken, Task<InterceptionSettings>> loadInterceptionSettings,
        Func<string, bool, CancellationToken, Task<InterceptionSettings>> setInterceptionSetting,
        bool showTrayIcon,
        Action showMainWindow,
        Action exitApplication,
        Action balloonClicked,
        TrayHostLogger logger)
    {
        _iconPath = iconPath;
        _translate = translate;
        _tooltip = translate("Tray.Tooltip");
        _loadInterceptionSettings = loadInterceptionSettings;
        _setInterceptionSetting = setInterceptionSetting;
        _trayIconVisible = showTrayIcon;
        _showMainWindow = showMainWindow;
        _exitApplication = exitApplication;
        _balloonClicked = balloonClicked;
        _logger = logger;
        _wndProc = WndProc;
        _taskbarCreatedMessage = RegisterWindowMessage("TaskbarCreated");
    }

    /// <summary>
    /// Executes initialize.
    /// </summary>
    public void Initialize()
    {
        if (_initialized)
        {
            return;
        }

        TryEnableAppDarkMode();

        ushort atom = RegisterWindowClass();
        if (atom == 0)
        {
            throw new InvalidOperationException("RegisterClassEx failed.");
        }

        _hwnd = CreateWindowEx(
            WS_EX_NOACTIVATE | WS_EX_TRANSPARENT | WS_EX_LAYERED | WS_EX_TOOLWINDOW,
            WindowClassName,
            "Context Menu Manager Plus",
            WS_OVERLAPPED,
            0,
            0,
            0,
            0,
            IntPtr.Zero,
            IntPtr.Zero,
            GetModuleHandle(null),
            IntPtr.Zero);

        if (_hwnd == IntPtr.Zero)
        {
            throw new InvalidOperationException("CreateWindowEx failed.");
        }

        TryAllowDarkModeForWindow(_hwnd, true);

        BeginRecovery();

        _initialized = true;
    }

    /// <summary>
    /// Executes run Message Loop.
    /// </summary>
    public int RunMessageLoop()
    {
        if (!_initialized)
        {
            Initialize();
        }

        MSG msg;
        while (GetMessage(out msg, IntPtr.Zero, 0, 0) > 0)
        {
            TranslateMessage(ref msg);
            DispatchMessage(ref msg);
        }
        return 0;
    }

    /// <summary>
    /// Shows notification.
    /// </summary>
    public void ShowNotification(string title, string message)
    {
        PostWindowAction(() =>
        {
            // Keep only the latest unsubmitted notification, as before. A new
            // notification gets its own bounded recovery budget.
            StopRecovery();
            _pendingBalloonTitle = title;
            _pendingBalloonMessage = message;
            BeginRecovery();
        });
    }

    private void TrySubmitPendingNotification()
    {
        if (!_trayIconAdded || _pendingBalloonTitle is null || _pendingBalloonMessage is null)
        {
            return;
        }

        var nid = CreateBaseNotifyIconData();
        nid.uFlags = NIF_INFO;
        ApplyTrayIconState(ref nid);
        nid.dwInfoFlags = NIIF_INFO;
        nid.szInfoTitle = _pendingBalloonTitle;
        nid.szInfo = _pendingBalloonMessage;

        if (!Shell_NotifyIcon(NIM_MODIFY, ref nid))
        {
            _ = _logger.LogAsync(RuntimeLogLevel.Warning, "Shell notification submission failed; retaining it for bounded recovery.");
            return;
        }

        // Shell accepted the submission; this does not prove the user saw it.
        // Delivery state must not survive to replay on TaskbarCreated. Click
        // context is separate and remains valid across icon recreation.
        _pendingBalloonTitle = null;
        _pendingBalloonMessage = null;
        _hasPendingNotificationClick = true;
    }

    /// <summary>
    /// Executes request Close.
    /// </summary>
    public void RequestClose()
    {
        if (_hwnd == IntPtr.Zero)
        {
            return;
        }

        PostMessage(_hwnd, WM_DESTROY, IntPtr.Zero, IntPtr.Zero);
    }

    /// <summary>
    /// Updates localization.
    /// </summary>
    public void UpdateLocalization()
    {
        PostWindowAction(() =>
        {
            _tooltip = _translate("Tray.Tooltip");

            CloseTrayMenu();

            if (!_trayIconAdded)
            {
                return;
            }

            var nid = CreateBaseNotifyIconData();
            nid.uFlags = NIF_TIP;
            ApplyTrayIconState(ref nid);
            nid.szTip = _tooltip;
            Shell_NotifyIcon(NIM_MODIFY, ref nid);
        });
    }

    public void InvalidateInterceptionSettings()
    {
        PostWindowAction(() =>
        {
            CloseTrayMenu();
            _interceptionSettings = null;
        });
    }

    public void SetTrayIconVisible(bool visible)
    {
        PostWindowAction(() =>
        {
            _trayIconVisible = visible;
            if (!_trayIconAdded)
            {
                return;
            }

            var nid = CreateBaseNotifyIconData();
            nid.uFlags = NIF_STATE;
            ApplyTrayIconState(ref nid);
            Shell_NotifyIcon(NIM_MODIFY, ref nid);
        });
    }

    /// <summary>
    /// Executes dispose.
    /// </summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _settingsCts.Cancel();
        _settingsCts.Dispose();
        _windowActions.Clear();
        StopRecovery();
        _pendingBalloonTitle = null;
        _pendingBalloonMessage = null;
        _hasPendingNotificationClick = false;

        RemoveTrayIcon();

        CloseTrayMenu();

        if (_hwnd != IntPtr.Zero)
        {
            DestroyWindow(_hwnd);
            _hwnd = IntPtr.Zero;
        }
    }

    private void TryCreateTrayIcon()
    {
        var nid = CreateBaseNotifyIconData();
        nid.uFlags = NIF_MESSAGE | NIF_ICON | NIF_TIP;
        ApplyTrayIconState(ref nid);
        nid.uCallbackMessage = TrayCallbackMessage;
        nid.hIcon = LoadTrayIconHandle();
        nid.szTip = _tooltip;

        if (!Shell_NotifyIcon(NIM_ADD, ref nid))
        {
            if (nid.hIcon != IntPtr.Zero)
            {
                DestroyIcon(nid.hIcon);
            }
            _trayIconAdded = false;
            _usesVersion4Callbacks = false;
            return;
        }

        _trayIconAdded = true;
        nid.uVersion = NOTIFYICON_VERSION_4;
        _usesVersion4Callbacks = Shell_NotifyIcon(NIM_SETVERSION, ref nid);

        if (nid.hIcon != IntPtr.Zero)
        {
            DestroyIcon(nid.hIcon);
        }
    }

    private void BeginRecovery()
    {
        bool alreadyRetrying = _recoveryRetriesRemaining > 0;
        if (!alreadyRetrying)
        {
            _recoveryRetriesRemaining = RecoveryRetryCount;
        }

        if (TryRecover())
        {
            StopRecovery();
        }
        else if (!alreadyRetrying
            && SetTimer(_hwnd, (UIntPtr)RecoveryTimerId, RecoveryRetryIntervalMs, IntPtr.Zero) == UIntPtr.Zero)
        {
            AbandonRecovery();
        }
    }

    private bool TryRecover()
    {
        if (!_trayIconAdded)
        {
            TryCreateTrayIcon();
        }

        TrySubmitPendingNotification();
        return _trayIconAdded && _pendingBalloonTitle is null;
    }

    private void StopRecovery()
    {
        if (_hwnd != IntPtr.Zero)
        {
            KillTimer(_hwnd, (UIntPtr)RecoveryTimerId);
        }
        _recoveryRetriesRemaining = 0;
    }

    private void AbandonRecovery()
    {
        StopRecovery();
        _pendingBalloonTitle = null;
        _pendingBalloonMessage = null;
        _ = _logger.LogAsync(RuntimeLogLevel.Warning, "Tray recovery stopped; any unsubmitted notification was discarded.");
    }

    private void PostWindowAction(Action action)
    {
        var hwnd = Volatile.Read(ref _hwnd);
        if (_disposed || hwnd == IntPtr.Zero)
        {
            return;
        }

        int id = Interlocked.Increment(ref _nextWindowActionId);
        _windowActions[id] = action;
        if (!PostMessage(hwnd, WindowActionMessage, (IntPtr)id, IntPtr.Zero))
        {
            int error = Marshal.GetLastWin32Error();
            _windowActions.TryRemove(id, out _);
            _ = _logger.LogAsync(RuntimeLogLevel.Warning, $"Tray window dispatch failed. Error={error}.");
        }
    }

    private void CloseTrayMenu()
    {
        _menuGeneration++;
        _fluentMenu?.Dispose();
        _fluentMenu = null;
        if (_trackingClassicMenu) EndMenu();
    }

    private void RemoveTrayIcon()
    {
        if (_hwnd == IntPtr.Zero || !_trayIconAdded)
        {
            return;
        }

        var nid = CreateBaseNotifyIconData();
        Shell_NotifyIcon(NIM_DELETE, ref nid);
        _trayIconAdded = false;
        _usesVersion4Callbacks = false;
    }

    private IReadOnlyList<TrayMenuItem> BuildMenuItems()
    {
        bool enabled = _interceptionSettings is not null && !_interceptionBusy;
        return [
            new(MenuCmdShowMainWindow, _translate("Tray.ShowMainWindow")),
            new(MenuCmdNewMenuItems, _translate("Tray.InterceptNewMenuItems"), enabled,
                _interceptionSettings?.NewMenuItems, SeparatorBefore: true),
            new(MenuCmdOpenWith, _translate("Tray.InterceptOpenWith"), enabled, _interceptionSettings?.OpenWith),
            new(MenuCmdWpsOpenWith, _translate("Tray.InterceptWpsOpenWith"), enabled, _interceptionSettings?.WpsOpenWith),
            new(MenuCmdExit, _translate("Tray.ExitFull"), SeparatorBefore: true)
        ];
    }

    private void RequestTrayMenu(bool keyboard)
    {
        if (_disposed || _closing || _menuLoading || _trackingClassicMenu || _openingMenu) return;
        CloseTrayMenu();
        if (_interceptionBusy)
        {
            _menuItems = BuildMenuItems();
            ShowTrayMenu(keyboard: keyboard);
            return;
        }
        _menuLoading = true;
        int generation = _menuGeneration;
        var foreground = GetForegroundWindow();
        _ = LoadTrayMenuAsync(generation, foreground, keyboard, _settingsCts.Token);
    }

    private async Task LoadTrayMenuAsync(int generation, IntPtr foreground, bool keyboard, CancellationToken token)
    {
        InterceptionSettings? settings = null;
        try { settings = await _loadInterceptionSettings(token); }
        catch (Exception ex)
        {
            await _logger.LogAsync(RuntimeLogLevel.Warning, $"Tray interception settings query failed: {ex.Message}");
        }
        PostWindowAction(() =>
        {
            _menuLoading = false;
            if (_closing || generation != _menuGeneration || GetForegroundWindow() != foreground) return;
            _interceptionSettings = settings;
            _menuItems = BuildMenuItems();
            ShowTrayMenu(keyboard: keyboard);
        });
    }

    private void ToggleInterception(string name)
    {
        if (_interceptionBusy || _interceptionSettings is not { } settings) return;
        bool enabled = name switch
        {
            nameof(InterceptionSettings.NewMenuItems) => !settings.NewMenuItems,
            nameof(InterceptionSettings.OpenWith) => !settings.OpenWith,
            nameof(InterceptionSettings.WpsOpenWith) => !settings.WpsOpenWith,
            _ => throw new ArgumentException("Unknown interception setting.", nameof(name))
        };
        _interceptionBusy = true;
        _ = SetInterceptionAsync(name, enabled, _settingsCts.Token);
    }

    private async Task SetInterceptionAsync(string name, bool enabled, CancellationToken token)
    {
        InterceptionSettings? observed = null;
        bool failed = false;
        try { observed = await _setInterceptionSetting(name, enabled, token); }
        catch (Exception ex)
        {
            failed = true;
            await _logger.LogAsync(RuntimeLogLevel.Warning, $"Tray interception setting update failed: Name={name}, Error={ex.Message}");
            // The response can be lost after commit. Only query, never resend the mutation.
            try
            {
                observed = await _loadInterceptionSettings(token);
                failed = name switch
                {
                    nameof(InterceptionSettings.NewMenuItems) => observed.NewMenuItems != enabled,
                    nameof(InterceptionSettings.OpenWith) => observed.OpenWith != enabled,
                    nameof(InterceptionSettings.WpsOpenWith) => observed.WpsOpenWith != enabled,
                    _ => true
                };
            }
            catch (Exception queryError)
            {
                await _logger.LogAsync(RuntimeLogLevel.Warning, $"Tray interception reconciliation failed: {queryError.Message}");
            }
        }
        PostWindowAction(() =>
        {
            CloseTrayMenu();
            _interceptionSettings = observed;
            _interceptionBusy = false;
            if (failed && !_closing)
                MessageBox(_hwnd, _translate(observed is null ? "Tray.InterceptionUnknown" : "Tray.InterceptionUpdateFailed"),
                    _tooltip, 0x10);
        });
    }

    private void ShowTrayMenu(bool classic = false, bool keyboard = false)
    {
        if (_disposed || _closing || _trackingClassicMenu || _openingMenu) return;
        _openingMenu = true;
        try
        {
            CloseTrayMenu();
            bool handled = !classic && FluentTrayMenu.TryOpen(_hwnd, _menuItems,
                _translate("Tray.InvokeAction"), _logger, keyboard, out _fluentMenu);
            if (_disposed || _closing)
            {
                CloseTrayMenu();
                return;
            }
            if (!handled) ShowClassicTrayMenu();
        }
        finally { _openingMenu = false; }
    }

    private void ShowClassicTrayMenu()
    {
        if (!GetCursorPos(out POINT pt)) return;
        IntPtr menu = CreatePopupMenu();
        if (menu == IntPtr.Zero) return;
        uint result = 0;
        try
        {
            foreach (var item in _menuItems)
            {
                if (item.SeparatorBefore && !AppendMenu(menu, MF_SEPARATOR, UIntPtr.Zero, null)) return;
                uint flags = MF_STRING | (item.Enabled ? 0u : 0x3u) | (item.Checked == true ? 0x8u : 0u);
                if (!AppendMenu(menu, flags, (UIntPtr)item.Command, item.Label)) return;
            }
            SetForegroundWindow(_hwnd);
            _trackingClassicMenu = true;
            result = TrackPopupMenu(menu,
                TPM_LEFTALIGN | TPM_BOTTOMALIGN | TPM_RIGHTBUTTON | TPM_RETURNCMD,
                pt.X, pt.Y, 0, _hwnd, IntPtr.Zero);
        }
        finally
        {
            _trackingClassicMenu = false;
            DestroyMenu(menu);
        }
        PostMessage(_hwnd, WM_NULL, IntPtr.Zero, IntPtr.Zero);
        if (result != 0 && !_closing && !_disposed)
            PostMessage(_hwnd, WM_COMMAND, (IntPtr)result, IntPtr.Zero);
    }

    private NOTIFYICONDATA CreateBaseNotifyIconData()
    {
        return new NOTIFYICONDATA
        {
            cbSize = (uint)Marshal.SizeOf<NOTIFYICONDATA>(),
            hWnd = _hwnd,
            uID = 1
        };
    }

    private void ApplyTrayIconState(ref NOTIFYICONDATA nid)
    {
        nid.uFlags |= NIF_STATE;
        nid.dwStateMask = NIS_HIDDEN;
        nid.dwState = _trayIconVisible ? 0u : NIS_HIDDEN;
    }

    private IntPtr WndProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        if (msg == _taskbarCreatedMessage)
        {
            CloseTrayMenu();
            _trayIconAdded = false;
            _usesVersion4Callbacks = false;
            BeginRecovery();
            return IntPtr.Zero;
        }

        if (msg == FluentTrayMenu.ClassicMenuMessage)
        {
            if (_fluentMenu?.NeedsClassicFallback == true) ShowTrayMenu(classic: true);
            return IntPtr.Zero;
        }

        if (msg == WindowActionMessage)
        {
            if (_windowActions.TryRemove((int)wParam, out var action) && !_disposed)
            {
                action();
            }
            return IntPtr.Zero;
        }

        if (msg == WM_TIMER && wParam == (IntPtr)RecoveryTimerId)
        {
            if (_recoveryRetriesRemaining > 0)
            {
                _recoveryRetriesRemaining--;
                if (TryRecover())
                {
                    StopRecovery();
                }
                else if (_recoveryRetriesRemaining == 0)
                {
                    AbandonRecovery();
                }
            }
            return IntPtr.Zero;
        }

        if (msg == TrayCallbackMessage)
        {
            int code = LOWORD(lParam);

            // v4 supplies the semantic context request for mouse and keyboard. Its accompanying
            // raw release must not enqueue another open for the same gesture.
            if (code == WM_CONTEXTMENU || (code == WM_RBUTTONUP && !_usesVersion4Callbacks))
            {
                RequestTrayMenu(keyboard: code == WM_CONTEXTMENU);
                return IntPtr.Zero;
            }

            if (code == NIN_BALLOONUSERCLICK)
            {
                HandleNotificationClick();
                return IntPtr.Zero;
            }

            if (code == WM_LBUTTONUP || code == NIN_SELECT || code == NIN_KEYSELECT)
            {
                CloseTrayMenu();
                _showMainWindow();
                return IntPtr.Zero;
            }
        }

        if (msg == WM_COMMAND)
        {
            if (_closing || _disposed) return IntPtr.Zero;
            CloseTrayMenu();
            int command = LOWORD(wParam);

            switch (command)
            {
                case MenuCmdShowMainWindow:
                    _showMainWindow();
                    return IntPtr.Zero;

                case MenuCmdNewMenuItems:
                    ToggleInterception(nameof(InterceptionSettings.NewMenuItems));
                    return IntPtr.Zero;
                case MenuCmdOpenWith:
                    ToggleInterception(nameof(InterceptionSettings.OpenWith));
                    return IntPtr.Zero;
                case MenuCmdWpsOpenWith:
                    ToggleInterception(nameof(InterceptionSettings.WpsOpenWith));
                    return IntPtr.Zero;
                case MenuCmdExit:
                    _exitApplication();
                    return IntPtr.Zero;
            }
        }

        if (msg == WM_DESTROY)
        {
            _closing = true;
            CloseTrayMenu();
            StopRecovery();
            PostQuitMessage(0);
            return IntPtr.Zero;
        }

        return DefWindowProc(hwnd, msg, wParam, lParam);
    }

    private void HandleNotificationClick()
    {
        if (!_hasPendingNotificationClick)
        {
            return;
        }

        _hasPendingNotificationClick = false;
        CloseTrayMenu();
        _balloonClicked();
    }

    private static int LOWORD(IntPtr value)
    {
        return unchecked((ushort)((nuint)value & 0xFFFF));
    }

    private IntPtr LoadTrayIconHandle()
    {
        if (!string.IsNullOrWhiteSpace(_iconPath))
        {
            var loaded = LoadImage(
                IntPtr.Zero,
                _iconPath,
                IMAGE_ICON,
                0,
                0,
                LR_LOADFROMFILE | LR_DEFAULTSIZE);

            if (loaded != IntPtr.Zero)
            {
                return loaded;
            }
        }

        return LoadIcon(IntPtr.Zero, IDI_APPLICATION);
    }

    private static void TryEnableAppDarkMode()
    {
        Version v = Environment.OSVersion.Version;
        bool supported = v.Major == 10 && v.Build >= 17763;
        if (!supported)
        {
            return;
        }

        IntPtr hUxTheme = LoadLibrary("uxtheme.dll");
        if (hUxTheme == IntPtr.Zero)
        {
            return;
        }

        if (v.Build < 18362)
        {
            IntPtr pAllowDarkModeForApp = GetProcAddress(hUxTheme, (IntPtr)135);
            if (pAllowDarkModeForApp != IntPtr.Zero)
            {
                var fn = Marshal.GetDelegateForFunctionPointer<AllowDarkModeForAppDelegate>(pAllowDarkModeForApp);
                fn(true);
            }
        }
        else
        {
            IntPtr pSetPreferredAppMode = GetProcAddress(hUxTheme, (IntPtr)135);
            if (pSetPreferredAppMode != IntPtr.Zero)
            {
                var fn = Marshal.GetDelegateForFunctionPointer<SetPreferredAppModeDelegate>(pSetPreferredAppMode);
                fn(PreferredAppMode.AllowDark);
            }
        }

        IntPtr pRefreshImmersiveColorPolicyState = GetProcAddress(hUxTheme, (IntPtr)104);
        if (pRefreshImmersiveColorPolicyState != IntPtr.Zero)
        {
            var fn = Marshal.GetDelegateForFunctionPointer<RefreshImmersiveColorPolicyStateDelegate>(pRefreshImmersiveColorPolicyState);
            fn();
        }
    }

    private static void TryAllowDarkModeForWindow(IntPtr hwnd, bool allow)
    {
        IntPtr hUxTheme = LoadLibrary("uxtheme.dll");
        if (hUxTheme == IntPtr.Zero)
        {
            return;
        }

        IntPtr pAllowDarkModeForWindow = GetProcAddress(hUxTheme, (IntPtr)133);
        if (pAllowDarkModeForWindow == IntPtr.Zero)
        {
            return;
        }

        var fn = Marshal.GetDelegateForFunctionPointer<AllowDarkModeForWindowDelegate>(pAllowDarkModeForWindow);
        fn(hwnd, allow);
    }

    private ushort RegisterWindowClass()
    {
        var wc = new WNDCLASSEX
        {
            cbSize = (uint)Marshal.SizeOf<WNDCLASSEX>(),
            lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_wndProc),
            hInstance = GetModuleHandle(null),
            lpszClassName = WindowClassName
        };

        return RegisterClassEx(ref wc);
    }

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate IntPtr WndProcDelegate(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate bool AllowDarkModeForAppDelegate(bool allow);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate PreferredAppMode SetPreferredAppModeDelegate(PreferredAppMode appMode);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void RefreshImmersiveColorPolicyStateDelegate();

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate bool AllowDarkModeForWindowDelegate(IntPtr hwnd, bool allow);

    private enum PreferredAppMode
    {
        Default = 0,
        AllowDark = 1
    }

    private const uint IMAGE_ICON = 1;
    private const uint LR_LOADFROMFILE = 0x00000010;
    private const uint LR_DEFAULTSIZE = 0x00000040;
    private static readonly IntPtr IDI_APPLICATION = new(32512);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WNDCLASSEX
    {
        public uint cbSize;
        public uint style;
        public IntPtr lpfnWndProc;
        public int cbClsExtra;
        public int cbWndExtra;
        public IntPtr hInstance;
        public IntPtr hIcon;
        public IntPtr hCursor;
        public IntPtr hbrBackground;
        [MarshalAs(UnmanagedType.LPWStr)]
        public string? lpszMenuName;
        [MarshalAs(UnmanagedType.LPWStr)]
        public string lpszClassName;
        public IntPtr hIconSm;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSG
    {
        public IntPtr hwnd;
        public uint message;
        public IntPtr wParam;
        public IntPtr lParam;
        public uint time;
        public POINT pt;
        public uint lPrivate;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NOTIFYICONDATA
    {
        public uint cbSize;
        public IntPtr hWnd;
        public uint uID;
        public uint uFlags;
        public uint uCallbackMessage;
        public IntPtr hIcon;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string szTip;

        public uint dwState;
        public uint dwStateMask;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string szInfo;

        public uint uTimeoutOrVersion;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
        public string szInfoTitle;

        public uint dwInfoFlags;
        public Guid guidItem;
        public IntPtr hBalloonIcon;

        public uint uVersion
        {
            get => uTimeoutOrVersion;
            set => uTimeoutOrVersion = value;
        }
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern ushort RegisterClassEx(ref WNDCLASSEX lpwcx);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWindowEx(
        int dwExStyle,
        string lpClassName,
        string lpWindowName,
        int dwStyle,
        int X,
        int Y,
        int nWidth,
        int nHeight,
        IntPtr hWndParent,
        IntPtr hMenu,
        IntPtr hInstance,
        IntPtr lpParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern IntPtr DefWindowProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern sbyte GetMessage(out MSG lpMsg, IntPtr hWnd, uint wMsgFilterMin, uint wMsgFilterMax);

    [DllImport("user32.dll")]
    private static extern bool TranslateMessage(ref MSG lpMsg);

    [DllImport("user32.dll")]
    private static extern IntPtr DispatchMessage(ref MSG lpmsg);

    [DllImport("user32.dll")]
    private static extern void PostQuitMessage(int nExitCode);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool PostMessage(IntPtr hWnd, int Msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern UIntPtr SetTimer(IntPtr hWnd, UIntPtr nIDEvent, uint uElapse, IntPtr lpTimerFunc);

    [DllImport("user32.dll")]
    private static extern bool KillTimer(IntPtr hWnd, UIntPtr uIDEvent);

    [DllImport("user32.dll")]
    private static extern bool EndMenu();

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int MessageBox(IntPtr hwnd, string text, string caption, uint type);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr CreatePopupMenu();

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool AppendMenu(IntPtr hMenu, uint uFlags, UIntPtr uIDNewItem, string? lpNewItem);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyMenu(IntPtr hMenu);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint TrackPopupMenu(
        IntPtr hMenu,
        uint uFlags,
        int x,
        int y,
        int nReserved,
        IntPtr hWnd,
        IntPtr prcRect);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool GetCursorPos(out POINT lpPoint);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr LoadImage(
        IntPtr hInst,
        string? name,
        uint type,
        int cx,
        int cy,
        uint fuLoad);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr LoadIcon(IntPtr hInstance, IntPtr lpIconName);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool Shell_NotifyIcon(int dwMessage, ref NOTIFYICONDATA lpData);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr GetModuleHandle(string? lpModuleName);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr LoadLibrary(string lpFileName);

    [DllImport("kernel32.dll", EntryPoint = "GetProcAddress", SetLastError = true)]
    private static extern IntPtr GetProcAddress(IntPtr hModule, IntPtr procName);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint RegisterWindowMessage(string lpString);
}
