using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ContextMenuMgr.Contracts;
using ContextMenuMgr.Frontend.Services;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Markup;
using System.Windows.Media;
using Wpf.Ui.Appearance;

namespace ContextMenuMgr.Frontend.ViewModels;

/// <summary>
/// Represents the settings Page View Model.
/// </summary>
public partial class SettingsPageViewModel : ObservableObject, IDisposable
{
    private readonly FrontendSettingsService _settingsService;
    private readonly FrontendStartupService _startupService;
    private readonly TrayHostProcessService _trayHostProcessService;
    private readonly ContextMenuWorkspaceService _workspace;
    private readonly LocalizationService _localization;
    private readonly FrontendThemeService _themeService;
    private readonly ContextMenuItemActionsService _actionsService;
    private readonly ExplorerRestartStateService _explorerRestartState;
    private readonly PortablePackageTrustService _portablePackageTrustService;
    private readonly SemaphoreSlim _interceptionSettingGate = new(1, 1);
    private InterceptionSettings _interceptionSettings = new();

    [ObservableProperty]
    public partial bool IsInterceptionSettingsEnabled { get; private set; }

    public bool IsInterceptionSettingsVisible => IsServiceHosting && !IsPortablePackage;
    public bool InterceptNewMenuItems => _interceptionSettings.NewMenuItems;
    public bool InterceptOpenWith => _interceptionSettings.OpenWith;
    public bool InterceptWpsOpenWith => _interceptionSettings.WpsOpenWith;
    public string InterceptNewMenuItemsLabel => _localization.Translate("Settings.InterceptNewMenuItems");
    public string InterceptNewMenuItemsDescription => _localization.Translate("Settings.InterceptNewMenuItems.Description");
    public string InterceptOpenWithLabel => _localization.Translate("Settings.InterceptOpenWith");
    public string InterceptOpenWithDescription => _localization.Translate("Settings.InterceptOpenWith.Description");
    public string InterceptWpsOpenWithLabel => _localization.Translate("Settings.InterceptWpsOpenWith");
    public string InterceptWpsOpenWithDescription => _localization.Translate("Settings.InterceptWpsOpenWith.Description");

    private bool _suppressProtectionSync;
    private bool _suppressTrayIconSync;
    private bool _suppressWin11ContextMenuSync;
    private bool _win11SettingStateKnown;
    private readonly SemaphoreSlim _win11SettingGate = new(1, 1);
    private readonly SemaphoreSlim _registryProtectionSettingGate = new(1, 1);

    [ObservableProperty]
    public partial bool IsRegistryProtectionBusy { get; private set; }

    public RegistryProtectionState ObservedRegistryProtectionState { get; private set; } = RegistryProtectionState.Unknown;

    public bool IsRegistryProtectionToggleVisible => ObservedRegistryProtectionState is
        RegistryProtectionState.Disabled or RegistryProtectionState.Enabled;

    public bool IsRegistryProtectionRecoveryVisible => ObservedRegistryProtectionState is
        RegistryProtectionState.Partial or RegistryProtectionState.Unknown;

    public bool IsRegistryProtectionInteractionEnabled => _workspace.IsBackendReady && !IsRegistryProtectionBusy;

    public string RegistryProtectionStateText => _localization.Translate(ObservedRegistryProtectionState switch
    {
        RegistryProtectionState.Disabled => "RegistryProtectionState.Disabled",
        RegistryProtectionState.Partial => "RegistryProtectionState.Partial",
        RegistryProtectionState.Enabled => "RegistryProtectionState.Enabled",
        _ => "RegistryProtectionState.Unknown"
    });

    public string RegistryProtectionEnableText => _localization.Translate("RegistryProtection.Enable");

    public string RegistryProtectionDisableText => _localization.Translate("RegistryProtection.Disable");


    [ObservableProperty]
    public partial bool IsWin11ContextMenuSettingEnabled { get; set; }
    private bool _suppressThemeSync;
    private bool _pendingRegistryProtectionEnable;
    private bool _lifecycleStateUncertain;
    private bool _initializingSettings = true;
    private bool _initialSettingsLoadInProgress;
    private bool _disposed;

    /// <summary>
    /// Initializes a new instance of the <see cref="SettingsPageViewModel"/> class.
    /// </summary>
    public SettingsPageViewModel(
        FrontendSettingsService settingsService,
        FrontendStartupService startupService,
        TrayHostProcessService trayHostProcessService,
        ContextMenuWorkspaceService workspace,
        LocalizationService localization,
        FrontendThemeService themeService,
        ContextMenuItemActionsService actionsService,
        ExplorerRestartStateService explorerRestartState,
        PortablePackageTrustService portablePackageTrustService)
    {
        _settingsService = settingsService;
        _startupService = startupService;
        _trayHostProcessService = trayHostProcessService;
        _workspace = workspace;
        _localization = localization;
        _themeService = themeService;
        _actionsService = actionsService;
        _explorerRestartState = explorerRestartState;
        _portablePackageTrustService = portablePackageTrustService;

        AvailableLanguages =
        [
            new LanguageOptionViewModel(AppLanguageOption.System, localization),
            new LanguageOptionViewModel(AppLanguageOption.ChineseSimplified, localization),
            new LanguageOptionViewModel(AppLanguageOption.ChineseTraditionalTaiwan, localization),
            new LanguageOptionViewModel(AppLanguageOption.EnglishUnitedStates, localization)
        ];

        AvailableThemes =
        [
            new ThemeOptionViewModel(AppThemeOption.System, localization),
            new ThemeOptionViewModel(AppThemeOption.Light, localization),
            new ThemeOptionViewModel(AppThemeOption.Dark, localization)
        ];

        AvailableLogLevels =
        [
            new LogLevelOptionViewModel(AppLogLevel.Information, localization),
            new LogLevelOptionViewModel(AppLogLevel.Warning, localization),
            new LogLevelOptionViewModel(AppLogLevel.Error, localization)
        ];

        SelectedLanguage = AvailableLanguages.FirstOrDefault(item => item.Option == _localization.SelectedLanguage) ?? AvailableLanguages[0];
        SelectedTheme = AvailableThemes.FirstOrDefault(item => item.Option == _themeService.GetThemePreference()) ?? AvailableThemes[0];
        SelectedLogLevel = AvailableLogLevels.FirstOrDefault(item => item.Option == _settingsService.Current.LogLevel) ?? AvailableLogLevels[1];

        // Initialize with default values to avoid blocking UI thread
        AutoStartOnLogin = false;
        RemovePortableServiceOnExit = IsPortablePackage && _settingsService.Current.RemovePortableServiceOnExit;
        ShowTrayIcon = _settingsService.Current.ShowTrayIcon;
        KeepBackgroundAfterClose = _settingsService.Current.KeepBackgroundAfterClose;
        LockNewContextMenuItems = _settingsService.Current.LockNewContextMenuItems;
        Win11ModernContextMenuDisabled = IsWin11ModernContextMenuSupported
            && _settingsService.Current.Win11ModernContextMenuDisabled;
        _initializingSettings = false;

        _localization.LanguageChanged += OnLanguageChanged;
        _themeService.ThemePreferenceChanged += OnThemePreferenceChanged;
        _workspace.PropertyChanged += OnWorkspacePropertyChanged;
        _workspace.InterceptionSettingsChanged += OnInterceptionSettingsChanged;
        ApplicationThemeManager.Changed += OnApplicationThemeChanged;
        RefreshLocalizedText();
        RefreshServiceState();

        // Backend settings wait for the workspace's verified Ping. Navigation
        // during UAC/bootstrap must not issue requests against an absent pipe.
        _ = LoadInitialSettingsAsync();
        _ = RefreshPortableRuntimeTrustWarningAsync();
    }

    /// <summary>
    /// Gets the available Languages.
    /// </summary>
    public ObservableCollection<LanguageOptionViewModel> AvailableLanguages { get; }

    /// <summary>
    /// Gets the available Themes.
    /// </summary>
    public ObservableCollection<ThemeOptionViewModel> AvailableThemes { get; }

    /// <summary>
    /// Gets the available Log Levels.
    /// </summary>
    public ObservableCollection<LogLevelOptionViewModel> AvailableLogLevels { get; }

    /// <summary>
    /// Gets or sets the selected Language.
    /// </summary>
    [ObservableProperty]
    public partial LanguageOptionViewModel? SelectedLanguage { get; set; }

    /// <summary>
    /// Gets or sets the selected Theme.
    /// </summary>
    [ObservableProperty]
    public partial ThemeOptionViewModel? SelectedTheme { get; set; }

    /// <summary>
    /// Gets or sets the selected Log Level.
    /// </summary>
    [ObservableProperty]
    public partial LogLevelOptionViewModel? SelectedLogLevel { get; set; }

    /// <summary>
    /// Gets or sets the auto Start On Login.
    /// </summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ToggleAutoStartOnLoginCommand), nameof(ToggleRemovePortableServiceOnExitCommand))]
    public partial bool AutoStartOnLogin { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ToggleAutoStartOnLoginCommand), nameof(ToggleRemovePortableServiceOnExitCommand))]
    public partial bool RemovePortableServiceOnExit { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ToggleAutoStartOnLoginCommand), nameof(ToggleRemovePortableServiceOnExitCommand))]
    public partial bool IsLifecycleSettingsEnabled { get; set; }

    public bool IsPortablePackage => RuntimePaths.PackageKind == RuntimePackageKind.Portable;

    public bool IsServiceHosting => !RuntimeHosting.IsInProcess;

    public string RemovePortableServiceOnExitLabel => _localization.Translate("Settings.RemovePortableServiceOnExit");
    public string RemovePortableServiceOnExitDescription => _localization.Translate("Settings.RemovePortableServiceOnExit.Description");

    /// <summary>
    /// Gets or sets whether the TrayHost notification-area icon is visible.
    /// </summary>
    [ObservableProperty]
    public partial bool ShowTrayIcon { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether background After Close.
    /// </summary>
    [ObservableProperty]
    public partial bool KeepBackgroundAfterClose { get; set; }

    /// <summary>
    /// Gets or sets the lock New Context Menu Items.
    /// </summary>
    [ObservableProperty]
    public partial bool LockNewContextMenuItems { get; set; }

    [ObservableProperty]
    public partial bool Win11ModernContextMenuDisabled { get; set; }

    public bool IsWin11ModernContextMenuSupported { get; } = OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000);

    /// <summary>
    /// Gets or sets a value indicating whether uninstall Flyout Open.
    /// </summary>
    [ObservableProperty]
    public partial bool IsUninstallFlyoutOpen { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether registry protection Warning Flyout Open.
    /// </summary>
    [ObservableProperty]
    public partial bool IsRegistryProtectionWarningFlyoutOpen { get; set; }

    /// <summary>
    /// Gets or sets the title.
    /// </summary>
    [ObservableProperty]
    public partial string Title { get; private set; } = string.Empty;

    /// <summary>
    /// Gets or sets the service State Text.
    /// </summary>
    [ObservableProperty]
    public partial string ServiceStateText { get; private set; } = string.Empty;

    public string LanguageLabel => _localization.Translate("LanguageLabel");

    public string ThemeLabel => _localization.Translate("ThemeLabel");

    public string LogLevelLabel => _localization.Translate("LogLevelLabel");

    public string StartupBehaviorTitle => _localization.Translate("StartupBehaviorTitle");

    public string AutoStartOnLoginLabel => _localization.Translate("Settings.StartWithWindows");

    public string AutoStartOnLoginDescription => _localization.Translate("Settings.StartWithWindows.Description");

    public string ShowTrayIconLabel => _localization.Translate("Settings.ShowTrayIcon");

    public string ShowTrayIconDescription => _localization.Translate("Settings.ShowTrayIcon.Description");

    public string KeepBackgroundAfterCloseLabel => _localization.Translate("Settings.KeepBackgroundAfterClose");

    public string KeepBackgroundAfterCloseDescription => _localization.Translate("Settings.KeepBackgroundAfterClose.Description");

    public string ProtectionTitle => _localization.Translate("ProtectionTitle");

    public string UtilitiesTitle => _localization.Translate("UtilitiesTitle");

    public string LockNewContextMenuItemsLabel => _localization.Translate("LockNewContextMenuItemsLabel");

    public string LockNewContextMenuItemsDescription => _localization.Translate("LockNewContextMenuItemsDescription");

    public string Win11ModernContextMenuDisabledLabel => _localization.Translate("Win11ModernContextMenuDisabledLabel");

    public string Win11ModernContextMenuDisabledDescription => _localization.Translate("Win11ModernContextMenuDisabledDescription");

    public string Win11ContextMenuSettingTitle => _localization.Translate("Win11ContextMenuSettingTitle");

    public string RegistryProtectionWarningTitle => _localization.Translate("RegistryProtectionWarningTitle");

    public string RegistryProtectionWarningText => _localization.Translate("RegistryProtectionWarningText");

    public string RegistryProtectionWarningConfirmText => _localization.Translate("DialogConfirm");

    public string RegistryProtectionWarningCloseText => _localization.Translate("DialogCancel");

    public string ServiceSettingsTitle => _localization.Translate("ServiceSettingsTitle");

    public string InstallOrRepairServiceText => _localization.Translate("InstallOrRepairService");

    public string ForceRepairServiceText => _localization.Translate("ForceRepairService");

    public string ForceRepairServiceTitle => _localization.Translate("ForceRepairServiceTitle");

    public string ForceRepairServicePrompt => _localization.Translate("ForceRepairServicePrompt");

    public string ServicePendingDeleteMessage => _localization.Translate("ServicePendingDeleteMessage");

    public string PortableRuntimeBlockedWarningTitle => _localization.Translate("PortableRuntimeBlockedWarningTitle");

    public string PortableRuntimeBlockedWarningText => _localization.Translate("PortableRuntimeBlockedWarningText");

    public string UnblockPortableFilesAndRetryText => _localization.Translate("UnblockPortableFilesAndRetry");

    public string UninstallServiceText => _localization.Translate("SettingsUninstallService");

    public string RefreshText => _localization.Translate("Refresh");

    public string RestartExplorerText => _localization.Translate("RestartExplorer");

    public string LocalFilesTitle => _localization.Translate("LocalFilesTitle");

    public string DebugToolsTitle => _localization.Translate("DebugToolsTitle");

    public string OpenLogsFolderText => _localization.Translate("OpenLogsFolder");

    public string OpenStateFolderText => _localization.Translate("OpenStateFolder");

    public string OpenConfigFolderText => _localization.Translate("OpenConfigFolder");

    public string ResetStateDatabaseText => _localization.Translate("ResetStateDatabase");

    public string ResetSettingsText => _localization.Translate("ResetSettings");

    public string ClearAllLogsText => _localization.Translate("ClearAllLogs");

    public string CancelText => _localization.Translate("DialogCancel");

    public string ConfirmUninstallText => _localization.Translate("SettingsUninstallService");

    public string UninstallFlyoutText => _localization.Translate("UninstallServicePrompt");

    public string RepositoryUrl => "https://github.com/PLFJY/ContextMenuMgr";

    public string LicenseText => "GPL v3.0 License";

    public string VersionLabel => "Version";

    public string VersionText => GetApplicationVersion();

    public bool IsPortableSingleFile => RuntimeHosting.IsInProcess &&
#if CONTEXTMENUMGR_PORTABLE_SINGLE_FILE
        true;
#else
        false;
#endif

    public string ThirdPartyNoticesText => "Licenses and notices";

    [RelayCommand]
    private void ShowThirdPartyNotices()
    {
        var assembly = typeof(SettingsPageViewModel).Assembly;
        using var licenseStream = assembly.GetManifestResourceStream("ContextMenuMgr.Frontend.Notices.GPL-3.0-only.txt");
        using var noticeStream = assembly.GetManifestResourceStream("ContextMenuMgr.Frontend.Notices.nlohmann-json-LICENSE.MIT");
        if (licenseStream is null || noticeStream is null)
        {
            MessageBox.Show("An embedded license or third-party notice is unavailable in this build.",
                "Licenses and notices", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        using var licenseReader = new StreamReader(licenseStream);
        using var noticeReader = new StreamReader(noticeStream);
        var licenseContents = $"Context Menu Manager Plus — GPL-3.0-only{Environment.NewLine}{Environment.NewLine}"
            + licenseReader.ReadToEnd()
            + $"{Environment.NewLine}{Environment.NewLine}nlohmann/json — MIT{Environment.NewLine}{Environment.NewLine}"
            + noticeReader.ReadToEnd();
        var textBox = new System.Windows.Controls.TextBox
        {
            Text = licenseContents,
            IsReadOnly = true,
            TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = System.Windows.Controls.ScrollBarVisibility.Auto,
            Margin = new Thickness(12)
        };
        var window = new Window
        {
            Title = "Licenses and notices",
            Width = 620,
            Height = 480,
            Owner = Application.Current.MainWindow,
            Content = textBox,
            WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        window.ShowDialog();
    }

    [ObservableProperty]
    public partial bool IsPortableRuntimeBlockedWarningVisible { get; private set; }

    [ObservableProperty]
    public partial string PortableRuntimeBlockedFilesText { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsPortableRuntimeUnblockInProgress { get; private set; }

    partial void OnSelectedLanguageChanged(LanguageOptionViewModel? value)
    {
        if (!_initializingSettings && value is not null)
        {
            _localization.SelectedLanguage = value.Option;
            if (_workspace.IsBackendReady) _ = NotifyTrayHostLocalizationChangedAsync();
        }
    }

    partial void OnSelectedThemeChanged(ThemeOptionViewModel? value)
    {
        if (_initializingSettings || _suppressThemeSync)
        {
            return;
        }

        if (value is not null)
        {
            _themeService.SetThemePreference(value.Option);
        }
    }

    partial void OnSelectedLogLevelChanged(LogLevelOptionViewModel? value)
    {
        if (_initializingSettings || value is null)
        {
            return;
        }

        _settingsService.UpdateLogLevel(value.Option);
        FrontendDebugLog.Configure(value.Option);
        if (_workspace.IsBackendReady)
        {
            _ = _workspace.SyncBackendLogLevelAsync();
            _ = _workspace.SyncTrayHostLogLevelAsync();
        }
    }

    private bool CanToggleAutoStartOnLogin() => IsLifecycleSettingsEnabled
        && (AutoStartOnLogin || !IsPortablePackage || !RemovePortableServiceOnExit);

    private bool CanToggleRemovePortableServiceOnExit() => IsLifecycleSettingsEnabled && IsPortablePackage
        && (RemovePortableServiceOnExit || !AutoStartOnLogin);

    [RelayCommand(CanExecute = nameof(CanToggleAutoStartOnLogin))]
    private Task ToggleAutoStartOnLoginAsync()
        => ApplyLifecycleSettingsAsync(!AutoStartOnLogin, removeOnExit: null);

    [RelayCommand(CanExecute = nameof(CanToggleRemovePortableServiceOnExit))]
    private Task ToggleRemovePortableServiceOnExitAsync()
        => ApplyLifecycleSettingsAsync(autoStart: null, removeOnExit: !RemovePortableServiceOnExit);

    partial void OnShowTrayIconChanged(bool value)
    {
        if (_initializingSettings || _suppressTrayIconSync)
        {
            return;
        }

        _ = ApplyShowTrayIconAsync(value);
    }

    partial void OnKeepBackgroundAfterCloseChanged(bool value)
    {
        _settingsService.UpdateKeepBackgroundAfterClose(value);
    }

    partial void OnLockNewContextMenuItemsChanged(bool value)
    {
        if (_initializingSettings || _suppressProtectionSync)
        {
            return;
        }

        if (!IsRegistryProtectionInteractionEnabled || !IsRegistryProtectionToggleVisible)
        {
            RestoreRegistryProtectionToggleFromObservedState();
            return;
        }

        if (_pendingRegistryProtectionEnable && !value)
        {
            _pendingRegistryProtectionEnable = false;
            IsRegistryProtectionWarningFlyoutOpen = false;
            return;
        }

        if (value && ObservedRegistryProtectionState != RegistryProtectionState.Enabled)
        {
            OpenRegistryProtectionWarning();
            return;
        }

        _pendingRegistryProtectionEnable = false;
        IsRegistryProtectionWarningFlyoutOpen = false;
        _ = UpdateRegistryProtectionSettingAsync(false);
    }

    partial void OnWin11ModernContextMenuDisabledChanged(bool value)
    {
        if (_initializingSettings || _suppressWin11ContextMenuSync)
        {
            return;
        }

        if (!IsWin11ModernContextMenuSupported)
        {
            _suppressWin11ContextMenuSync = true;
            Win11ModernContextMenuDisabled = false;
            _suppressWin11ContextMenuSync = false;
            return;
        }

        _ = ApplyWin11ModernContextMenuDisabledAsync(value);
    }

    partial void OnIsRegistryProtectionWarningFlyoutOpenChanged(bool value)
    {
        if (value || !_pendingRegistryProtectionEnable)
        {
            return;
        }

        _pendingRegistryProtectionEnable = false;
        RestoreRegistryProtectionToggleFromObservedState();
    }

    [RelayCommand]
    private async Task InstallOrRepairServiceAsync()
    {
        var result = await _workspace.InstallOrRepairServiceAsync();
        if (string.Equals(result.Code, "PORTABLE_RUNTIME_FILES_BLOCKED", StringComparison.OrdinalIgnoreCase))
        {
            await RefreshPortableRuntimeTrustWarningAsync();
            if (await FrontendMessageBox.ShowConfirmAsync(
                    PortableRuntimeBlockedWarningText,
                    PortableRuntimeBlockedWarningTitle,
                    UnblockPortableFilesAndRetryText,
                    CancelText))
            {
                await UnblockPortableFilesAndRetryAsync();
            }

            return;
        }

        if (!result.Success && !result.Cancelled)
        {
            await FrontendMessageBox.ShowErrorAsync(
                result.Detail,
                _localization.Translate("InstallOrRepairService"));
        }

        if (result.Success && IsPortablePackage) await LoadInitialSettingsAsync();
        RefreshServiceState();
    }

    [RelayCommand]
    private async Task ForceRepairServiceAsync()
    {
        var confirmed = await FrontendMessageBox.ShowConfirmAsync(
            ForceRepairServicePrompt,
            ForceRepairServiceTitle,
            ForceRepairServiceText,
            CancelText);
        if (!confirmed)
        {
            return;
        }

        var removeResult = await _workspace.ForceRemoveServiceAsync();
        RefreshServiceState();
        if (removeResult.Cancelled)
        {
            return;
        }

        if (string.Equals(removeResult.Code, "SERVICE_PENDING_DELETE", StringComparison.OrdinalIgnoreCase))
        {
            await FrontendMessageBox.ShowInfoAsync(
                ServicePendingDeleteMessage,
                ForceRepairServiceTitle);
            return;
        }

        if (!removeResult.Success)
        {
            await FrontendMessageBox.ShowErrorAsync(
                removeResult.Detail,
                ForceRepairServiceTitle);
            return;
        }

        var installResult = await _workspace.InstallOrRepairServiceAsync();
        if (string.Equals(installResult.Code, "SERVICE_PENDING_DELETE", StringComparison.OrdinalIgnoreCase))
        {
            await FrontendMessageBox.ShowInfoAsync(
                ServicePendingDeleteMessage,
                ForceRepairServiceTitle);
            RefreshServiceState();
            return;
        }

        if (!installResult.Success && !installResult.Cancelled)
        {
            await FrontendMessageBox.ShowErrorAsync(
                installResult.Detail,
                ForceRepairServiceTitle);
        }

        if (installResult.Success && IsPortablePackage) await LoadInitialSettingsAsync();
        RefreshServiceState();
    }

    [RelayCommand]
    private async Task UnblockPortableFilesAndRetryAsync()
    {
        if (IsPortableRuntimeUnblockInProgress)
        {
            return;
        }

        IsPortableRuntimeUnblockInProgress = true;
        try
        {
            var report = await _portablePackageTrustService.UnblockPortableRuntimeFilesAsync(CancellationToken.None);
            if (report.FailedFiles.Count > 0)
            {
                PortableRuntimeBlockedFilesText = string.Join(
                    Environment.NewLine,
                    report.FailedFiles.Select(static file => $"{Path.GetFileName(file.FilePath)}: {file.Error}"));
                IsPortableRuntimeBlockedWarningVisible = true;
                await FrontendMessageBox.ShowErrorAsync(
                    _localization.Format("PortableRuntimeUnblockFailed", PortableRuntimeBlockedFilesText),
                    PortableRuntimeBlockedWarningTitle);
                return;
            }

            await RefreshPortableRuntimeTrustWarningAsync();
            var result = await _workspace.InstallOrRepairServiceAsync();
            if (string.Equals(result.Code, "PORTABLE_RUNTIME_FILES_BLOCKED", StringComparison.OrdinalIgnoreCase))
            {
                await RefreshPortableRuntimeTrustWarningAsync();
                return;
            }

            if (!result.Success && !result.Cancelled)
            {
                await FrontendMessageBox.ShowErrorAsync(
                    result.Detail,
                    _localization.Translate("InstallOrRepairService"));
            }

            if (result.Success && IsPortablePackage) await LoadInitialSettingsAsync();
            RefreshServiceState();
        }
        finally
        {
            IsPortableRuntimeUnblockInProgress = false;
        }
    }

    [RelayCommand]
    private Task OpenUninstallServiceFlyoutAsync()
    {
        IsUninstallFlyoutOpen = true;
        return Task.CompletedTask;
    }

    [RelayCommand]
    private void CloseUninstallFlyout()
    {
        IsUninstallFlyoutOpen = false;
    }

    [RelayCommand]
    private void CloseRegistryProtectionWarningFlyout()
    {
        if (_pendingRegistryProtectionEnable)
        {
            _pendingRegistryProtectionEnable = false;
            RestoreRegistryProtectionToggleFromObservedState();
        }

        IsRegistryProtectionWarningFlyoutOpen = false;
    }

    [RelayCommand]
    private void OpenRegistryProtectionEnableFlyout()
    {
        if (!IsRegistryProtectionInteractionEnabled)
        {
            return;
        }

        OpenRegistryProtectionWarning();
    }

    [RelayCommand]
    private Task DisableRegistryProtectionAsync()
        => IsRegistryProtectionInteractionEnabled
            ? UpdateRegistryProtectionSettingAsync(false)
            : Task.CompletedTask;

    public async Task RefreshAsync()
    {
        await LoadRegistryProtectionSettingAsync();
        await LoadInterceptionSettingsAsync();
    }

    private void ApplyInterceptionSettings(InterceptionSettings settings)
    {
        _interceptionSettings = settings;
        OnPropertyChanged(nameof(InterceptNewMenuItems));
        OnPropertyChanged(nameof(InterceptOpenWith));
        OnPropertyChanged(nameof(InterceptWpsOpenWith));
    }

    private async Task LoadInterceptionSettingsAsync()
    {
        if (!IsInterceptionSettingsVisible) return;
        await _interceptionSettingGate.WaitAsync();
        IsInterceptionSettingsEnabled = false;
        try
        {
            if (_disposed || !_workspace.IsBackendReady) return;
            ApplyInterceptionSettings(await _workspace.GetInterceptionSettingsAsync());
            IsInterceptionSettingsEnabled = !_disposed && _workspace.IsBackendReady;
        }
        catch (Exception ex)
        {
            FrontendDebugLog.Warning("SettingsPageViewModel", $"Failed to load interception settings: {ex.Message}");
        }
        finally { _interceptionSettingGate.Release(); }
    }

    [RelayCommand]
    private async Task ToggleInterceptionAsync(string name)
    {
        if (!IsInterceptionSettingsEnabled)
        {
            ApplyInterceptionSettings(_interceptionSettings);
            return;
        }
        IsInterceptionSettingsEnabled = false;
        await _interceptionSettingGate.WaitAsync();
        try
        {
            var enabled = name switch
            {
                nameof(InterceptionSettings.NewMenuItems) => !_interceptionSettings.NewMenuItems,
                nameof(InterceptionSettings.OpenWith) => !_interceptionSettings.OpenWith,
                nameof(InterceptionSettings.WpsOpenWith) => !_interceptionSettings.WpsOpenWith,
                _ => throw new ArgumentException("Unknown interception setting.", nameof(name))
            };
            ApplyInterceptionSettings(await _workspace.SetInterceptionSettingAsync(name, enabled));
            IsInterceptionSettingsEnabled = !_disposed && _workspace.IsBackendReady;
        }
        catch (Exception ex)
        {
            // A failed response does not prove the write failed. Query once; never resend.
            try
            {
                ApplyInterceptionSettings(await _workspace.GetInterceptionSettingsAsync());
                IsInterceptionSettingsEnabled = !_disposed && _workspace.IsBackendReady;
            }
            catch { ApplyInterceptionSettings(_interceptionSettings); }
            await FrontendMessageBox.ShowErrorAsync(ex.Message, ProtectionTitle);
        }
        finally { _interceptionSettingGate.Release(); }
    }

    private async Task ResetInterceptionSettingsAsync()
    {
        if (!IsInterceptionSettingsVisible) return;
        await _interceptionSettingGate.WaitAsync();
        IsInterceptionSettingsEnabled = false;
        try
        {
            foreach (var name in new[] { nameof(InterceptionSettings.NewMenuItems),
                         nameof(InterceptionSettings.OpenWith), nameof(InterceptionSettings.WpsOpenWith) })
                ApplyInterceptionSettings(await _workspace.SetInterceptionSettingAsync(name, true));
            IsInterceptionSettingsEnabled = !_disposed && _workspace.IsBackendReady;
        }
        catch
        {
            try
            {
                ApplyInterceptionSettings(await _workspace.GetInterceptionSettingsAsync());
                IsInterceptionSettingsEnabled = !_disposed && _workspace.IsBackendReady;
            }
            catch { }
            throw;
        }
        finally { _interceptionSettingGate.Release(); }
    }

    private void OpenRegistryProtectionWarning()
    {
        _pendingRegistryProtectionEnable = true;
        IsRegistryProtectionWarningFlyoutOpen = true;
    }

    [RelayCommand]
    private async Task ConfirmRegistryProtectionWarningAsync()
    {
        _pendingRegistryProtectionEnable = false;
        IsRegistryProtectionWarningFlyoutOpen = false;
        await UpdateRegistryProtectionSettingAsync(true);
    }

    [RelayCommand]
    private async Task ConfirmUninstallServiceAsync()
    {
        IsUninstallFlyoutOpen = false;
        var result = await _workspace.UninstallServiceAsync();
        if (!result.Success && !result.Cancelled)
        {
            await FrontendMessageBox.ShowErrorAsync(
                result.Detail,
                _localization.Translate("SettingsUninstallService"));
        }

        RefreshServiceState();
    }

    [RelayCommand]
    private void RefreshServiceState()
    {
        ServiceStateText = _localization.Format("ServiceStatusFormat", _workspace.GetServiceStatusText());
    }

    [RelayCommand]
    private Task RestartExplorerAsync()
    {
        return _actionsService.RestartExplorerAsync();
    }

    [RelayCommand]
    private Task OpenLogsFolderAsync()
        => OpenFolderAsync(RuntimePaths.LogsDirectory);

    [RelayCommand]
    private Task OpenStateFolderAsync()
        => OpenFolderAsync(RuntimePaths.DataDirectory);

    [RelayCommand]
    private Task OpenConfigFolderAsync()
        => OpenFolderAsync(RuntimePaths.DeletedBackupsDirectory);

    [RelayCommand]
    private async Task ResetStateDatabaseAsync()
    {
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            await _workspace.ResetStateDatabaseAsync(cts.Token);

            await FrontendMessageBox.ShowInfoAsync(
                _localization.Translate("MaintenanceResetStateSucceeded"),
                _localization.Translate("DebugToolsTitle"));
        }
        catch (BackendRequestException ex) when (ex.ErrorCode == PipeErrorCodes.DocumentIconRepairMustRestore)
        {
            FrontendDebugLog.Warning(nameof(SettingsPageViewModel), $"State reset refused: {ex}");
            await FrontendMessageBox.ShowErrorAsync(DocumentIconRepairFeedback.GetMessage(ex, _localization),
                _localization.Translate("DebugToolsTitle"));
        }
        catch (Exception ex)
        {
            await FrontendMessageBox.ShowErrorAsync(
                ex.Message,
                _localization.Translate("DebugToolsTitle"));
        }
    }

    [RelayCommand]
    private async Task ResetSettingsAsync()
    {
        if (!IsLifecycleSettingsEnabled) return;
#if CONTEXTMENUMGR_IN_PROCESS
        await ResetUserPreferencesForInProcessAsync();
        return;
#else
        IsLifecycleSettingsEnabled = false;
        _settingsService.IsLifecycleTransitionInProgress = true;
        IsWin11ContextMenuSettingEnabled = false;
        try
        {
            var startupResult = await _workspace.SetServiceAutoStartEnabledAsync(false, removePortableServiceOnExit: true);
            if (!startupResult.Success)
            {
                if (startupResult.Cancelled)
                {
                    return;
                }

                throw new InvalidOperationException(startupResult.Detail);
            }

            if (IsPortablePackage) { _settingsService.ReloadLifecycleSettings(); RestoreLifecycleToggles(); }

            await EnsureRegistryProtectionDisabledForResetAsync();
            await ResetInterceptionSettingsAsync();

            if (IsWin11ModernContextMenuSupported)
                await SaveWin11ContextMenuSettingAsync(false);

            _settingsService.ResetToDefaults();

            AutoStartOnLogin = false;
            RemovePortableServiceOnExit = IsPortablePackage;

            _suppressTrayIconSync = true;
            ShowTrayIcon = true;
            _settingsService.UpdateShowTrayIcon(true);
            _suppressTrayIconSync = false;

            await _startupService.SetTrayIconPolicyAsync(true, CancellationToken.None);
            await TryApplyRuntimeTrayIconVisibilityAsync(true);

            _suppressProtectionSync = true;
            LockNewContextMenuItems = false;
            _suppressProtectionSync = false;

            _suppressWin11ContextMenuSync = true;
            Win11ModernContextMenuDisabled = false;
            _suppressWin11ContextMenuSync = false;
            KeepBackgroundAfterClose = false;

            _localization.SelectedLanguage = AppLanguageOption.System;
            SelectedLanguage = AvailableLanguages.FirstOrDefault(item => item.Option == AppLanguageOption.System) ?? AvailableLanguages[0];

            _themeService.SetThemePreference(AppThemeOption.System);
            SetSelectedThemeFromPreference(AppThemeOption.System);

            FrontendDebugLog.Configure(AppLogLevel.Warning);
            SelectedLogLevel = AvailableLogLevels.FirstOrDefault(item => item.Option == AppLogLevel.Warning) ?? AvailableLogLevels[0];
            await _workspace.SyncBackendLogLevelAsync();
            await _workspace.SyncTrayHostLogLevelAsync();

            await NotifyTrayHostLocalizationChangedAsync();

            await FrontendMessageBox.ShowInfoAsync(
                _localization.Translate("MaintenanceResetSettingsSucceeded"),
                _localization.Translate("DebugToolsTitle"));
        }
        catch (Exception ex)
        {
            if (ex is BackendRequestException { RegistryProtectionState: not null } backendException)
            {
                ApplyRegistryProtectionState(backendException.RegistryProtectionState.Value);
            }

            await FrontendMessageBox.ShowErrorAsync(
                ex.Message,
                _localization.Translate("DebugToolsTitle"));
        }
        finally
        {
            IsLifecycleSettingsEnabled = !_disposed && _workspace.IsBackendReady && !_lifecycleStateUncertain;
            _settingsService.IsLifecycleTransitionInProgress = false;
            IsWin11ContextMenuSettingEnabled = !_disposed && _workspace.IsBackendReady
                && IsWin11ModernContextMenuSupported && _win11SettingStateKnown;
        }
#endif
    }

#if CONTEXTMENUMGR_IN_PROCESS
    private async Task ResetUserPreferencesForInProcessAsync()
    {
        IsLifecycleSettingsEnabled = false;
        IsWin11ContextMenuSettingEnabled = false;
        try
        {
            await EnsureRegistryProtectionDisabledForResetAsync();

            if (IsWin11ModernContextMenuSupported)
                await SaveWin11ContextMenuSettingAsync(false);

            _settingsService.ResetUserPreferencesPreservingHostPolicy();
            AutoStartOnLogin = _settingsService.Current.AutoStartOnLogin;
            RemovePortableServiceOnExit = _settingsService.Current.RemovePortableServiceOnExit;
            ShowTrayIcon = _settingsService.Current.ShowTrayIcon;
            LockNewContextMenuItems = _settingsService.Current.LockNewContextMenuItems;
            await LoadRegistryProtectionSettingAsync();

            _localization.SelectedLanguage = AppLanguageOption.System;
            SelectedLanguage = AvailableLanguages.FirstOrDefault(item => item.Option == AppLanguageOption.System) ?? AvailableLanguages[0];

            _themeService.SetThemePreference(AppThemeOption.System);
            SetSelectedThemeFromPreference(AppThemeOption.System);

            FrontendDebugLog.Configure(AppLogLevel.Warning);
            SelectedLogLevel = AvailableLogLevels.FirstOrDefault(item => item.Option == AppLogLevel.Warning) ?? AvailableLogLevels[1];
            await _workspace.SyncBackendLogLevelAsync();

            await FrontendMessageBox.ShowInfoAsync(
                _localization.Translate("MaintenanceResetSettingsSucceeded"),
                _localization.Translate("DebugToolsTitle"));
        }
        catch (Exception ex)
        {
            if (ex is BackendRequestException { RegistryProtectionState: not null } backendException)
            {
                ApplyRegistryProtectionState(backendException.RegistryProtectionState.Value);
            }

            await FrontendMessageBox.ShowErrorAsync(ex.Message, _localization.Translate("DebugToolsTitle"));
        }
        finally
        {
            IsLifecycleSettingsEnabled = !_disposed && _workspace.IsBackendReady;
            IsWin11ContextMenuSettingEnabled = !_disposed && _workspace.IsBackendReady
                && IsWin11ModernContextMenuSupported && _win11SettingStateKnown;
        }
    }
#endif

    [RelayCommand]
    private async Task ClearAllLogsAsync()
    {
        try
        {
            var failures = await Task.Run(async () =>
            {
                var results = new List<string>();
                results.AddRange(await RuntimeLogFiles.ClearAsync(RuntimePaths.LogsDirectory));
                foreach (var directory in RuntimeLogFiles.EmergencyDirectoriesForCleanup())
                    results.AddRange(await RuntimeLogFiles.ClearAsync(directory));
                return results;
            });
            if (failures.Count > 0)
            {
                await FrontendMessageBox.ShowErrorAsync(
                    _localization.Translate("MaintenanceClearLogsPartialFailure") + Environment.NewLine + string.Join(Environment.NewLine, failures),
                    _localization.Translate("DebugToolsTitle"));
                return;
            }

            await FrontendMessageBox.ShowInfoAsync(
                _localization.Translate("MaintenanceClearLogsSucceeded"),
                _localization.Translate("DebugToolsTitle"));
        }
        catch (Exception ex)
        {
            await FrontendMessageBox.ShowErrorAsync(
                ex.Message,
                _localization.Translate("DebugToolsTitle"));
        }
    }

    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        RefreshLocalizedText();
        RefreshServiceState();
        OnPropertyChanged(nameof(LanguageLabel));
        OnPropertyChanged(nameof(ThemeLabel));
        OnPropertyChanged(nameof(LogLevelLabel));
        OnPropertyChanged(nameof(StartupBehaviorTitle));
        OnPropertyChanged(nameof(AutoStartOnLoginLabel));
        OnPropertyChanged(nameof(AutoStartOnLoginDescription));
        OnPropertyChanged(nameof(RemovePortableServiceOnExitLabel));
        OnPropertyChanged(nameof(RemovePortableServiceOnExitDescription));
        OnPropertyChanged(nameof(ShowTrayIconLabel));
        OnPropertyChanged(nameof(ShowTrayIconDescription));
        OnPropertyChanged(nameof(KeepBackgroundAfterCloseLabel));
        OnPropertyChanged(nameof(KeepBackgroundAfterCloseDescription));
        OnPropertyChanged(nameof(ProtectionTitle));
        OnPropertyChanged(nameof(InterceptNewMenuItemsLabel));
        OnPropertyChanged(nameof(InterceptNewMenuItemsDescription));
        OnPropertyChanged(nameof(InterceptOpenWithLabel));
        OnPropertyChanged(nameof(InterceptOpenWithDescription));
        OnPropertyChanged(nameof(InterceptWpsOpenWithLabel));
        OnPropertyChanged(nameof(InterceptWpsOpenWithDescription));
        OnPropertyChanged(nameof(UtilitiesTitle));
        OnPropertyChanged(nameof(LockNewContextMenuItemsLabel));
        OnPropertyChanged(nameof(LockNewContextMenuItemsDescription));
        OnPropertyChanged(nameof(Win11ModernContextMenuDisabledLabel));
        OnPropertyChanged(nameof(Win11ModernContextMenuDisabledDescription));
        OnPropertyChanged(nameof(Win11ContextMenuSettingTitle));
        OnPropertyChanged(nameof(RegistryProtectionWarningTitle));
        OnPropertyChanged(nameof(RegistryProtectionWarningText));
        OnPropertyChanged(nameof(RegistryProtectionWarningConfirmText));
        OnPropertyChanged(nameof(RegistryProtectionWarningCloseText));
        OnPropertyChanged(nameof(RegistryProtectionStateText));
        OnPropertyChanged(nameof(RegistryProtectionEnableText));
        OnPropertyChanged(nameof(RegistryProtectionDisableText));
        OnPropertyChanged(nameof(ServiceSettingsTitle));
        OnPropertyChanged(nameof(InstallOrRepairServiceText));
        OnPropertyChanged(nameof(ForceRepairServiceText));
        OnPropertyChanged(nameof(ForceRepairServiceTitle));
        OnPropertyChanged(nameof(ForceRepairServicePrompt));
        OnPropertyChanged(nameof(ServicePendingDeleteMessage));
        OnPropertyChanged(nameof(PortableRuntimeBlockedWarningTitle));
        OnPropertyChanged(nameof(PortableRuntimeBlockedWarningText));
        OnPropertyChanged(nameof(UnblockPortableFilesAndRetryText));
        OnPropertyChanged(nameof(UninstallServiceText));
        OnPropertyChanged(nameof(RefreshText));
        OnPropertyChanged(nameof(RestartExplorerText));
        OnPropertyChanged(nameof(LocalFilesTitle));
        OnPropertyChanged(nameof(DebugToolsTitle));
        OnPropertyChanged(nameof(OpenLogsFolderText));
        OnPropertyChanged(nameof(OpenStateFolderText));
        OnPropertyChanged(nameof(OpenConfigFolderText));
        OnPropertyChanged(nameof(ResetStateDatabaseText));
        OnPropertyChanged(nameof(ResetSettingsText));
        OnPropertyChanged(nameof(ClearAllLogsText));
        OnPropertyChanged(nameof(CancelText));
        OnPropertyChanged(nameof(ConfirmUninstallText));
        OnPropertyChanged(nameof(UninstallFlyoutText));
    }

    private void OnThemePreferenceChanged(object? sender, ThemePreferenceChangedEventArgs e)
    {
        SetSelectedThemeFromPreference(e.NewPreference);
    }

    private void OnApplicationThemeChanged(ApplicationTheme currentApplicationTheme, Color systemAccent)
    {
        SetSelectedThemeFromPreference(_themeService.GetThemePreference());
    }

    private void SetSelectedThemeFromPreference(AppThemeOption preference)
    {
        var selectedTheme = AvailableThemes.FirstOrDefault(item => item.Option == preference) ?? AvailableThemes[0];
        if (ReferenceEquals(SelectedTheme, selectedTheme))
        {
            return;
        }

        _suppressThemeSync = true;
        SelectedTheme = selectedTheme;
        _suppressThemeSync = false;
    }

    private void RefreshLocalizedText()
    {
        Title = _localization.Translate("SettingsTitle");
    }

    private async Task LoadRegistryProtectionSettingAsync()
    {
        await _registryProtectionSettingGate.WaitAsync();
        SetRegistryProtectionBusy(true);
        try
        {
            if (_disposed || !_workspace.IsBackendReady)
            {
                if (!_disposed)
                {
                    ApplyRegistryProtectionState(RegistryProtectionState.Unknown);
                }
                return;
            }

            ApplyRegistryProtectionState(await _workspace.GetRegistryProtectionSettingAsync());
        }
        catch (Exception ex)
        {
            if (!_disposed)
            {
                ApplyRegistryProtectionState(RegistryProtectionState.Unknown);
            }
            FrontendDebugLog.Warning("SettingsPageViewModel", $"Failed to observe Registry Write Protection state: {ex.Message}");
        }
        finally
        {
            SetRegistryProtectionBusy(false);
            _registryProtectionSettingGate.Release();
        }
    }

    private void ApplyRegistryProtectionState(RegistryProtectionState state)
    {
        ObservedRegistryProtectionState = state;
        if (state is RegistryProtectionState.Enabled or RegistryProtectionState.Disabled)
        {
            var enabled = state == RegistryProtectionState.Enabled;
            _suppressProtectionSync = true;
            try
            {
                LockNewContextMenuItems = enabled;
            }
            finally
            {
                _suppressProtectionSync = false;
            }
            _settingsService.UpdateLockNewContextMenuItems(enabled);
        }

        OnPropertyChanged(nameof(ObservedRegistryProtectionState));
        OnPropertyChanged(nameof(RegistryProtectionStateText));
        OnPropertyChanged(nameof(IsRegistryProtectionToggleVisible));
        OnPropertyChanged(nameof(IsRegistryProtectionRecoveryVisible));
    }

    private void RestoreRegistryProtectionToggleFromObservedState()
    {
        if (ObservedRegistryProtectionState is not (RegistryProtectionState.Enabled or RegistryProtectionState.Disabled))
        {
            return;
        }

        _suppressProtectionSync = true;
        try
        {
            LockNewContextMenuItems = ObservedRegistryProtectionState == RegistryProtectionState.Enabled;
        }
        finally
        {
            _suppressProtectionSync = false;
        }
    }

    private void SetRegistryProtectionBusy(bool busy)
    {
        IsRegistryProtectionBusy = busy;
        OnPropertyChanged(nameof(IsRegistryProtectionInteractionEnabled));
    }

    private void SetWin11ContextMenuMirror(bool disabled)
    {
        _suppressWin11ContextMenuSync = true;
        try
        {
            Win11ModernContextMenuDisabled = disabled;
            _settingsService.UpdateWin11ModernContextMenuDisabled(disabled);
        }
        finally { _suppressWin11ContextMenuSync = false; }
    }

    private async Task LoadWin11ModernContextMenuSettingAsync()
    {
        await _win11SettingGate.WaitAsync();
        IsWin11ContextMenuSettingEnabled = false;
        _win11SettingStateKnown = false;
        try
        {
            SetWin11ContextMenuMirror(IsWin11ModernContextMenuSupported
                && await _workspace.GetWin11ModernContextMenuDisabledAsync());
            _win11SettingStateKnown = true;
            IsWin11ContextMenuSettingEnabled = !_disposed && IsWin11ModernContextMenuSupported
                && _workspace.IsBackendReady && !_settingsService.IsLifecycleTransitionInProgress;
        }
        catch (Exception ex)
        {
            FrontendDebugLog.Warning("SettingsPageViewModel", $"Failed to load Windows 11 context menu setting: {ex.Message}");
        }
        finally { _win11SettingGate.Release(); }
    }

    /// <summary>
    /// Loads backend settings only after startup has proved pipe readiness.
    /// </summary>
    private async Task LoadInitialSettingsAsync()
    {
        if (_disposed || _initialSettingsLoadInProgress || !_workspace.IsBackendReady) return;
        _initialSettingsLoadInProgress = true;
        IsLifecycleSettingsEnabled = false;
#if !CONTEXTMENUMGR_IN_PROCESS
        var lifecyclePolicyLoaded = false;
#endif
        try
        {
#if CONTEXTMENUMGR_IN_PROCESS
            await LoadRegistryProtectionSettingAsync();
            await LoadWin11ModernContextMenuSettingAsync();
#else
            // Load auto-start setting from backend (async, non-blocking)
            var autoStartEnabled = await _startupService.IsAutoStartEnabledAsync(CancellationToken.None);
            AutoStartOnLogin = autoStartEnabled;
            // A malformed/unreadable file must not become deletion permission
            // merely because the initial autostart query succeeded.
            if (IsPortablePackage)
            {
                _settingsService.ReloadLifecycleSettings();
                if (!_settingsService.TryUpdateLifecycleSettings(autoStartEnabled,
                        _settingsService.Current.RemovePortableServiceOnExit))
                    throw new IOException(_settingsService.LastSaveError);
            }
            else _settingsService.UpdateAutoStartOnLogin(autoStartEnabled);
            RestoreLifecycleToggles();
            lifecyclePolicyLoaded = true;

            // Load registry protection setting (async, non-blocking)
            await LoadRegistryProtectionSettingAsync();
            await LoadInterceptionSettingsAsync();

            // Registry is the source of truth; frontend settings only mirror it.
            await LoadWin11ModernContextMenuSettingAsync();
#endif
        }
        catch (Exception ex)
        {
            FrontendDebugLog.Warning("SettingsPageViewModel", $"Failed to load initial settings: {ex.Message}");
        }
        finally
        {
            _initialSettingsLoadInProgress = false;
            _lifecycleStateUncertain = IsPortablePackage && PortableServiceExitPolicy.HasUnsettledStartupTransaction(RuntimePaths.DataDirectory);
#if CONTEXTMENUMGR_IN_PROCESS
            IsLifecycleSettingsEnabled = !_disposed && _workspace.IsBackendReady;
#else
            IsLifecycleSettingsEnabled = !_disposed && lifecyclePolicyLoaded && _workspace.IsBackendReady && !_lifecycleStateUncertain;
#endif
        }
    }

    private void OnInterceptionSettingsChanged(object? sender, EventArgs e)
    {
        if (!_disposed) _ = LoadInterceptionSettingsAsync();
    }

    private void OnWorkspacePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(ContextMenuWorkspaceService.IsBackendReady)) return;
        OnPropertyChanged(nameof(IsRegistryProtectionInteractionEnabled));
        if (!_workspace.IsBackendReady)
        {
            IsLifecycleSettingsEnabled = false;
            IsInterceptionSettingsEnabled = false;
            IsWin11ContextMenuSettingEnabled = false;
            ApplyRegistryProtectionState(RegistryProtectionState.Unknown);
        }
        else if (!_settingsService.IsLifecycleTransitionInProgress) _ = LoadInitialSettingsAsync();
    }

    private async Task UpdateRegistryProtectionSettingAsync(bool value)
    {
        await _registryProtectionSettingGate.WaitAsync();
        SetRegistryProtectionBusy(true);
        try
        {
            if (_disposed || !_workspace.IsBackendReady)
            {
                ApplyRegistryProtectionState(RegistryProtectionState.Unknown);
                return;
            }

            ApplyRegistryProtectionState(await _workspace.SetRegistryProtectionSettingAsync(value));
        }
        catch (Exception ex)
        {
            if (_disposed)
            {
                return;
            }

            var observedState = ex is BackendRequestException { RegistryProtectionState: not null } backendException
                ? backendException.RegistryProtectionState.Value
                : RegistryProtectionState.Unknown;
            ApplyRegistryProtectionState(observedState);
            await FrontendMessageBox.ShowErrorAsync(
                ex.Message,
                _localization.Translate("ProtectionTitle"));
        }
        finally
        {
            SetRegistryProtectionBusy(false);
            _registryProtectionSettingGate.Release();
        }
    }

    private async Task EnsureRegistryProtectionDisabledForResetAsync()
    {
        await _registryProtectionSettingGate.WaitAsync();
        SetRegistryProtectionBusy(true);
        try
        {
            if (_disposed || !_workspace.IsBackendReady)
            {
                ApplyRegistryProtectionState(RegistryProtectionState.Unknown);
                throw new InvalidOperationException(
                    _localization.Translate("MaintenanceResetRegistryProtectionFailed"));
            }

            RegistryProtectionState state;
            try
            {
                state = await _workspace.SetRegistryProtectionSettingAsync(false);
            }
            catch (Exception ex)
            {
                if (ex is BackendRequestException { RegistryProtectionState: not null } backendException)
                {
                    ApplyRegistryProtectionState(backendException.RegistryProtectionState.Value);
                }
                else
                {
                    ApplyRegistryProtectionState(RegistryProtectionState.Unknown);
                }

                throw;
            }

            ApplyRegistryProtectionState(state);
            if (state != RegistryProtectionState.Disabled)
            {
                throw new InvalidOperationException(
                    _localization.Translate("MaintenanceResetRegistryProtectionFailed"));
            }
        }
        finally
        {
            SetRegistryProtectionBusy(false);
            _registryProtectionSettingGate.Release();
        }
    }

    private async Task ApplyWin11ModernContextMenuDisabledAsync(bool value)
    {
        if (!IsWin11ContextMenuSettingEnabled)
        {
            SetWin11ContextMenuMirror(_settingsService.Current.Win11ModernContextMenuDisabled);
            return;
        }
        IsWin11ContextMenuSettingEnabled = false;
        try { await SaveWin11ContextMenuSettingAsync(value); }
        catch (Exception ex)
        {
            FrontendDebugLog.Error("SettingsPageViewModel", ex, "Failed to update Windows 11 context menu setting.");
            await FrontendMessageBox.ShowErrorAsync(ex.Message, Win11ContextMenuSettingTitle);
        }
    }

    private async Task SaveWin11ContextMenuSettingAsync(bool value)
    {
        await _win11SettingGate.WaitAsync();
        IsWin11ContextMenuSettingEnabled = false;
        _win11SettingStateKnown = false;
        try
        {
            var changed = await _workspace.SetWin11ModernContextMenuDisabledAsync(value);
            SetWin11ContextMenuMirror(value);
            _win11SettingStateKnown = true;
            IsWin11ContextMenuSettingEnabled = !_disposed && _workspace.IsBackendReady
                && !_settingsService.IsLifecycleTransitionInProgress;
            if (changed) _explorerRestartState.MarkRequired();
        }
        catch
        {
            // Reconcile once, never retry a timed-out write. If query also fails,
            // keep the control unavailable until a later authoritative refresh.
            try
            {
                SetWin11ContextMenuMirror(await _workspace.GetWin11ModernContextMenuDisabledAsync());
                _win11SettingStateKnown = true;
                IsWin11ContextMenuSettingEnabled = !_disposed && _workspace.IsBackendReady
                    && !_settingsService.IsLifecycleTransitionInProgress;
            }
            catch { SetWin11ContextMenuMirror(_settingsService.Current.Win11ModernContextMenuDisabled); }
            throw;
        }
        finally { _win11SettingGate.Release(); }
    }

    private async Task OpenFolderAsync(string folderPath)
    {
        try
        {
            Directory.CreateDirectory(folderPath);
            _actionsService.OpenFolder(folderPath);
        }
        catch (Exception ex)
        {
            await FrontendMessageBox.ShowErrorAsync(
                ex.Message,
                _localization.Translate("LocalFilesTitle"));
        }
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch
        {
        }
    }

    private async Task NotifyTrayHostLocalizationChangedAsync()
    {
        try
        {
            await _trayHostProcessService.RequestReloadLocalizationAsync(CancellationToken.None);
        }
        catch
        {
        }
    }

    /// <summary>
    /// Executes dispose.
    /// </summary>
    public void Dispose()
    {
        _disposed = true;
        _workspace.PropertyChanged -= OnWorkspacePropertyChanged;
        _workspace.InterceptionSettingsChanged -= OnInterceptionSettingsChanged;
        _localization.LanguageChanged -= OnLanguageChanged;
        _themeService.ThemePreferenceChanged -= OnThemePreferenceChanged;
        ApplicationThemeManager.Changed -= OnApplicationThemeChanged;
        foreach (var item in AvailableLanguages)
        {
            item.Dispose();
        }

        foreach (var item in AvailableThemes)
        {
            item.Dispose();
        }

        foreach (var item in AvailableLogLevels)
        {
            item.Dispose();
        }
    }

    private static string GetApplicationVersion()
    {
        var assembly = Assembly.GetEntryAssembly() ?? Assembly.GetExecutingAssembly();
        return assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?? assembly.GetName().Version?.ToString()
            ?? "Unknown";
    }

    private void RestoreLifecycleToggles()
    {
        AutoStartOnLogin = _settingsService.Current.AutoStartOnLogin;
        RemovePortableServiceOnExit = IsPortablePackage && _settingsService.Current.RemovePortableServiceOnExit;
        // ToggleButton changes its target value before executing Command. A
        // failed operation must refresh OneWay bindings even if the model did
        // not change, so the switch always reflects the committed policy.
        OnPropertyChanged(nameof(AutoStartOnLogin));
        OnPropertyChanged(nameof(RemovePortableServiceOnExit));
    }

    private async Task ApplyLifecycleSettingsAsync(bool? autoStart, bool? removeOnExit)
    {
        if (autoStart.HasValue ? !CanToggleAutoStartOnLogin() : !CanToggleRemovePortableServiceOnExit())
        {
            RestoreLifecycleToggles();
            return;
        }
        IsLifecycleSettingsEnabled = false;
        _settingsService.IsLifecycleTransitionInProgress = true;
        try
        {
            if (removeOnExit.HasValue)
            {
                // The opposite switch must already be off. Changing this
                // preference never starts a hidden SCM/UAC transition.
                if (!_settingsService.TryUpdateLifecycleSettings(_settingsService.Current.AutoStartOnLogin, removeOnExit.Value))
                    throw new IOException(_settingsService.LastSaveError);
                return;
            }
            var enabled = autoStart!.Value;
            var removal = _settingsService.Current.RemovePortableServiceOnExit;
            // The same elevated transaction verifies SCM, commits user policy
            // and atomically updates Portable JSON, with in-process rollback.
            var result = await _workspace.SetServiceAutoStartEnabledAsync(enabled, removal);
            if (!result.Success)
            {
                if (result.Code == "PORTABLE_STARTUP_ROLLBACK_FAILED")
                {
                    _lifecycleStateUncertain = true;
                    FrontendDebugLog.Warning("SettingsPageViewModel", result.Detail);
                    throw new InvalidOperationException(_localization.Translate("PortableStartupPolicyUncertain"));
                }
                throw new InvalidOperationException(result.Cancelled
                    ? _localization.Translate("ServiceOperationCancelled")
                    : result.Detail);
            }

            if (IsPortablePackage) _settingsService.ReloadLifecycleSettings();
            else _settingsService.UpdateAutoStartOnLogin(enabled);
            RefreshServiceState();
        }
        catch (Exception ex)
        {
            // Failed transitions retain the prior snapshot. Never turn an
            // unavailable backend query into an authoritative false value.
            await FrontendMessageBox.ShowErrorAsync(
                ex.Message,
                _localization.Translate("StartupBehaviorTitle"));
        }
        finally
        {
            RestoreLifecycleToggles();
            IsLifecycleSettingsEnabled = !_disposed && _workspace.IsBackendReady && !_lifecycleStateUncertain;
            _settingsService.IsLifecycleTransitionInProgress = false;
        }
    }

    private async Task RefreshPortableRuntimeTrustWarningAsync()
    {
        try
        {
            var report = await _portablePackageTrustService.ScanPortableRuntimeFilesAsync(CancellationToken.None);
            IsPortableRuntimeBlockedWarningVisible = report.BlockedCount > 0;
            PortableRuntimeBlockedFilesText = report.BlockedCount == 0
                ? string.Empty
                : string.Join(Environment.NewLine, report.BlockedFiles.Select(static file => file.RelativePath));
        }
        catch (Exception ex)
        {
            FrontendDebugLog.Warning("SettingsPageViewModel", $"Failed to scan portable runtime file trust state: {ex.Message}");
        }
    }

    private async Task ApplyShowTrayIconAsync(bool value)
    {
        var previous = _settingsService.Current.ShowTrayIcon;
        _settingsService.UpdateShowTrayIcon(value);

        try
        {
            await _startupService.SetTrayIconPolicyAsync(value, CancellationToken.None);
            await TryApplyRuntimeTrayIconVisibilityAsync(value);
        }
        catch (Exception ex)
        {
            _settingsService.UpdateShowTrayIcon(previous);
            _suppressTrayIconSync = true;
            ShowTrayIcon = previous;
            _suppressTrayIconSync = false;
            await FrontendMessageBox.ShowErrorAsync(
                ex.Message,
                _localization.Translate("StartupBehaviorTitle"));
        }
    }

    private async Task TryApplyRuntimeTrayIconVisibilityAsync(bool visible)
    {
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(800));
            _ = await _trayHostProcessService.SetTrayIconVisibleAsync(visible, cts.Token);
        }
        catch
        {
            // TrayHost may not be running; the persisted setting applies next launch.
        }
    }
}
