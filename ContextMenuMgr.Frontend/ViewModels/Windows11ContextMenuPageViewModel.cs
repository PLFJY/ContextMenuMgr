using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Windows.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ContextMenuMgr.Contracts;
using ContextMenuMgr.Frontend.Services;

namespace ContextMenuMgr.Frontend.ViewModels;

/// <summary>
/// Represents the windows11 Context Menu Page View Model.
/// </summary>
public partial class Windows11ContextMenuPageViewModel : ObservableObject, IDisposable
{
    private const int RebuildDebounceMilliseconds = 120;
    private readonly Windows11ContextMenuService _service;
    private readonly LocalizationService _localization;
    private readonly ContextMenuWorkspaceService _workspace;
    private readonly GlobalSearchNavigationFilterService _globalSearchFilterService;
    private readonly FrontendSettingsService _settingsService;
    private readonly ContextMenuItemActionsService _actionsService;
    private readonly DelayedLoadingPresentation _loadingPresentation = new();
    private CancellationTokenSource? _rebuildCts;

    /// <summary>
    /// Initializes a new instance of the <see cref="Windows11ContextMenuPageViewModel"/> class.
    /// </summary>
    public Windows11ContextMenuPageViewModel(
        Windows11ContextMenuService service,
        LocalizationService localization,
        ContextMenuWorkspaceService workspace,
        GlobalSearchNavigationFilterService globalSearchFilterService,
        FrontendSettingsService settingsService,
        ContextMenuItemActionsService actionsService)
    {
        _service = service;
        _localization = localization;
        _workspace = workspace;
        _globalSearchFilterService = globalSearchFilterService;
        _settingsService = settingsService;
        _actionsService = actionsService;
        _loadingPresentation.PropertyChanged += OnLoadingPresentationChanged;

        ItemsView = new ListCollectionView(Items);
        ItemsView.Filter = FilterItem;
        ItemsView.SortDescriptions.Add(new SortDescription(nameof(Windows11ContextMenuItemViewModel.DisplayName), ListSortDirection.Ascending));
        ((ListCollectionView)ItemsView).IsLiveSorting = true;
        ((ListCollectionView)ItemsView).IsLiveFiltering = true;
        foreach (var property in new[] { nameof(Windows11ContextMenuItemViewModel.DisplayName), nameof(Windows11ContextMenuItemViewModel.PublisherName),
            nameof(Windows11ContextMenuItemViewModel.ContextTypesText), nameof(Windows11ContextMenuItemViewModel.UserNote) })
            ((ListCollectionView)ItemsView).LiveFilteringProperties.Add(property);

        _localization.LanguageChanged += OnLanguageChanged;
        _service.ItemsChanged += OnItemsChanged;
        _globalSearchFilterService.FilterRequested += OnGlobalSearchFilterRequested;
        _workspace.Items.CollectionChanged += OnWorkspaceItemsChanged;
        foreach (var item in _workspace.Items)
        {
            item.PropertyChanged += OnWorkspaceItemPropertyChanged;
        }

        if (_service.IsSupported)
        {
            if (_service.CurrentItems.Count > 0)
            {
                RebuildItems(_service.CurrentItems);
            HasLoadError = !_service.IsSnapshotComplete;
            }
            else
            {
                _ = EnsureLoadedAsync();
            }
        }

        ApplyPendingGlobalSearchFilter();
    }

    /// <summary>
    /// Gets the items.
    /// </summary>
    public ObservableCollection<Windows11ContextMenuItemViewModel> Items { get; } = [];

    /// <summary>
    /// Gets the items View.
    /// </summary>
    public ICollectionView ItemsView { get; }

    /// <summary>
    /// Gets or sets a value indicating whether loading.
    /// </summary>
    [ObservableProperty]
    public partial bool IsLoading { get; set; }

    /// <summary>
    /// Gets or sets the search Text.
    /// </summary>
    [ObservableProperty]
    public partial string SearchText { get; set; } = string.Empty;

    public string Title => _localization.Translate("Windows11PageTitle");

    public string Description => _localization.Translate("Windows11PageDescription");

    public string SearchLabel => _localization.Translate("SearchLabel");

    public string LoadingItemsText => _localization.Translate("LoadingItemsText");

    public string EmptyItemsText => _localization.Translate("Windows11NoItems");

    public string RefreshText => _localization.Translate("Refresh");
    public string ItemCountText => _localization.Format("Windows11ItemCount", ItemsView.Cast<object>().Count());
    public string DisplayModeText => _localization.Translate("DisplayMode");
    public string CompactViewText => _localization.Translate("CompactView");
    public string DetailedViewText => _localization.Translate("DetailedView");
    public string CompactViewTooltip => _localization.Translate("CompactViewTooltip");
    public string DetailedViewTooltip => _localization.Translate("DetailedViewTooltip");

    public bool IsCompactView
    {
        get => _settingsService.Current.Windows11ContextMenuListViewMode == ContextMenuListViewMode.Compact;
        set
        {
            if (!value || IsCompactView) return;
            _settingsService.UpdateWindows11ContextMenuListViewMode(ContextMenuListViewMode.Compact);
            OnPropertyChanged(nameof(IsCompactView));
            OnPropertyChanged(nameof(IsDetailedView));
        }
    }

    public bool IsDetailedView
    {
        get => _settingsService.Current.Windows11ContextMenuListViewMode == ContextMenuListViewMode.Detailed;
        set
        {
            if (!value || IsDetailedView) return;
            _settingsService.UpdateWindows11ContextMenuListViewMode(ContextMenuListViewMode.Detailed);
            OnPropertyChanged(nameof(IsCompactView));
            OnPropertyChanged(nameof(IsDetailedView));
        }
    }
    public string LoadErrorText => _localization.Translate(_service.HasSnapshot && !_service.IsSnapshotComplete
        ? "MenuListIncompleteStatus" : "Windows11LoadFailed");

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsListEmpty))]
    [NotifyPropertyChangedFor(nameof(ShowListContent))]
    [NotifyPropertyChangedFor(nameof(ShowListPlaceholder))]
    public partial bool HasLoadError { get; set; }

    public bool IsSupported => _service.IsSupported;

    public bool IsListLoading => !_service.HasSnapshot && _loadingPresentation.IsVisible;

    public bool ShowListContent => !IsListLoading && !IsListEmpty;

    public bool IsListEmpty => !HasLoadError && !IsListLoading && !IsLoading
        && !ItemsView.Cast<object>().Any();

    public bool ShowListPlaceholder => IsListLoading || IsListEmpty;

    /// <summary>
    /// Refreshes async.
    /// </summary>
    [RelayCommand]
    public async Task RefreshAsync()
    {
        if (!_service.IsSupported || IsLoading)
        {
            return;
        }

        IsLoading = true;
        HasLoadError = false;
        try
        {
            await _service.RefreshAsync(CancellationToken.None);
            RebuildItems(_service.CurrentItems);
            HasLoadError = !_service.IsSnapshotComplete;
        }
        catch (Exception ex)
        {
            HasLoadError = true;
            FrontendDebugLog.Warning(nameof(Windows11ContextMenuPageViewModel), ex.ToString());
        }
        finally
        {
            IsLoading = false;
        }
    }

    partial void OnSearchTextChanged(string value)
    {
        ItemsView.Refresh();
        RefreshListPlaceholderState();
    }

    private void OnGlobalSearchFilterRequested(object? sender, GlobalSearchFilterRequestedEventArgs e)
    {
        if (!e.IsWindows11)
        {
            return;
        }

        ApplyGlobalSearchFilter(e.FilterText, e.ItemId);
        _globalSearchFilterService.ConsumePendingWindows11Request();
    }

    private void ApplyPendingGlobalSearchFilter()
    {
        var pending = _globalSearchFilterService.ConsumePendingWindows11Request();
        if (pending is not null)
        {
            ApplyGlobalSearchFilter(pending.FilterText, pending.ItemId);
        }
    }

    private void ApplyGlobalSearchFilter(string filterText, string? itemId)
    {
        if (string.IsNullOrWhiteSpace(filterText))
        {
            return;
        }

        SearchText = filterText;
        ItemsView.Refresh();
        RefreshListPlaceholderState();

        FrontendDebugLog.Info(
            nameof(Windows11ContextMenuPageViewModel),
            "GlobalSearchFilterApplied: "
            + "Page/ViewModel=Windows11ContextMenuPageViewModel, "
            + "Category=<null>, "
            + "IsWindows11=True, "
            + $"ItemId={itemId ?? "<null>"}, "
            + $"FilterText='{SanitizeLogText(filterText)}'.");
    }

    partial void OnIsLoadingChanged(bool value)
    {
        _loadingPresentation.Update(value);
        RefreshListPlaceholderState();
    }

    private void OnLoadingPresentationChanged(object? sender, PropertyChangedEventArgs e) => RefreshListPlaceholderState();

    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(Description));
        OnPropertyChanged(nameof(SearchLabel));
        OnPropertyChanged(nameof(LoadingItemsText));
        OnPropertyChanged(nameof(EmptyItemsText));
        OnPropertyChanged(nameof(RefreshText));
        OnPropertyChanged(nameof(DisplayModeText));
        OnPropertyChanged(nameof(CompactViewText));
        OnPropertyChanged(nameof(DetailedViewText));
        OnPropertyChanged(nameof(CompactViewTooltip));
        OnPropertyChanged(nameof(DetailedViewTooltip));
        OnPropertyChanged(nameof(ItemCountText));
        OnPropertyChanged(nameof(LoadErrorText));
        ItemsView.Refresh();
        RefreshListPlaceholderState();
    }

    private async Task EnsureLoadedAsync()
    {
        try
        {
            await _service.RestoreCacheAsync(CancellationToken.None);
            IsLoading = !_service.HasSnapshot;
            await _service.EnsureLoadedAsync(CancellationToken.None);
            RebuildItems(_service.CurrentItems);
            HasLoadError = !_service.IsSnapshotComplete;
        }
        catch (Exception ex)
        {
            HasLoadError = true;
            FrontendDebugLog.Warning(nameof(Windows11ContextMenuPageViewModel), ex.ToString());
        }
        finally
        {
            IsLoading = false;
        }
    }

    private void OnItemsChanged(object? sender, EventArgs e)
    {
        // Debounce rebuilds: the service can raise ItemsChanged repeatedly while
        // scanning, and rebuilding rebuilds every grouped item view model.
        _rebuildCts?.Cancel();
        _rebuildCts?.Dispose();
        var cts = _rebuildCts = new CancellationTokenSource();
        _ = DebouncedRebuildItemsAsync(cts);
    }

    private async Task DebouncedRebuildItemsAsync(CancellationTokenSource cts)
    {
        try
        {
            await Task.Delay(RebuildDebounceMilliseconds, cts.Token);
            if (cts.IsCancellationRequested || !ReferenceEquals(_rebuildCts, cts))
            {
                return;
            }

            RebuildItems(_service.CurrentItems);
            HasLoadError = !_service.IsSnapshotComplete;
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            FrontendDebugLog.Warning(
                nameof(Windows11ContextMenuPageViewModel),
                $"RebuildItems failed: {ex}");
        }
    }

    private void RebuildItems(IReadOnlyList<Windows11ContextMenuItemDefinition> items)
    {
        var pendingApprovalKeys = GetPendingApprovalKeys();

        var existing = Items.ToDictionary(item => CreateLogicalGroupKey(item.Definitions[0]), StringComparer.OrdinalIgnoreCase);
        var target = new List<Windows11ContextMenuItemViewModel>();
        foreach (var group in items.GroupBy(CreateLogicalGroupKey, StringComparer.OrdinalIgnoreCase)
                     .OrderBy(group => group.First().Package.DisplayName, StringComparer.CurrentCultureIgnoreCase))
        {
            if (!existing.Remove(group.Key, out var row))
                row = new Windows11ContextMenuItemViewModel(group.ToArray(), _service, _localization, _settingsService, _actionsService);
            else row.UpdateDefinitions(group.ToArray());
            row.RefreshPendingApproval(group.Any(definition => pendingApprovalKeys.Contains(ApprovalKey(definition))));
            target.Add(row);
        }
        IncrementalCollection.Apply(Items, target);
        foreach (var removed in existing.Values) removed.Dispose();
        RefreshListPlaceholderState();
    }

    private static string CreateLogicalGroupKey(Windows11ContextMenuItemDefinition item)
    {
        if (item.SourceKind == Windows11ContextMenuSourceKind.SystemCommandStore)
        {
            return string.Join("|", "win11-system", item.Entry?.KeyName ?? item.Id);
        }

        return "win11-app|" + item.Package.FamilyName;
    }

    private static string ApprovalKey(Windows11ContextMenuItemDefinition item) => item.Entry is not null
        ? ContextMenuApprovalIdentity.CreateLogicalItemKey(item.Entry)
        : ContextMenuApprovalIdentity.CreateWindows11LogicalItemKey(item.Package.FamilyName, item.ComServer.Id);

    private bool FilterItem(object obj)
    {
        return obj is Windows11ContextMenuItemViewModel item
               && ContextMenuSearchMatcher.MatchesWindows11Item(item, SearchText);
    }

    private static string SanitizeLogText(string? text)
    {
        return (text ?? string.Empty)
            .Replace("\r", "\\r", StringComparison.Ordinal)
            .Replace("\n", "\\n", StringComparison.Ordinal);
    }

    /// <summary>
    /// Executes dispose.
    /// </summary>
    public void Dispose()
    {
        _loadingPresentation.PropertyChanged -= OnLoadingPresentationChanged;
        _loadingPresentation.Dispose();
        _rebuildCts?.Cancel();
        _rebuildCts?.Dispose();
        _rebuildCts = null;
        _localization.LanguageChanged -= OnLanguageChanged;
        _service.ItemsChanged -= OnItemsChanged;
        _globalSearchFilterService.FilterRequested -= OnGlobalSearchFilterRequested;
        _workspace.Items.CollectionChanged -= OnWorkspaceItemsChanged;
        foreach (var item in _workspace.Items)
        {
            item.PropertyChanged -= OnWorkspaceItemPropertyChanged;
        }

        foreach (var item in Items)
        {
            item.Dispose();
        }
    }

    private HashSet<string> GetPendingApprovalKeys()
    {
        return _workspace.Items
            .Where(static item => item.IsPendingApproval && item.IsWindows11ContextMenu)
            .Select(static item => ContextMenuApprovalIdentity.CreateLogicalItemKey(item.Entry))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    private void RefreshPendingApprovalStates()
    {
        var pendingApprovalKeys = GetPendingApprovalKeys();
        foreach (var item in Items)
        {
            item.RefreshPendingApproval(item.Definitions.Any(definition => pendingApprovalKeys.Contains(ApprovalKey(definition))));
        }
    }

    private void OnWorkspaceItemsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.NewItems is not null)
        {
            foreach (ContextMenuItemViewModel item in e.NewItems)
            {
                item.PropertyChanged += OnWorkspaceItemPropertyChanged;
            }
        }

        if (e.OldItems is not null)
        {
            foreach (ContextMenuItemViewModel item in e.OldItems)
            {
                item.PropertyChanged -= OnWorkspaceItemPropertyChanged;
            }
        }

        RefreshPendingApprovalStates();
        RefreshListPlaceholderState();
    }

    private void OnWorkspaceItemPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ContextMenuItemViewModel.IsPendingApproval)
            or nameof(ContextMenuItemViewModel.IsWindows11ContextMenu))
        {
            RefreshPendingApprovalStates();
        }
    }

    private void RefreshListPlaceholderState()
    {
        OnPropertyChanged(nameof(ItemCountText));
        OnPropertyChanged(nameof(LoadErrorText));
        OnPropertyChanged(nameof(IsListLoading));
        OnPropertyChanged(nameof(ShowListContent));
        OnPropertyChanged(nameof(IsListEmpty));
        OnPropertyChanged(nameof(ShowListPlaceholder));
    }
}
