using System.IO;
using ContextMenuMgr.Contracts;

namespace ContextMenuMgr.TrayHost;

/// <summary>
/// Represents the tray Host Runner.
/// </summary>
internal sealed class TrayHostRunner : IDisposable
{
    private const string TrayMutexName = @"Local\PLFJY.ContextMenuManagerPlus.TrayHost";

    private readonly TrayBackendPipeClient _backendPipeClient;
    private readonly FrontendActivationService _frontendActivationService;
    private readonly TrayHostLogger _logger;
    private readonly TrayLocalizationService _localization;
    private readonly bool _initialShowTrayIcon;

    private Mutex? _singleInstanceMutex;
    private bool _ownsMutex;

    private NativeTrayHost? _trayHost;

    private TrayHostControlServer? _controlServer;
    private CancellationTokenSource? _controlServerCts;

    private bool _isClosing;

    /// <summary>
    /// Initializes a new instance of the <see cref="TrayHostRunner"/> class.
    /// </summary>
    public TrayHostRunner(
        TrayBackendPipeClient backendPipeClient,
        FrontendActivationService frontendActivationService,
        TrayHostLogger logger,
        bool initialShowTrayIcon)
    {
        _backendPipeClient = backendPipeClient;
        _frontendActivationService = frontendActivationService;
        _logger = logger;
        _initialShowTrayIcon = initialShowTrayIcon;
        _localization = new TrayLocalizationService();
    }

    /// <summary>
    /// Executes run.
    /// </summary>
    public int Run()
    {
        if (!AcquireSingleInstance())
        {
            return 0;
        }

        try
        {
            var trayIconPath = ResolveTrayIconPath();

            // The tray host only surfaces lightweight session-side UI. All real
            // state changes still flow through backend notifications and commands.
            _trayHost = new NativeTrayHost(
                trayIconPath,
                _localization.Translate,
                _backendPipeClient.GetInterceptionSettingsAsync,
                _backendPipeClient.SetInterceptionSettingAsync,
                _initialShowTrayIcon,
                ShowMainWindow,
                RequestBackendShutdown,
                OpenApprovals,
                _logger);

            _trayHost.Initialize();

            _backendPipeClient.NotificationReceived += OnNotificationReceived;
            _backendPipeClient.BackendUnavailable += OnBackendUnavailable;

            _controlServerCts = new CancellationTokenSource();
            _controlServer = new TrayHostControlServer(HandleTrayControlRequestAsync);
            _controlServer.Start(_controlServerCts.Token);

            _backendPipeClient.Start();

            return _trayHost.RunMessageLoop();
        }
        finally
        {
            Dispose();
        }
    }

    /// <summary>
    /// Executes dispose.
    /// </summary>
    public void Dispose()
    {
        _backendPipeClient.NotificationReceived -= OnNotificationReceived;
        _backendPipeClient.BackendUnavailable -= OnBackendUnavailable;
        _backendPipeClient.DisposeAsync().AsTask().GetAwaiter().GetResult();

        _controlServerCts?.Cancel();
        _controlServer?.DisposeAsync().AsTask().GetAwaiter().GetResult();
        _controlServerCts?.Dispose();
        _controlServerCts = null;
        _controlServer = null;

        _trayHost?.Dispose();
        _trayHost = null;

        if (_ownsMutex)
        {
            _singleInstanceMutex?.ReleaseMutex();
        }

        _singleInstanceMutex?.Dispose();
        _singleInstanceMutex = null;
        _ownsMutex = false;
    }

    private bool AcquireSingleInstance()
    {
        _singleInstanceMutex = new Mutex(true, TrayMutexName, out var createdNew);
        _ownsMutex = createdNew;
        if (!createdNew)
        {
            _singleInstanceMutex.Dispose();
            _singleInstanceMutex = null;
            return false;
        }

        return true;
    }

    private void ShowMainWindow()
    {
        _frontendActivationService.TryShowMainWindow();
    }

    private void OpenApprovals()
    {
        // Win32 balloon callbacks identify the icon, not an approval item. A
        // newer notification or a resolved approval must not supply a stale ID.
        _ = _logger.LogAsync("Opening approvals from tray notification.");
        _frontendActivationService.TryOpenApprovals(null);
    }

    private void RequestBackendShutdown()
    {
        if (_isClosing)
        {
            return;
        }

        _isClosing = true;

        _ = Task.Run(async () =>
        {
            try
            {
                // Exiting from the tray should feel like exiting the whole app, so
                // the UI is asked to close before the backend shutdown request runs.
                _frontendActivationService.TryShutdownFrontend();
                await Task.Delay(500);
                await _backendPipeClient.RequestBackendShutdownAsync(CancellationToken.None);
            }
            catch (Exception ex)
            {
                await _logger.LogAsync(RuntimeLogLevel.Error, $"Failed to request backend shutdown from tray host: {ex.Message}");
            }
            finally
            {
                _trayHost?.RequestClose();
            }
        });
    }

    private void OnNotificationReceived(object? sender, BackendNotification notification)
    {
        if (notification.Kind == PipeNotificationKind.InterceptionSettingsChanged)
        {
            _trayHost?.InvalidateInterceptionSettings();
            return;
        }
        if (notification.Kind == PipeNotificationKind.OpenWithChanged)
        {
            if (notification.OpenWithPendingCount is not > 0
                || !string.Equals(notification.UserSid, System.Security.Principal.WindowsIdentity.GetCurrent().User?.Value,
                    StringComparison.OrdinalIgnoreCase)) return;
            _ = _logger.LogAsync($"OpenWithApprovalNotificationReceived: PendingCount={notification.OpenWithPendingCount}, Path={notification.SpecialItem?.Metadata.GetValueOrDefault("AppRegistryPath")}.");
            _trayHost?.ShowNotification(_localization.Translate("Tray.OpenWithTitle"),
                _localization.Translate("Tray.OpenWithMessage"));
            return;
        }
        if (notification.Kind == PipeNotificationKind.ServiceStopping)
        {
            _trayHost?.RequestClose();
            return;
        }

        if (notification.Kind != PipeNotificationKind.ItemDetected || notification.Item is null)
        {
            return;
        }

        _ = _logger.LogAsync($"Approval notification received for item {notification.Item.Id} ({notification.Item.DisplayName}).");

        var title = _localization.Translate("Tray.PendingApprovalTitle");
        var message = _localization.Format("Tray.PendingApprovalMessage", notification.Item.DisplayName);

        _trayHost?.ShowNotification(title, message);
    }

    private void OnBackendUnavailable(object? sender, EventArgs e)
    {
        _ = _logger.LogAsync(RuntimeLogLevel.Warning, "Backend became unavailable while tray host stays alive.");
    }

    private static string? ResolveTrayIconPath()
    {
        var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico");
        return File.Exists(iconPath) ? iconPath : null;
    }

    private Task<TrayHostControlResponse> HandleTrayControlRequestAsync(TrayHostControlRequest request)
    {
        if (request.Command == TrayHostControlCommand.Exit)
        {
            _trayHost?.RequestClose();
        }
        else if (request.Command == TrayHostControlCommand.ReloadLocalization)
        {
            ReloadLocalization();
        }
        else if (request is { Command: TrayHostControlCommand.SetLogLevel, LogLevel: not null })
        {
            _logger.Configure(request.LogLevel.Value);
            _ = _logger.LogAsync($"Tray host log level set to {request.LogLevel.Value}.");
        }
        else if (request is { Command: TrayHostControlCommand.SetTrayIconVisibility, ShowTrayIcon: not null })
        {
            _trayHost?.SetTrayIconVisible(request.ShowTrayIcon.Value);
            _ = _logger.LogAsync($"Tray icon visibility set to {request.ShowTrayIcon.Value}.");
        }

        return Task.FromResult(new TrayHostControlResponse
        {
            Success = true,
            Message = "Tray host command applied."
        });
    }

    private void ReloadLocalization()
    {
        _localization.Reload();
        _trayHost?.UpdateLocalization();
    }
}
