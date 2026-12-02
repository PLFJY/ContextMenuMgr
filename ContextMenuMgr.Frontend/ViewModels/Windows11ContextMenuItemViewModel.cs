using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ContextMenuMgr.Contracts;
using ContextMenuMgr.Frontend.Services;

namespace ContextMenuMgr.Frontend.ViewModels;

/// <summary>One application row; the backend commits its menus as one operation.</summary>
public partial class Windows11ContextMenuItemViewModel : ObservableObject, IDisposable
{
    private readonly Windows11ContextMenuService _service;
    private readonly LocalizationService _localization;
    private readonly FrontendSettingsService? _settingsService;
    private readonly ContextMenuItemActionsService _actionsService;
    private readonly EventHandler _languageChangedHandler;
    private Windows11ContextMenuItemDefinition _primaryDefinition;
    private Task<ImageSource?> _logoTask;
    private bool _suppressSync;
    private bool _disposed;

    public Windows11ContextMenuItemViewModel(
        IReadOnlyList<Windows11ContextMenuItemDefinition> definitions,
        Windows11ContextMenuService service, LocalizationService localization,
        FrontendSettingsService? settingsService, ContextMenuItemActionsService actionsService)
    {
        Definitions = definitions;
        _primaryDefinition = definitions[0];
        _service = service;
        _localization = localization;
        _settingsService = settingsService;
        _actionsService = actionsService;
        _logoTask = Windows11ContextMenuService.LoadLogo(_primaryDefinition, CancellationToken.None);
        _ = RefreshLogoAsync(_logoTask);
        RefreshState(definitions.All(definition => definition.IsEnabled));
        IsBusy = service.IsOperationPending(Id);
        IsStateUncertain = service.IsStateUncertain(Id);
        HasOperationError = service.HasOperationError(Id);
        UserNote = _settingsService?.GetContextMenuItemNote(Id) ?? string.Empty;
        // v1.7.10 notes used CLSID/category without package family.
        if (string.IsNullOrWhiteSpace(UserNote) && Id.Split('|') is { Length: 4 } parts)
            UserNote = _settingsService?.GetContextMenuItemNote(string.Join("|", parts.Take(3))) ?? string.Empty;
        _languageChangedHandler = (_, _) =>
        {
            OnPropertyChanged(nameof(ToggleLabel));
            OnPropertyChanged(nameof(StateLabel));
            OnPropertyChanged(nameof(EnableAllText));
            OnPropertyChanged(nameof(DisableAllText));
            OnPropertyChanged(nameof(ContextTypesText));
            OnPropertyChanged(nameof(StatusText));
            OnPropertyChanged(nameof(PendingApprovalText));
            OnPropertyChanged(nameof(EditUserNoteLabel));
            OnPropertyChanged(nameof(MoreActionsText));
            OnPropertyChanged(nameof(FileLocationLabel));
            OnPropertyChanged(nameof(RetryText));
            OnPropertyChanged(nameof(PublisherText));
            OnPropertyChanged(nameof(PackageIdentityText));
            OnPropertyChanged(nameof(FileLocationText));
        };
        _localization.LanguageChanged += _languageChangedHandler;
    }

    public IReadOnlyList<Windows11ContextMenuItemDefinition> Definitions { get; private set; }
    public string Id => _primaryDefinition.Id;
    public string DisplayName => IsSystemCommand ? _primaryDefinition.DisplayName : _primaryDefinition.Package.DisplayName;
    public string PublisherName => _primaryDefinition.Package.PublisherDisplayName;
    public string PackageFamilyName => _primaryDefinition.Package.FamilyName;
    public string ComServerPath => _primaryDefinition.ComServer.Path ?? string.Empty;
    public string PublisherText => string.IsNullOrWhiteSpace(PublisherName) ? string.Empty : _localization.Format("Windows11Publisher", PublisherName);
    public string PackageIdentityText => IsSystemCommand ? string.Empty : _localization.Format("Windows11PackageIdentity", PackageFamilyName);
    public string FileLocationText => string.IsNullOrWhiteSpace(ComServerPath) ? string.Empty : _localization.Format("Windows11FileLocation", ComServerPath);
    public bool HasPublisher => !string.IsNullOrWhiteSpace(PublisherName);
    public bool HasFileLocation => !string.IsNullOrWhiteSpace(ComServerPath);
    public bool IsSystemCommand => _primaryDefinition.SourceKind == Windows11ContextMenuSourceKind.SystemCommandStore;
    public bool IsProtected => Definitions.Any(definition => definition.IsProtected);
    public bool IsMachineBlocked => Definitions.Any(definition => definition.IsMachineBlocked);
    public bool IsPartiallyEnabled => Definitions.Any(definition => definition.IsEnabled) && !Definitions.All(definition => definition.IsEnabled);
    public string ContextTypesText => string.Join(", ", Definitions.SelectMany(definition => definition.ContextTypes)
        .Select(LocalizeContextType).Distinct());
    public ImageSource? LogoSource => _logoTask.IsCompletedSuccessfully ? _logoTask.Result : null;
    public bool HasLogo => LogoSource is not null;
    public string ToggleLabel => _localization.Translate(IsEnabled ? "ToggleOn" : "ToggleOff");
    public string StateLabel => _localization.Translate(IsPartiallyEnabled ? "Windows11PartiallyEnabled" : IsEnabled ? "Enabled" : "Disabled");
    public bool ShowToggle => !IsPartiallyEnabled;
    public bool ShowMixedActions => IsPartiallyEnabled && !IsBusy;
    public bool ShowMixedBusy => IsPartiallyEnabled && IsBusy;
    public string EnableAllText => _localization.Translate("Windows11EnableAll");
    public string DisableAllText => _localization.Translate("Windows11DisableAll");
    public string PendingApprovalText => _localization.Translate("PendingApprovalBadge");
    public string EditUserNoteLabel => _localization.Translate("DetailsEditUserNote");
    public string MoreActionsText => _localization.Translate("MoreActions");
    public string FileLocationLabel => _localization.Translate("DetailsFileLocation");
    public string RetryText => _localization.Translate("Refresh");
    public bool CanEditUserNote => _settingsService is not null;
    public bool HasUserNote => !string.IsNullOrWhiteSpace(UserNote);
    public bool CanToggle => _service.CanMutate && !IsBusy && !IsProtected && !IsStateUncertain;
    public bool CanRetry => !IsBusy && (HasOperationError || IsStateUncertain);
    public string StatusText => _localization.Translate(IsStateUncertain ? "Windows11StateUncertain"
        : HasOperationError ? _service.RequiresServiceUpdate ? "Windows11ServiceUpdateRequired" : "Windows11ChangeFailed" : IsProtected ? "Windows11MenuUnavailable" : "");
    public bool HasStatus => IsStateUncertain || HasOperationError || IsProtected;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasUserNote))]
    public partial string UserNote { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanToggle))]
    public partial bool IsEnabled { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanToggle))]
    [NotifyPropertyChangedFor(nameof(CanRetry))]
    [NotifyPropertyChangedFor(nameof(ShowMixedActions))]
    [NotifyPropertyChangedFor(nameof(ShowMixedBusy))]
    [NotifyCanExecuteChangedFor(nameof(EnableAllCommand))]
    [NotifyCanExecuteChangedFor(nameof(DisableAllCommand))]
    [NotifyCanExecuteChangedFor(nameof(RetryCommand))]
    public partial bool IsBusy { get; set; }

    [ObservableProperty]
    public partial bool IsPendingApproval { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanToggle))]
    [NotifyPropertyChangedFor(nameof(CanRetry))]
    [NotifyPropertyChangedFor(nameof(StatusText))]
    [NotifyPropertyChangedFor(nameof(HasStatus))]
    [NotifyCanExecuteChangedFor(nameof(RetryCommand))]
    [NotifyCanExecuteChangedFor(nameof(EnableAllCommand))]
    [NotifyCanExecuteChangedFor(nameof(DisableAllCommand))]
    public partial bool IsStateUncertain { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanRetry))]
    [NotifyPropertyChangedFor(nameof(StatusText))]
    [NotifyPropertyChangedFor(nameof(HasStatus))]
    [NotifyCanExecuteChangedFor(nameof(RetryCommand))]
    public partial bool HasOperationError { get; set; }

    public void UpdateDefinitions(IReadOnlyList<Windows11ContextMenuItemDefinition> definitions)
    {
        var previousEntries = Definitions.Select(item => item.Entry).ToArray();
        var updatedEntries = definitions.Select(item => item.Entry).ToArray();
        var changed = _primaryDefinition.Package != definitions[0].Package
            || !previousEntries.SequenceEqual(updatedEntries) && !MenuListData.Equivalent(previousEntries, updatedEntries);
        if (changed)
        {
            Definitions = definitions;
            _primaryDefinition = definitions[0];
            foreach (var name in new[] { nameof(DisplayName), nameof(PublisherName), nameof(PublisherText), nameof(PackageFamilyName),
                nameof(PackageIdentityText), nameof(ComServerPath), nameof(FileLocationText), nameof(HasPublisher), nameof(HasFileLocation),
                nameof(IsPartiallyEnabled), nameof(StateLabel), nameof(IsProtected), nameof(IsMachineBlocked), nameof(ContextTypesText),
                nameof(ShowToggle), nameof(ShowMixedActions), nameof(ShowMixedBusy), nameof(CanToggle) }) OnPropertyChanged(name);
        }
        if (changed || _logoTask.IsCompleted && LogoSource is null)
        {
            _logoTask = Windows11ContextMenuService.LoadLogo(_primaryDefinition, CancellationToken.None);
            _ = RefreshLogoAsync(_logoTask);
        }
        IsStateUncertain = _service.IsStateUncertain(Id);
        HasOperationError = _service.HasOperationError(Id);
        OnPropertyChanged(nameof(CanToggle));
        // A pending click retains its own busy and optimistic presentation until it completes.
        if (!IsBusy) RefreshState(Definitions.All(definition => definition.IsEnabled));
    }

    private async Task RefreshLogoAsync(Task<ImageSource?> task)
    {
        await task;
        if (_disposed || !ReferenceEquals(task, _logoTask)) return;
        OnPropertyChanged(nameof(LogoSource)); OnPropertyChanged(nameof(HasLogo));
    }

    public void RefreshState(bool isEnabled)
    {
        _suppressSync = true;
        try { IsEnabled = isEnabled; }
        finally { _suppressSync = false; }
    }

    public void RefreshPendingApproval(bool isPendingApproval) => IsPendingApproval = isPendingApproval;

    partial void OnIsEnabledChanged(bool oldValue, bool newValue)
    {
        OnPropertyChanged(nameof(ToggleLabel));
        OnPropertyChanged(nameof(StateLabel));
        if (_suppressSync || oldValue == newValue) return;
        if (!CanToggle) { RefreshState(oldValue); return; }
        IsBusy = true;
        _ = SyncAsync(oldValue, newValue);
    }

    private async Task SyncAsync(bool oldValue, bool newValue)
    {
        try
        {
            var otherApps = Definitions.SelectMany(definition => definition.Entry?.Windows11ClsidImpact?.References ?? [])
                .Where(reference => reference.Kind == "Package" && !string.Equals(reference.PackageFamilyName, PackageFamilyName, StringComparison.OrdinalIgnoreCase))
                .Select(reference => reference.PackageDisplayName).Where(name => !string.IsNullOrWhiteSpace(name)).Distinct().ToArray();
            var notices = new List<string>();
            if (newValue && IsMachineBlocked) notices.Add(_localization.Translate("Windows11RestoreAllUsersConfirm"));
            if (otherApps.Length > 0) notices.Add(_localization.Format("Windows11SharedAppConfirm", string.Join("、", otherApps)));
            else if (Definitions.Any(definition => definition.Entry?.Windows11ClsidImpact?.References.Any(reference => reference.Kind == "Classic") == true))
                notices.Add(_localization.Translate("Windows11MoreOptionsConfirm"));
            var confirmation = notices.Count == 0 ? null : string.Join(Environment.NewLine + Environment.NewLine, notices);
            if (confirmation is not null && !await FrontendMessageBox.ShowConfirmAsync(confirmation, DisplayName))
            { RefreshState(oldValue); return; }
            await ToggleBusyPresentation.WaitForFirstFrameAsync();
            await _service.SetEnabledAsync(Id, DisplayName, newValue, CancellationToken.None, applicationScope: !IsSystemCommand);
            RefreshState(newValue);
        }
        catch (Exception ex)
        {
            FrontendDebugLog.Warning(nameof(Windows11ContextMenuItemViewModel), ex.ToString());
            var actual = _service.CurrentItems.Where(item => Definitions.Any(definition => definition.Id == item.Id)).ToArray();
            RefreshState(actual.Length > 0 ? actual.All(item => item.IsEnabled) : oldValue);
            IsStateUncertain = _service.IsStateUncertain(Id);
            HasOperationError = true;
        }
        finally { IsBusy = false; }
    }

    [RelayCommand(CanExecute = nameof(CanToggle))]
    private Task EnableAllAsync() => SetAllAsync(true);

    [RelayCommand(CanExecute = nameof(CanToggle))]
    private Task DisableAllAsync() => SetAllAsync(false);

    private Task SetAllAsync(bool enable)
    {
        if (!CanToggle) return Task.CompletedTask;
        IsBusy = true;
        return SyncAsync(IsEnabled, enable);
    }

    [RelayCommand(CanExecute = nameof(CanRetry))]
    private async Task RetryAsync()
    {
        IsBusy = true;
        try
        {
            await _service.RefreshAsync(CancellationToken.None);
            IsStateUncertain = false;
            HasOperationError = false;
            var actual = _service.CurrentItems.Where(item => Definitions.Any(definition => definition.Id == item.Id)).ToArray();
            if (actual.Length > 0) RefreshState(actual.All(item => item.IsEnabled));
        }
        catch (Exception ex) { FrontendDebugLog.Warning(nameof(Windows11ContextMenuItemViewModel), ex.ToString()); }
        finally { IsBusy = false; }
    }

    [RelayCommand(CanExecute = nameof(CanEditUserNote))]
    private async Task EditUserNoteAsync()
    {
        if (_settingsService is null) return;
        var note = await TextInputDialog.ShowAsync(EditUserNoteLabel, _localization.Translate("UserNoteLabel"),
            UserNote, width: 620, height: 300, multiline: true);
        if (note is null) return;
        _settingsService.UpdateContextMenuItemNote(Id, note);
        UserNote = note.Trim();
    }

    [RelayCommand]
    private Task OpenFileLocationAsync() => _actionsService.OpenFileLocationAsync(ComServerPath);

    private string LocalizeContextType(string type)
    {
        if (type.StartsWith("File:", StringComparison.OrdinalIgnoreCase)) type = type[5..].Trim();
        return _localization.Translate(type switch
        {
            "Directory" or "Folder" => "FolderCategoryName",
            @"Directory\Background" or @"LibraryFolder\Background" => "BackgroundCategoryName",
            "Drive" => "DriveCategoryName",
            "DesktopBackground" => "DesktopCategoryName",
            "LibraryFolder" or "UserLibraryFolder" => "LibraryCategoryName",
            _ => "FileCategoryName"
        });
    }

    public void Dispose()
    {
        _disposed = true;
        _localization.LanguageChanged -= _languageChangedHandler;
    }
}
