using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ContextMenuMgr.Contracts;
using ContextMenuMgr.Frontend.Services;
using System.Windows.Media;

namespace ContextMenuMgr.Frontend.ViewModels;

/// <summary>
/// Represents a special menu item view model.
/// </summary>
public partial class SpecialMenuItemViewModel : ObservableObject
{
    private readonly IconPreviewService _iconPreviewService;
    private readonly LocalizationService _localization;
    private readonly Func<SpecialMenuItemViewModel, bool, Task<bool>> _setEnabledAsync;
    private bool _canMoveDown = true;
    private bool _canMoveUp = true;
    private bool _suppressSync;
    private int _stateVersion;
    private ImageSource? _iconSource;
    private int _iconLoadGeneration;
    private string? _iconRequestKey;

    public SpecialMenuItemViewModel(
        SpecialMenuEntry entry,
        IconPreviewService iconPreviewService,
        LocalizationService localization,
        Func<SpecialMenuItemViewModel, bool, Task<bool>> setEnabledAsync)
    {
        Entry = entry;
        _iconPreviewService = iconPreviewService;
        _localization = localization;
        _setEnabledAsync = setEnabledAsync;
        _suppressSync = true;
        try
        {
            IsEnabled = entry.IsEnabled;
            IsDeleted = entry.Metadata.TryGetValue("IsDeleted", out var deleted) && bool.TryParse(deleted, out var isDeleted) && isDeleted;
        }
        finally
        {
            _suppressSync = false;
        }
    }

    public SpecialMenuEntry Entry { get; private set; }

    public string Id => Entry.Id;

    public string DisplayName => Entry.Metadata.TryGetValue("LocalizationKey", out var key) && !string.IsNullOrWhiteSpace(key)
        ? _localization.Translate(key)
        : Entry.Kind == SpecialMenuKind.InternetExplorer
        ? EnhanceMenuTextSanitizer.StripMenuAcceleratorAmpersands(Entry.DisplayName)
        : Entry.DisplayName;

    public string ToggleLabel => _localization.Translate(IsEnabled ? "ToggleOn" : "ToggleOff");

    public string KeyName => Entry.KeyName;

    public string Subtitle => IsReadOnlyPackagedShellNew
        ? Entry.KeyName
        : Entry.GroupName is { Length: > 0 } groupName
        ? _localization.Translate(groupName)
        : Entry.Path ?? Entry.RegistryPath ?? string.Empty;

    public string Detail => Entry.CommandText ?? Entry.TargetPath ?? Entry.Notes ?? string.Empty;

    public bool HasDetail => !string.IsNullOrWhiteSpace(Detail);

    public bool IsReadOnlyPackagedShellNew =>
        string.Equals(Entry.Metadata.GetValueOrDefault("ProviderType"), "PackagedShellNew", StringComparison.Ordinal);

    public bool IsReadOnlyOpenWith => Entry.Kind == SpecialMenuKind.OpenWith && !Entry.CanEdit
        && Entry.Metadata.GetValueOrDefault("RuleOnly") != "true";
    public string OpenWithReadOnlyText => _localization.Translate("OpenWithReadOnlyText");
    public bool HasPersistentProtection => Entry.Metadata.GetValueOrDefault("PersistentProtection") == "True";
    public bool ShowProtection => HasPersistentProtection || Entry.Kind == SpecialMenuKind.OpenWith
        && Entry.CanEdit && !IsEnabled && !IsDeleted && Entry.Metadata.GetValueOrDefault("RegistryScope") == "User"
        && Entry.Metadata.GetValueOrDefault("VisibilityOwnership") == "Owned" && !ShowOpenWithReview;
    private bool HasUnverifiedOpenWithOutcome => Entry.Kind == SpecialMenuKind.OpenWith
        && Entry.Metadata.GetValueOrDefault("MonitoringStatus") == "Uncertain";
    public bool CanReviewOpenWith => IsBackendAvailable && !IsBusy && !IsStateUncertain
        && (!HasUnverifiedOpenWithOutcome || HasPersistentProtection);
    public string ProtectionText => _localization.Translate(HasPersistentProtection ? "OpenWithProtectionOff" : "OpenWithProtectionOn");
    public string ProtectionToolTip => _localization.Translate("OpenWithProtectionNotice");
    public string MonitoringText => (HasPersistentProtection ? _localization.Translate("OpenWithProtectionActive") + " · " : string.Empty)
        + (Entry.Metadata.GetValueOrDefault("MonitoringStatus") is { Length: > 0 } status
            ? _localization.Translate("OpenWithMonitor" + status) : string.Empty);
    public bool HasMonitoringText => !string.IsNullOrWhiteSpace(MonitoringText);
    public bool ShowOpenWithReview => Entry.Metadata.GetValueOrDefault("MonitoringStatus") is "New" or "Changed" or "ReRegistered" or "Conflict" or "Uncertain";
    public string OpenWithApprovalsText => _localization.Translate("PendingApprovalTitle");
    public bool HasRegistrationNotice => Entry.Kind == SpecialMenuKind.OpenWith && Entry.Id != "openwith:use-store";
    public string RegistrationNotice => _localization.Translate("OpenWithScope" + Entry.Metadata.GetValueOrDefault("RegistryScope"))
        + (IsReadOnlyOpenWith ? string.Empty : Entry.Metadata.GetValueOrDefault("VisibilityOwnership") switch
        {
            "Unknown" => " · " + _localization.Translate("OpenWithVisibilityUnknown"),
            "Changed" => " · " + _localization.Translate("OpenWithVisibilityChanged"),
            _ => string.Empty
        });

    public string RegistrationToolTip => IsReadOnlyOpenWith
        ? _localization.Translate(Entry.Metadata.GetValueOrDefault("ReadOnlyReason") ?? "OpenWithUnsupportedRegistration")
        : Entry.Metadata.GetValueOrDefault("VisibilityOwnership") is "Unknown" or "Changed"
        ? _localization.Translate("OpenWithExternalVisibility") : RegistrationNotice;

    public string ReadOnlyLabel => _localization.Translate("PackagedShellNewReadOnlyLabel");

    public string ReadOnlyToolTip => _localization.Translate("PackagedShellNewReadOnlyToolTip");

    public string ProviderSummary => _localization.Format(
        "PackagedShellNewProviderSummary",
        Entry.Metadata.GetValueOrDefault("PackageFamilyName") ?? string.Empty,
        Entry.Metadata.GetValueOrDefault("ApplicationId") ?? string.Empty);

    public string CreationSummary => _localization.Format(
        "PackagedShellNewCreationSummary",
        Entry.Metadata.GetValueOrDefault("ShellNewFileName") ?? string.Empty);

    public bool CanDelete => IsBackendAvailable && Entry.CanDelete && !IsBusy && !IsDeleted && !IsStateUncertain && !HasUnverifiedOpenWithOutcome;

    public bool CanUndoDelete => IsBackendAvailable && Entry.Kind != SpecialMenuKind.WinX && Entry.CanDelete && !IsBusy && IsDeleted && !IsStateUncertain && !HasUnverifiedOpenWithOutcome;

    public bool CanPermanentlyDelete => IsBackendAvailable && Entry.Kind != SpecialMenuKind.WinX && Entry.CanDelete && !IsBusy && IsDeleted && !IsStateUncertain && !HasUnverifiedOpenWithOutcome;

    public bool CanEdit => Entry.CanEdit
        && Entry.Metadata.GetValueOrDefault("EntryType") != "DefaultDropEffect"
        && Entry.Metadata.GetValueOrDefault("CanEditDetails") != "false"
        && !IsBusy
        && !IsStateUncertain
        && !HasUnverifiedOpenWithOutcome
        && !IsDeleted;

    public bool CanMove => IsBackendAvailable && Entry.CanMove && !IsBusy && !IsDeleted;

    public bool CanMoveDown => CanMove && _canMoveDown;

    public bool CanMoveUp => CanMove && _canMoveUp;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanToggle))]
    [NotifyPropertyChangedFor(nameof(CanDelete))]
    [NotifyPropertyChangedFor(nameof(CanUndoDelete))]
    [NotifyPropertyChangedFor(nameof(CanPermanentlyDelete))]
    [NotifyPropertyChangedFor(nameof(CanMove))]
    [NotifyPropertyChangedFor(nameof(CanReviewOpenWith))]
    public partial bool IsBackendAvailable { get; set; } = true;

    public bool CanToggle => IsBackendAvailable && Entry.CanEdit && ShowToggle && !IsBusy && !IsDeleted && !IsStateUncertain && !HasUnverifiedOpenWithOutcome
        && !(Entry.Kind == SpecialMenuKind.OpenWith && !IsEnabled && ShowOpenWithReview)
        && !(Entry.Kind == SpecialMenuKind.OpenWith && Entry.Metadata.GetValueOrDefault("VisibilityOwnership") is "Unknown" or "Changed");

    public bool ShowDelete => (Entry.CanDelete || IsReadOnlyPackagedShellNew) && !IsDeleted;

    public bool ShowUndoDelete => Entry.Kind != SpecialMenuKind.WinX && Entry.CanDelete && IsDeleted;

    public bool ShowPermanentDelete => Entry.Kind != SpecialMenuKind.WinX && Entry.CanDelete && IsDeleted;

    public bool ShowEdit => (Entry.CanEdit || IsReadOnlyPackagedShellNew)
        && Entry.Metadata.GetValueOrDefault("EntryType") != "DefaultDropEffect"
        && Entry.Metadata.GetValueOrDefault("CanEditDetails") != "false"
        && !IsDeleted;

    public bool ShowMove => Entry.CanMove
        && !IsDeleted
        && (_canMoveUp || _canMoveDown);

    public bool ShowToggle => (Entry.CanEdit || IsReadOnlyPackagedShellNew || IsReadOnlyOpenWith)
        && Entry.Metadata.GetValueOrDefault("EntryType") is not ("DefaultDropEffect" or "Separator")
        && !IsDeleted;

    public bool IsSeparator => Entry.Metadata.GetValueOrDefault("EntryType") == "Separator";

    public ImageSource? IconSource
    {
        get { RequestIconLoad(); return _iconSource; }
    }

    public string DeletedAtText => _localization.Format("DeletedAt", Entry.Metadata.TryGetValue("DeletedAt", out var deletedAt) ? deletedAt : string.Empty);

    public string PermanentDeleteConfirmationText => _localization.Format("PermanentDeletePrompt", DisplayName);

    public double CardOpacity => IsDeleted ? 0.6 : 1.0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanDelete))]
    [NotifyPropertyChangedFor(nameof(CanUndoDelete))]
    [NotifyPropertyChangedFor(nameof(CanPermanentlyDelete))]
    [NotifyPropertyChangedFor(nameof(CanEdit))]
    [NotifyPropertyChangedFor(nameof(CanMove))]
    [NotifyPropertyChangedFor(nameof(CanMoveDown))]
    [NotifyPropertyChangedFor(nameof(CanMoveUp))]
    [NotifyPropertyChangedFor(nameof(CanToggle))]
    [NotifyPropertyChangedFor(nameof(ShowDelete))]
    [NotifyPropertyChangedFor(nameof(ShowUndoDelete))]
    [NotifyPropertyChangedFor(nameof(ShowPermanentDelete))]
    [NotifyPropertyChangedFor(nameof(ShowEdit))]
    [NotifyPropertyChangedFor(nameof(ShowMove))]
    [NotifyPropertyChangedFor(nameof(ShowToggle))]
    [NotifyPropertyChangedFor(nameof(CardOpacity))]
    public partial bool IsDeleted { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanDelete))]
    [NotifyPropertyChangedFor(nameof(CanUndoDelete))]
    [NotifyPropertyChangedFor(nameof(CanPermanentlyDelete))]
    [NotifyPropertyChangedFor(nameof(CanEdit))]
    [NotifyPropertyChangedFor(nameof(CanMove))]
    [NotifyPropertyChangedFor(nameof(CanMoveDown))]
    [NotifyPropertyChangedFor(nameof(CanMoveUp))]
    [NotifyPropertyChangedFor(nameof(CanToggle))]
    public partial bool IsBusy { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanDelete))]
    [NotifyPropertyChangedFor(nameof(CanUndoDelete))]
    [NotifyPropertyChangedFor(nameof(CanPermanentlyDelete))]
    [NotifyPropertyChangedFor(nameof(CanEdit))]
    [NotifyPropertyChangedFor(nameof(CanToggle))]
    public partial bool IsStateUncertain { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ToggleLabel))]
    public partial bool IsEnabled { get; set; }

    [ObservableProperty]
    public partial bool IsExpanded { get; set; }

    [ObservableProperty]
    public partial bool IsPermanentDeleteFlyoutOpen { get; set; }

    [RelayCommand]
    private void ClosePermanentDeleteFlyout()
    {
        IsPermanentDeleteFlyoutOpen = false;
    }

    public void Update(SpecialMenuEntry entry)
    {
        if (!IsStateUncertain && IsEnabled == entry.IsEnabled && MenuListData.Equivalent(Entry, entry)) return;
        _stateVersion++;
        IsStateUncertain = false;
        Entry = entry;
        _suppressSync = true;
        try
        {
            IsEnabled = entry.IsEnabled;
            var newIsDeleted = entry.Metadata.TryGetValue("IsDeleted", out var deleted) && bool.TryParse(deleted, out var isDeleted) && isDeleted;
            if (IsDeleted != newIsDeleted)
            {
                IsDeleted = newIsDeleted;
            }
        }
        finally
        {
            _suppressSync = false;
        }

        OnPropertyChanged(nameof(DisplayName));
        OnPropertyChanged(nameof(KeyName));
        OnPropertyChanged(nameof(Subtitle));
        OnPropertyChanged(nameof(Detail));
        OnPropertyChanged(nameof(HasDetail));
        OnPropertyChanged(nameof(IsReadOnlyPackagedShellNew));
        OnPropertyChanged(nameof(IsReadOnlyOpenWith));
        OnPropertyChanged(nameof(HasRegistrationNotice));
        OnPropertyChanged(nameof(RegistrationNotice));
        RefreshMonitoringProperties();
        OnPropertyChanged(nameof(RegistrationToolTip));
        OnPropertyChanged(nameof(ReadOnlyLabel));
        OnPropertyChanged(nameof(ReadOnlyToolTip));
        OnPropertyChanged(nameof(ProviderSummary));
        OnPropertyChanged(nameof(CreationSummary));
        OnPropertyChanged(nameof(CanDelete));
        OnPropertyChanged(nameof(CanUndoDelete));
        OnPropertyChanged(nameof(CanPermanentlyDelete));
        OnPropertyChanged(nameof(CanEdit));
        OnPropertyChanged(nameof(CanMove));
        OnPropertyChanged(nameof(CanMoveDown));
        OnPropertyChanged(nameof(CanMoveUp));
        OnPropertyChanged(nameof(CanToggle));
        OnPropertyChanged(nameof(ShowDelete));
        OnPropertyChanged(nameof(ShowUndoDelete));
        OnPropertyChanged(nameof(ShowPermanentDelete));
        OnPropertyChanged(nameof(ShowEdit));
        OnPropertyChanged(nameof(ShowMove));
        OnPropertyChanged(nameof(ShowToggle));
        OnPropertyChanged(nameof(IsSeparator));
        var iconKey = $"{Entry.IconPath}\u001f{Entry.IconIndex}\u001f{Entry.TargetPath ?? Entry.Path}";
        if (_iconRequestKey is not null && !string.Equals(_iconRequestKey, iconKey, StringComparison.Ordinal))
        {
            _iconRequestKey = null;
            ++_iconLoadGeneration;
            _iconSource = null;
            OnPropertyChanged(nameof(IconSource));
        }
        OnPropertyChanged(nameof(DeletedAtText));
        OnPropertyChanged(nameof(CardOpacity));
    }

    public void RefreshLocalization()
    {
        RefreshMonitoringProperties();
        OnPropertyChanged(nameof(OpenWithReadOnlyText));
        OnPropertyChanged(nameof(RegistrationNotice));
        OnPropertyChanged(nameof(RegistrationToolTip));
        OnPropertyChanged(nameof(ToggleLabel));
        OnPropertyChanged(nameof(DisplayName));
        OnPropertyChanged(nameof(Subtitle));
        OnPropertyChanged(nameof(ReadOnlyLabel));
        OnPropertyChanged(nameof(ReadOnlyToolTip));
        OnPropertyChanged(nameof(ProviderSummary));
        OnPropertyChanged(nameof(CreationSummary));
        OnPropertyChanged(nameof(DeletedAtText));
    }

    private void RefreshMonitoringProperties()
    {
        OnPropertyChanged(nameof(HasPersistentProtection));
        OnPropertyChanged(nameof(ShowProtection));
        OnPropertyChanged(nameof(CanReviewOpenWith));
        OnPropertyChanged(nameof(ProtectionText));
        OnPropertyChanged(nameof(ProtectionToolTip));
        OnPropertyChanged(nameof(MonitoringText));
        OnPropertyChanged(nameof(HasMonitoringText));
        OnPropertyChanged(nameof(ShowOpenWithReview));
        OnPropertyChanged(nameof(OpenWithApprovalsText));
    }

    partial void OnIsBusyChanged(bool value) => OnPropertyChanged(nameof(CanReviewOpenWith));
    partial void OnIsStateUncertainChanged(bool value) => OnPropertyChanged(nameof(CanReviewOpenWith));

    public void SetMoveAvailability(bool canMoveUp, bool canMoveDown)
    {
        if (_canMoveUp == canMoveUp && _canMoveDown == canMoveDown)
        {
            return;
        }

        _canMoveUp = canMoveUp;
        _canMoveDown = canMoveDown;
        OnPropertyChanged(nameof(CanMoveUp));
        OnPropertyChanged(nameof(CanMoveDown));
        OnPropertyChanged(nameof(ShowMove));
    }

    private void RequestIconLoad()
    {
        var fallbackFilePath = Entry.TargetPath ?? Entry.Path;
        var requestKey = $"{Entry.IconPath}\u001f{Entry.IconIndex}\u001f{fallbackFilePath}";
        if (string.Equals(_iconRequestKey, requestKey, StringComparison.Ordinal))
        {
            return;
        }

        _iconRequestKey = requestKey;
        var generation = ++_iconLoadGeneration;
        _ = LoadIconAsync(generation, Entry.IconPath, Entry.IconIndex, fallbackFilePath);
    }

    private async Task LoadIconAsync(int generation, string? iconPath, int iconIndex, string? fallbackFilePath)
    {
        try
        {
            var icon = await _iconPreviewService.GetIconAsync(iconPath, iconIndex, fallbackFilePath);
            if (generation != _iconLoadGeneration)
            {
                return;
            }

            _iconSource = icon;
            OnPropertyChanged(nameof(IconSource));
        }
        catch (Exception ex)
        {
            FrontendDebugLog.Info(
                "SpecialMenuItemViewModel",
                $"Icon load skipped. ItemId={Id}, Message={ex.Message}");
        }
    }

    partial void OnIsEnabledChanged(bool oldValue, bool newValue)
    {
        if (_suppressSync || oldValue == newValue)
        {
            return;
        }

        if (IsBusy || IsStateUncertain)
        {
            Revert(oldValue);
            return;
        }

        IsBusy = true;
        _ = SyncAsync(oldValue, newValue);
    }

    private async Task SyncAsync(bool oldValue, bool newValue)
    {
        var version = _stateVersion;
        try
        {
            await ToggleBusyPresentation.WaitForFirstFrameAsync();
            if (!await _setEnabledAsync(this, newValue) && version == _stateVersion && !IsStateUncertain)
            {
                Revert(oldValue);
            }
        }
        catch
        {
            if (version == _stateVersion && !IsStateUncertain) Revert(oldValue);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void Revert(bool value)
    {
        _suppressSync = true;
        try
        {
            IsEnabled = value;
        }
        finally
        {
            _suppressSync = false;
        }
    }
}
