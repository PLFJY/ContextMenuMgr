using System.Windows;
using System.Windows.Threading;
using ContextMenuMgr.Contracts;
using ContextMenuMgr.Frontend.Services;
using ContextMenuMgr.Frontend.ViewModels;
using ContextMenuMgr.Frontend.Views.Pages;
using Microsoft.Extensions.DependencyInjection;

namespace ContextMenuMgr.Frontend;

/// <summary>
/// Represents the app.
/// </summary>
public partial class App : Application
{
#if CONTEXTMENUMGR_IN_PROCESS
    private const string SingleInstanceMutexName = @"Global\PLFJY.ContextMenuManagerPlus.InProcess.SingleInstance";
#else
    private const string SingleInstanceMutexName = @"Global\PLFJY.ContextMenuManagerPlus.SingleInstance";
#endif
    private const string ProtocolScheme = "contextmenumgrplus";

    private ServiceProvider? _serviceProvider;
    private FrontendControlServer? _controlServer;
    private CancellationTokenSource? _controlServerCts;
    private Mutex? _singleInstanceMutex;
    private bool _ownsSingleInstanceMutex;
    private MainWindow? _mainWindow;
    private ShellViewModel? _shellViewModel;
    private LocalizationService? _localization;
    private FrontendNavigationState? _navigationState;
    private TrayHostProcessService? _trayHostProcessService;
    private FrontendSettingsService? _frontendSettingsService;
    private bool _isShuttingDown;
#if CONTEXTMENUMGR_IN_PROCESS
    private static volatile bool _portableDataWritable;
    private Task? _localBackendDisposal = Task.CompletedTask;
#endif

    // The most recent entry request had no explicit target page, so the default landing
    // page still applies once the asynchronously loaded approval queue is available.
    private bool _lastEntryRequestWasDefault;

    /// <summary>
    /// Gets or sets the startup Arguments.
    /// </summary>
    public string[] StartupArguments { get; private set; } = [];

    public T? TryGetService<T>() where T : class => _serviceProvider?.GetService<T>();

    protected override async void OnStartup(StartupEventArgs e)
    {
        RegisterGlobalExceptionHandlers();
        StartupArguments = e.Args ?? [];

#if !CONTEXTMENUMGR_IN_PROCESS
        if (StartupArguments is [DesktopUserIdentity.RegistryEditorSwitch, ..])
        {
            Shutdown(DesktopUserIdentity.LaunchRegistryEditor(StartupArguments));
            return;
        }
#endif
        var initialRequest = ParseFrontendControlRequest(StartupArguments);
        try
        {
            if (!InitializeSingleInstance(initialRequest))
            {
                Shutdown(0);
                return;
            }

#if CONTEXTMENUMGR_IN_PROCESS
            // Data ownership checks and interactive identity binding happen only
            // after this process owns the Portable instance, before writable DI.
            if (!await InProcessBootstrap.TryPrepareAsync(ConfirmPortableServiceStop, RetryPortableServiceStop, ConfirmPortableApprovalConversion))
            {
                Shutdown(0);
                return;
            }
            _portableDataWritable = true;
#endif
            RuntimeLogFiles.RecoverEmergency("frontend-crash.log");

            FrontendDebugLog.StartSession("App startup");
            _serviceProvider = BuildServiceProvider();
            var settingsService = _serviceProvider.GetRequiredService<FrontendSettingsService>();
            _frontendSettingsService = settingsService;
            if (RuntimePaths.PackageKind == RuntimePackageKind.Portable) settingsService.EnsureInitialSettingsPersisted();
            _localization = _serviceProvider.GetRequiredService<LocalizationService>();
            _navigationState = _serviceProvider.GetRequiredService<FrontendNavigationState>();
            _navigationState.OpenWithRequested += OnOpenWithRequested;
            _navigationState.ApprovalsRequested += OnApprovalsRequested;
            _trayHostProcessService = _serviceProvider.GetRequiredService<TrayHostProcessService>();

            FrontendDebugLog.Configure(settingsService.Current.LogLevel);
            _localization.ApplyPersistedLanguage();


#if !CONTEXTMENUMGR_IN_PROCESS
            _controlServerCts = new CancellationTokenSource();
            _controlServer = new FrontendControlServer(HandleFrontendControlRequestAsync);
            _controlServer.Start(_controlServerCts.Token);
#endif

            // Closed, rather than Closing, establishes that the close was not
            // cancelled. Keep IPC alive while the bounded lifecycle work runs.
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            ShowMainWindow(initialRequest, forceActivate: true);
        }
        catch (Exception ex)
        {
            _isShuttingDown = true;
#if !CONTEXTMENUMGR_IN_PROCESS
            FrontendDebugLog.Error("App", ex, "Fatal error while bootstrapping frontend.");
#endif
            await PresentFatalAsync("Startup", ex);
            Shutdown(-1);
            return;
        }

        base.OnStartup(e);
    }

#if CONTEXTMENUMGR_IN_PROCESS
    private static Task<bool> ConfirmPortableServiceStop()
        => FrontendMessageBox.ShowConfirmAsync(FrontendMessageBox.Translate("PortableServiceStopPrompt"),
            FrontendMessageBox.Translate("PortableStartupDialogTitle"));

    private static Task<bool> RetryPortableServiceStop(Exception error)
    {
        System.Diagnostics.Trace.TraceError("PortableServiceStop: {0}", error);
        return FrontendMessageBox.ShowConfirmAsync(FrontendMessageBox.Translate("PortableServiceStopRetry"),
            FrontendMessageBox.Translate("PortableStartupDialogTitle"), FrontendMessageBox.Translate("DialogRetry"));
    }

    private static Task<bool> ConfirmPortableApprovalConversion(int count)
        => FrontendMessageBox.ShowConfirmAsync(string.Format(System.Globalization.CultureInfo.CurrentUICulture,
            FrontendMessageBox.Translate("PortableApprovalMigrationPrompt"), count),
            FrontendMessageBox.Translate("PortableStartupDialogTitle"));
#endif

    private void OnOpenWithRequested(object? sender, EventArgs e) => _mainWindow?.NavigateTo(typeof(OpenWithPage));
    private void OnApprovalsRequested(object? sender, EventArgs e) => _mainWindow?.NavigateTo(typeof(ApprovalsPage));

    protected override void OnExit(ExitEventArgs e)
    {
        _isShuttingDown = true;
        try
        {
            _controlServerCts?.Cancel();
            _controlServer?.DisposeAsync().AsTask().Wait(TimeSpan.FromSeconds(1));
            _shellViewModel?.Dispose();
#if CONTEXTMENUMGR_IN_PROCESS
            if (_serviceProvider is not null)
            {
                _localBackendDisposal = null;
                _localBackendDisposal = _serviceProvider.DisposeAsync().AsTask();
                _localBackendDisposal.Wait(TimeSpan.FromSeconds(1));
            }
#else
            _serviceProvider?.DisposeAsync().AsTask().Wait(TimeSpan.FromSeconds(1));
#endif
        }
        catch (Exception ex)
        {
#if CONTEXTMENUMGR_IN_PROCESS
            if (_portableDataWritable)
#endif
                FrontendDebugLog.Error("App", ex, "Failed to dispose frontend resources during shutdown.");
        }
        finally
        {
            _controlServerCts?.Dispose();
            _controlServerCts = null;
            _controlServer = null;
            _shellViewModel = null;
            _mainWindow = null;
            _localization = null;
            if (_navigationState is not null)
            {
                _navigationState.OpenWithRequested -= OnOpenWithRequested;
                _navigationState.ApprovalsRequested -= OnApprovalsRequested;
            }
            _navigationState = null;
            _trayHostProcessService = null;
            _frontendSettingsService = null;
            _serviceProvider = null;
            if (_ownsSingleInstanceMutex)
            {
                try
                {
#if CONTEXTMENUMGR_IN_PROCESS
                    if (_portableDataWritable)
#endif
                        FrontendDebugLog.EndSession(e.ApplicationExitCode == 0);
                }
                finally
                {
#if CONTEXTMENUMGR_IN_PROCESS
                    _portableDataWritable = false;
                    // In-flight operations still need the interactive user
                    // token if disposal has not finished.
                    if (_localBackendDisposal?.IsCompletedSuccessfully == true)
                        InProcessBootstrap.Release();
#endif
                    _singleInstanceMutex?.ReleaseMutex();
                }
            }

            _singleInstanceMutex?.Dispose();
            _singleInstanceMutex = null;
            _ownsSingleInstanceMutex = false;
        }

        base.OnExit(e);
    }

    private bool InitializeSingleInstance(FrontendControlRequest initialRequest)
    {
        _singleInstanceMutex = new Mutex(initiallyOwned: true, SingleInstanceMutexName, out var createdNew);
        if (createdNew)
        {
            _ownsSingleInstanceMutex = true;
            return true;
        }

#if CONTEXTMENUMGR_IN_PROCESS
        // The elevated In-process host intentionally has no FrontendControlServer.
        // Never probe the Service host's pipe: a coexisting Service frontend must
        // not receive activation requests from a Portable process.
        try
        {
            if (_singleInstanceMutex.WaitOne(0))
            {
                _ownsSingleInstanceMutex = true;
                return true;
            }
        }
        catch (AbandonedMutexException)
        {
            _ownsSingleInstanceMutex = true;
            return true;
        }

        _singleInstanceMutex.Dispose();
        _singleInstanceMutex = null;
        return false;
#else
        var attemptCount = 0;
        if (FrontendControlClient
            .TrySendWithStartupRetryAsync(
                initialRequest,
                CancellationToken.None,
                (attempt, _) => attemptCount = attempt)
            .GetAwaiter()
            .GetResult())
        {
            FrontendDebugLog.Operation(
                "App",
                $"Secondary frontend activation succeeded. PID={Environment.ProcessId}, Command={initialRequest.Command}, Attempts={attemptCount}.");
            _singleInstanceMutex.Dispose();
            _singleInstanceMutex = null;
            return false;
        }

        try
        {
            if (_singleInstanceMutex.WaitOne(0))
            {
                _ownsSingleInstanceMutex = true;
                FrontendDebugLog.Operation(
                    "App",
                    $"Acquired released single-instance mutex after activation retry. PID={Environment.ProcessId}, Attempts={attemptCount}.");
                return true;
            }
        }
        catch (AbandonedMutexException)
        {
            _ownsSingleInstanceMutex = true;
            FrontendDebugLog.Operation(
                "App",
                $"Acquired abandoned single-instance mutex after activation retry. PID={Environment.ProcessId}, Attempts={attemptCount}.");
            return true;
        }

        _singleInstanceMutex.Dispose();
        _singleInstanceMutex = null;
        FrontendDebugLog.Warning(
            "App",
            $"Secondary frontend activation startup grace exhausted. PID={Environment.ProcessId}, Attempts={attemptCount}; existing mutex remains owned, so no stale-process termination was attempted.");
        return false;
#endif
    }

    private static FrontendControlRequest ParseFrontendControlRequest(string[] args)
    {
        var protocolRequest = TryParseProtocolActivationRequest(args);
        if (protocolRequest is not null)
        {
            return protocolRequest;
        }

        var focusItemId = GetArgumentValue(args, "--focus-item");
        if (args.Any(static arg => string.Equals(arg, "--open-openwith", StringComparison.OrdinalIgnoreCase)))
            return new FrontendControlRequest { Command = FrontendControlCommand.OpenWith };
        if (args.Any(static arg => string.Equals(arg, "--open-approvals", StringComparison.OrdinalIgnoreCase)))
        {
            return new FrontendControlRequest
            {
                Command = FrontendControlCommand.OpenApprovals,
                FocusItemId = focusItemId
            };
        }

        return new FrontendControlRequest
        {
            Command = FrontendControlCommand.ShowMainWindow,
            FocusItemId = focusItemId
        };
    }

    private static string? GetArgumentValue(IReadOnlyList<string> args, string argumentName)
    {
        for (var i = 0; i < args.Count - 1; i++)
        {
            if (string.Equals(args[i], argumentName, StringComparison.OrdinalIgnoreCase))
            {
                return args[i + 1];
            }
        }

        return null;
    }

    private static FrontendControlRequest? TryParseProtocolActivationRequest(IReadOnlyList<string> args)
    {
        foreach (var argument in args)
        {
            if (string.IsNullOrWhiteSpace(argument)
                || !Uri.TryCreate(argument, UriKind.Absolute, out var uri)
                || !string.Equals(uri.Scheme, ProtocolScheme, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var command = string.IsNullOrWhiteSpace(uri.Host)
                ? uri.AbsolutePath.Trim('/')
                : uri.Host;

            if (string.Equals(command, "open-approvals", StringComparison.OrdinalIgnoreCase))
            {
                return new FrontendControlRequest
                {
                    Command = FrontendControlCommand.OpenApprovals,
                    FocusItemId = GetQueryValue(uri.Query, "itemId")
                };
            }
        }

        return null;
    }

    private static string? GetQueryValue(string query, string name)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return null;
        }

        var trimmedQuery = query[0] == '?' ? query[1..] : query;
        foreach (var pair in trimmedQuery.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = pair.Split('=', 2);
            var key = Uri.UnescapeDataString(parts[0].Replace("+", " "));
            if (!string.Equals(key, name, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            return parts.Length > 1
                ? Uri.UnescapeDataString(parts[1].Replace("+", " "))
                : string.Empty;
        }

        return null;
    }

    private async Task<FrontendControlResponse> HandleFrontendControlRequestAsync(FrontendControlRequest request)
    {
        try
        {
            await Dispatcher.InvokeAsync(() =>
            {
                switch (request.Command)
                {
                    case FrontendControlCommand.ShowMainWindow:
                        ShowMainWindow(request, forceActivate: true);
                        break;
                    case FrontendControlCommand.OpenApprovals:
                    case FrontendControlCommand.OpenWith:
                        ShowMainWindow(request, forceActivate: true);
                        break;
                    case FrontendControlCommand.Shutdown:
                        ShutdownFrontend();
                        break;
                }
            });

            return new FrontendControlResponse
            {
                Success = true,
                Message = "Frontend command applied."
            };
        }
        catch (Exception ex)
        {
            FrontendDebugLog.Error("App", ex, $"Failed to handle frontend control command {request.Command}.");
            return new FrontendControlResponse
            {
                Success = false,
                Message = ex.Message
            };
        }
    }

    private void ShowMainWindow(FrontendControlRequest request, bool forceActivate)
    {
        if (_serviceProvider is null || _isShuttingDown)
        {
            return;
        }

        ShellViewModel? createdShell = null;
        _lastEntryRequestWasDefault = request.Command is not (FrontendControlCommand.OpenApprovals or FrontendControlCommand.OpenWith);
        if (_mainWindow is null)
        {
            _mainWindow = _serviceProvider.GetRequiredService<MainWindow>();
            _mainWindow.Closed += OnMainWindowClosed;
            _mainWindow.Closing += OnMainWindowClosing;
            _serviceProvider.GetRequiredService<FrontendThemeService>().Initialize(_mainWindow);
            _mainWindow.Show();
            _mainWindow.ShowInTaskbar = true;

            _shellViewModel = _mainWindow.DataContext as ShellViewModel;
            createdShell = _shellViewModel;
        }

        if (request.Command == FrontendControlCommand.OpenApprovals)
        {
            _navigationState?.RequestApprovals(request.FocusItemId);
            _mainWindow.NavigateTo(typeof(ApprovalsPage));
        }
        else if (request.Command == FrontendControlCommand.OpenWith)
        {
            _navigationState?.ClearFocusItem();
            _mainWindow.NavigateTo(typeof(OpenWithPage));
        }
        else
        {
            _navigationState?.ClearFocusItem();
            _mainWindow.NavigateTo(_shellViewModel?.HasPendingApprovals == true
                ? typeof(ApprovalsPage)
                : typeof(FileContextMenuPage));
        }

        // Start initialization only after this call has chosen the entry page, so its awaited
        // continuation can never race the navigation above.
        if (createdShell is not null)
        {
            _ = InitializeShellAndApplyDefaultLandingAsync(createdShell);
        }

        if (_mainWindow.WindowState == WindowState.Minimized)
        {
            SystemCommands.RestoreWindow(_mainWindow);
        }

        if (!_mainWindow.IsVisible)
        {
            _mainWindow.Show();
        }

        if (forceActivate)
        {
            _mainWindow.BringToForeground();
        }
        else
        {
            _mainWindow.Activate();
        }
    }

    // The approval queue is loaded asynchronously after the window is shown, so a default entry
    // only learns whether anything is pending once initialization finishes. Redirect then, but
    // never over an explicit channel or a page the user already navigated to.
    private async Task InitializeShellAndApplyDefaultLandingAsync(ShellViewModel shell)
    {
        try
        {
            await shell.InitializeAsync(suppressBootstrapPrompt: false);
            if (_isShuttingDown
                || _shellViewModel != shell
                || _mainWindow is null
                || !_lastEntryRequestWasDefault
                || !shell.HasPendingApprovals
                || !_mainWindow.IsShowingPage(typeof(FileContextMenuPage)))
            {
                return;
            }

            _mainWindow.NavigateTo(typeof(ApprovalsPage));
        }
        catch (Exception ex)
        {
            FrontendDebugLog.Error("App", ex, "Failed to initialize the shell or apply the default landing page.");
        }
    }

    private void ShutdownFrontend()
    {
        _isShuttingDown = true;
        Shutdown();
    }

    private async void OnMainWindowClosed(object? sender, EventArgs e)
    {
        var normalClose = !_isShuttingDown && _ownsSingleInstanceMutex;
        _isShuttingDown = true;
        if (_mainWindow is not null)
        {
            _mainWindow.Closed -= OnMainWindowClosed;
            _mainWindow.Closing -= OnMainWindowClosing;
        }

        _mainWindow = null;
        var shellViewModel = _shellViewModel;
        _shellViewModel = null;
        if (!normalClose) return;
#if CONTEXTMENUMGR_IN_PROCESS
        try
        {
            shellViewModel?.Dispose();
            var serviceProvider = _serviceProvider;
            _serviceProvider = null;
            if (serviceProvider is not null)
            {
                _localBackendDisposal = null;
                var disposal = _localBackendDisposal = serviceProvider.DisposeAsync().AsTask();
                try
                {
                    await disposal.WaitAsync(TimeSpan.FromSeconds(15));
                }
                catch (TimeoutException)
                {
                    FrontendDebugLog.Warning("App", "In-process shutdown exceeded 15 seconds. An admitted operation may not have reached a confirmed terminal state before process exit.");
                    _ = disposal.ContinueWith(
                        task => FrontendDebugLog.Error("App", task.Exception!, "In-process resource disposal failed after the shutdown deadline."),
                        CancellationToken.None,
                        TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                        TaskScheduler.Default);
                }
            }
        }
        catch (Exception ex)
        {
            FrontendDebugLog.Error("App", ex, "In-process shutdown failed before all resources were released.");
        }
        finally
        {
            Shutdown();
        }
        return;
#else
        try
        {
            var actions = FrontendCloseLifecyclePolicy.Evaluate(_frontendSettingsService?.Current.KeepBackgroundAfterClose ?? true);
            await ShutdownBackgroundRuntimeOnCloseAsync(actions);
        }
        catch (Exception ex) { FrontendDebugLog.Error("App", ex, "Normal exit lifecycle failed."); }
        finally { Shutdown(); }
#endif
    }

    private void OnMainWindowClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (!_isShuttingDown && _frontendSettingsService?.IsLifecycleTransitionInProgress == true)
            e.Cancel = true;
    }

    private async Task ShutdownBackgroundRuntimeOnCloseAsync(FrontendCloseActions actions)
    {
        var portable = RuntimePaths.PackageKind == RuntimePackageKind.Portable;
        async Task ExitTrayAsync()
        {
            if (!actions.RequestTrayHostExit || _trayHostProcessService is null) return;
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(800));
                if (portable) await _trayHostProcessService.RequestExitAndWaitAsync(cts.Token);
                else await _trayHostProcessService.RequestExitAsync(cts.Token);
            }
            catch (Exception ex) { FrontendDebugLog.Warning("App", $"TrayHost exit not verified: {ex.Message}"); }
        }
        async Task ExitBackendAsync()
        {
            if (!actions.RequestBackendShutdown || _serviceProvider?.GetService<IBackendClient>() is not { } backendClient) return;
            try
            {
                using var cts = new CancellationTokenSource(portable ? TimeSpan.FromSeconds(3) : TimeSpan.FromMilliseconds(800));
                if (portable)
                    await backendClient.RequestPortableExitAsync(cts.Token);
                else
                    await backendClient.RequestShutdownAsync(cts.Token);
            }
            catch (Exception ex) { FrontendDebugLog.Warning("App", $"Backend exit not acknowledged: {ex.Message}"); }
        }
        if (portable) { await ExitTrayAsync(); await ExitBackendAsync(); }
        else { await ExitBackendAsync(); await ExitTrayAsync(); }
    }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        base.OnSessionEnding(e);
        if (!e.Cancel) _isShuttingDown = true;
    }

    private void RegisterGlobalExceptionHandlers()
    {
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnCurrentDomainUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;
    }

    private int _fatalDialogActive;

    private async void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        e.Handled = true;
        if (Volatile.Read(ref _fatalDialogActive) != 0)
        {
            WriteLog($"Recursive dispatcher failure: {e.Exception}");
            return;
        }
        _isShuttingDown = true;
        await PresentFatalAsync("DispatcherUnhandledException", e.Exception);
        Shutdown(-1);
    }

    private void OnCurrentDomainUnhandledException(object? sender, UnhandledExceptionEventArgs e)
    {
        // The CLR may be terminating this thread/process; do not block it on a dispatcher
        // which may be failing. Trace/emergency diagnostics remain available.
        WriteLog($"AppDomainUnhandledException (Terminating={e.IsTerminating}): {e.ExceptionObject}");
        if (!e.IsTerminating && !Dispatcher.HasShutdownStarted)
            Dispatcher.BeginInvoke(async () => await PresentFatalAsync("AppDomainUnhandledException", e.ExceptionObject as Exception));
    }

    private void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        WriteLog($"UnobservedTaskException: {e.Exception}");
        e.SetObserved(); // Unobserved task failures do not establish a fatal application failure.
    }

    private async Task PresentFatalAsync(string source, Exception? exception)
    {
        WriteLog($"{source}: {exception}");
        if (Interlocked.CompareExchange(ref _fatalDialogActive, 1, 0) != 0) return;
        try
        {
            if (Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished) return;
            if (!Dispatcher.CheckAccess())
            {
                await Dispatcher.InvokeAsync(() => ShowFatalDialogAsync(source, exception)).Task.Unwrap();
                return;
            }
            await ShowFatalDialogAsync(source, exception);
        }
        catch (Exception dialogError)
        {
            // WPF/resources may themselves be damaged; never recurse into another dialog.
            System.Diagnostics.Trace.TraceError("Fatal dialog unavailable: {0}", dialogError);
        }
        finally { Interlocked.Exchange(ref _fatalDialogActive, 0); }
    }

    private Task ShowFatalDialogAsync(string source, Exception? exception)
    {
        var key = source == "Startup" ? "StartupFailureText" : "FatalFailureText";
        if (exception is DesktopIdentityException) key = "DesktopIdentityFailureText";
        if (exception is PortableDataValidationException) key = "PortableDataFailureText";
        return FrontendMessageBox.ShowDiagnosticAsync(FrontendMessageBox.Translate(key),
            FrontendMessageBox.Translate(key == "DesktopIdentityFailureText" ? "DesktopIdentityFailureTitle" : "StartupFailureTitle"),
            $"{source}: {exception}");
    }

    private static void WriteLog(string text)
    {
#if CONTEXTMENUMGR_IN_PROCESS
        if (!_portableDataWritable)
        {
            System.Diagnostics.Trace.TraceError(text);
            return;
        }
#endif
        RuntimeLogFiles.WriteEmergency("frontend-crash.log", $"[PID={Environment.ProcessId}] {text}");
    }
}
