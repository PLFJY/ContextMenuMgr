using System.Collections.ObjectModel;
using System.IO;
using System.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using ContextMenuMgr.Contracts;
using ContextMenuMgr.Frontend.ViewModels;

namespace ContextMenuMgr.Frontend.Services;

/// <summary>
/// Represents the context Menu Workspace Service.
/// </summary>
public partial class ContextMenuWorkspaceService : ObservableObject, IAsyncDisposable
{
    private readonly IInfoBarService? _infoBarService;
    private readonly WorkspaceNotificationState _notificationState;
    private readonly IBackendClient _backendClient;
    private readonly IBackendServiceManager _backendServiceManager;
    private readonly ContextMenuItemActionsService _itemActionsService;
    private readonly ContextMenuDeepAnalysisService _deepAnalysisService;
    private readonly ShellSubMenuDialogService _shellSubMenuDialogService;
    private readonly DetailedEditMenuDialogService _detailedEditMenuDialogService;
    private readonly IconPreviewService _iconPreviewService;
    private readonly LocalizationService _localization;
    private readonly FrontendSettingsService _settingsService;
    private readonly TrayHostProcessService _trayHostProcessService;
    private readonly PortablePackageTrustService _portablePackageTrustService;
    private readonly Dictionary<string, (ContextMenuDecision Decision, DateTimeOffset RetryAfterUtc)> _uncertainDecisions = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _decisionsInProgress = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _decisionSync = new();
    private readonly HashSet<string> _deleteOperations = new(StringComparer.OrdinalIgnoreCase);
    private readonly SemaphoreSlim _initializeLock = new(1, 1);
    private readonly SemaphoreSlim _wpsOfficeApprovalRefreshLock = new(1, 1);
    private readonly CancellationTokenSource _shutdownCts = new();
    private CancellationTokenSource? _wpsOfficeApprovalRefreshCts;
    private Task? _wpsOfficeApprovalRefreshTask;
    private readonly Dictionary<string, BackendNotification> _notificationQueries = new(StringComparer.OrdinalIgnoreCase);
    private Task? _refreshTask;
    private int _refreshGeneration;
    private bool _hasSnapshot;
    private bool _hasWpsSnapshot;
    public bool HasSnapshot => _hasSnapshot;
    [ObservableProperty] public partial bool IsScanning { get; private set; }
    private bool _notificationsInitialized;
    private bool _fullyInitialized;
    private bool _uiStateActive;
#if !CONTEXTMENUMGR_IN_PROCESS
    private bool _trayHostEnsured;
#endif
    private ServiceAttentionState _serviceAttentionState = ServiceAttentionState.None;

    /// <summary>
    /// Initializes a new instance of the <see cref="ContextMenuWorkspaceService"/> class.
    /// </summary>
    public ContextMenuWorkspaceService(
        IBackendClient backendClient,
        IBackendServiceManager backendServiceManager,
        ContextMenuItemActionsService itemActionsService,
        ContextMenuDeepAnalysisService deepAnalysisService,
        ShellSubMenuDialogService shellSubMenuDialogService,
        DetailedEditMenuDialogService detailedEditMenuDialogService,
        IconPreviewService iconPreviewService,
        LocalizationService localization,
        FrontendSettingsService settingsService,
        TrayHostProcessService trayHostProcessService,
        PortablePackageTrustService portablePackageTrustService,
        IInfoBarService? infoBarService = null)
    {
        _infoBarService = infoBarService;
        _backendClient = backendClient;
        _backendServiceManager = backendServiceManager;
        _itemActionsService = itemActionsService;
        _deepAnalysisService = deepAnalysisService;
        _shellSubMenuDialogService = shellSubMenuDialogService;
        _detailedEditMenuDialogService = detailedEditMenuDialogService;
        _iconPreviewService = iconPreviewService;
        _localization = localization;
        _notificationState = new WorkspaceNotificationState(localization);
        _notificationState.PendingApprovalDetected += (_, item) => PendingApprovalDetected?.Invoke(this, item);
        _settingsService = settingsService;
        _trayHostProcessService = trayHostProcessService;
        _portablePackageTrustService = portablePackageTrustService;
        _backendClient.NotificationReceived += OnBackendNotificationReceived;
        OpenWithReviews = new OpenWithReviewQueueService(backendClient, localization, _shutdownCts.Token);
        _backendClient.ItemsRemoved += OnItemsRemoved;
        ConnectionStatus = _localization.Translate("ConnectingStatus");
    }

    partial void OnIsBackendReadyChanged(bool value)
    {
        foreach (var item in Items.Concat(WpsOfficeApprovalItems)) item.IsBackendAvailable = value;
    }

    public event EventHandler<ContextMenuEntry>? PendingApprovalDetected;

    /// <summary>
    /// Gets the items.
    /// </summary>
    public ObservableCollection<ContextMenuItemViewModel> Items { get; } = [];

    public ObservableCollection<ContextMenuItemViewModel> WpsOfficeApprovalItems { get; } = [];

    public OpenWithReviewQueueService OpenWithReviews { get; }

    /// <summary>
    /// Gets the notifications.
    /// </summary>
    public ObservableCollection<ToastNotificationViewModel> Notifications => _notificationState.Notifications;

    /// <summary>
    /// Gets or sets the connection Status.
    /// </summary>
    [ObservableProperty]
    public partial string ConnectionStatus { get; set; }

    [ObservableProperty]
    public partial bool IsLoading { get; private set; }

    [ObservableProperty]
    public partial bool IsServiceBootstrapInProgress { get; private set; }

    [ObservableProperty]
    public partial bool IsBackendReady { get; private set; }

    [ObservableProperty]
    public partial string MenuLoadFailureText { get; private set; } = string.Empty;

    public bool HasMenuLoadFailure => !string.IsNullOrWhiteSpace(MenuLoadFailureText);

    /// <summary>
    /// Gets or sets the service Attention Text.
    /// </summary>
    [ObservableProperty]
    public partial string ServiceAttentionText { get; private set; } = string.Empty;

    /// <summary>
    /// Initializes async.
    /// </summary>
    public async Task InitializeAsync(bool suppressBootstrapPrompt = false)
    {
        await _initializeLock.WaitAsync();
        try
        {
            if (_fullyInitialized)
            {
                return;
            }

            FrontendDebugLog.Info(
                "ContextMenuWorkspaceService",
                $"InitializeAsync started. SuppressBootstrapPrompt={suppressBootstrapPrompt}");

            if (!_hasSnapshot)
            {
                var cached = await _backendClient.ReadCachedListAsync<ContextMenuEntry>(new PipeRequest { Command = PipeCommand.GetSnapshot }, _shutdownCts.Token);
                if (cached is not null)
                {
                    ApplySnapshot(cached, notify: false);
                    ConnectionStatus = _localization.Translate("MenuListCachedStatus");
                }
            }
            if (await EnsureBackendReadyAsync(suppressBootstrapPrompt))
            {
                await SyncBackendLogLevelAsync();
#if !CONTEXTMENUMGR_IN_PROCESS
                await SyncTrayHostLogLevelAsync();
#endif
                await EnsureNotificationConnectionAsync();
#if !CONTEXTMENUMGR_IN_PROCESS
                StartWpsOfficeApprovalRefreshLoop();
#endif
                _uiStateActive = true;
                await RefreshAsync();
                _fullyInitialized = true;
                return;
            }

            UpdateServiceAttention(
                _backendServiceManager.IsServiceInstalled()
                    ? ServiceAttentionState.Unavailable
                    : ServiceAttentionState.Missing);
            ConnectionStatus = _localization.Translate("BackendUnavailableStatusStandalone");
        }
        finally
        {
            _initializeLock.Release();
        }
    }

    /// <summary>
    /// Initializes notifications Only Async.
    /// </summary>
    public async Task InitializeNotificationsOnlyAsync(bool suppressBootstrapPrompt = true)
    {
        await _initializeLock.WaitAsync();
        try
        {
            if (_notificationsInitialized)
            {
                return;
            }

            FrontendDebugLog.Info(
                "ContextMenuWorkspaceService",
                $"InitializeNotificationsOnlyAsync started. SuppressBootstrapPrompt={suppressBootstrapPrompt}");

            if (await EnsureBackendReadyAsync(suppressBootstrapPrompt))
            {
                _uiStateActive = false;
                await SyncBackendLogLevelAsync();
#if !CONTEXTMENUMGR_IN_PROCESS
                await SyncTrayHostLogLevelAsync();
#endif
                await EnsureNotificationConnectionAsync();
#if !CONTEXTMENUMGR_IN_PROCESS
                StartWpsOfficeApprovalRefreshLoop();
#endif
                return;
            }

            UpdateServiceAttention(
                _backendServiceManager.IsServiceInstalled()
                    ? ServiceAttentionState.Unavailable
                    : ServiceAttentionState.Missing);
            ConnectionStatus = _localization.Translate("BackendUnavailableStatusStandalone");
        }
        finally
        {
            _initializeLock.Release();
        }
    }

    /// <summary>
    /// Refreshes async.
    /// </summary>
    public Task RefreshAsync()
    {
        if (_refreshTask is { IsCompleted: false }) return _refreshTask;
        return _refreshTask = RefreshCoreAsync();
    }

    private async Task RefreshCoreAsync()
    {
        var generation = ++_refreshGeneration;
        _uiStateActive = true;
        IsScanning = true;
        IsLoading = !_hasSnapshot;
        ClearMenuLoadFailure();
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            var beforeScan = Items.ToDictionary(item => item.Id, item => item.Entry, StringComparer.OrdinalIgnoreCase);
            var snapshot = await _backendClient.GetSnapshotAsync(cts.Token);
            if (generation != _refreshGeneration) return;
            // The frontend works from a backend-authored snapshot so every page
            // stays consistent after a single refresh pass.
            ApplySnapshot(snapshot, beforeScan: beforeScan);
            UpdateServiceAttention(ServiceAttentionState.None);
            ConnectionStatus = _localization.Translate("ConnectedStatus");
            // The normal menu snapshot is ready. WPS approvals are secondary data.
            IsLoading = false;
#if !CONTEXTMENUMGR_IN_PROCESS
            await RefreshWpsOfficeApprovalsAsync();
            await OpenWithReviews.RefreshAsync(_shutdownCts.Token);
#endif
        }
        catch (Exception ex)
        {
            if (generation != _refreshGeneration) return;
            if (BackendOperationHealthClassifier.FromPingResult(await CanReachBackendAsync())
                == BackendOperationHealth.OperationFailed)
            {
                // A successful ping is positive evidence that the service and pipe
                // are alive. Do not send the user to service repair for one failed
                // backend operation such as a snapshot/state-store error.
                UpdateServiceAttention(ServiceAttentionState.None);
                ConnectionStatus = _localization.Format("BackendDataLoadFailedStatus", ex.Message);
                SetMenuLoadFailure(MenuLoadFailureState.DataUnavailable);
            }
            else
            {
                UpdateServiceAttention(
                    _backendServiceManager.IsServiceInstalled()
                        ? ServiceAttentionState.Unavailable
                        : ServiceAttentionState.Missing);
                ConnectionStatus = _localization.Format("BackendUnavailableStatus", ex.Message);
                SetMenuLoadFailure(MenuLoadFailureState.ServiceUnavailable);
            }
        }
        finally
        {
            if (generation == _refreshGeneration) { IsScanning = false; IsLoading = false; }
        }
    }

    public async Task SyncBackendLogLevelAsync()
    {
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            await _backendClient.SetLogLevelAsync(_settingsService.Current.LogLevel.ToRuntimeLogLevel(), cts.Token);
        }
        catch (Exception ex)
        {
            FrontendDebugLog.Warning("ContextMenuWorkspaceService", $"Failed to sync backend log level: {ex.Message}");
        }
    }

    public async Task SyncTrayHostLogLevelAsync()
    {
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            await _trayHostProcessService.SetLogLevelAsync(_settingsService.Current.LogLevel.ToRuntimeLogLevel(), cts.Token);
        }
        catch (Exception ex)
        {
            FrontendDebugLog.Warning("ContextMenuWorkspaceService", $"Failed to sync tray-host log level: {ex.Message}");
        }
    }

    /// <summary>
    /// Sets enabled Async.
    /// </summary>
    public async Task<bool> SetEnabledAsync(ContextMenuItemViewModel item, bool enable)
    {
        if (item.IsToggleOutcomeUncertain)
            return false;
        var isWorkspaceItem = Items.Any(existing => string.Equals(existing.Id, item.Id, StringComparison.OrdinalIgnoreCase));
        var original = item.Entry;

        try
        {
            if (!enable
                && ProtectedMenuItemGuard.IsProtectedOpenItem(item)
                && !await ProtectedMenuItemGuard.ConfirmAsync(_localization))
            {
                return false;
            }

            var resolution = await SetEnabledOperationResolver.ExecuteAsync(
                _backendClient, item.Entry, enable,
                BackendRequestBudgets.ClassicMutation,
                BackendRequestBudgets.MutationOutcomeVerification,
                _shutdownCts.Token);
            if (!ReferenceEquals(item.Entry, original) && item.Entry.IsEnabled == enable)
                return true; // A newer authoritative notification already converged this item.
            if (resolution.Item is { } updated)
            {
                if (isWorkspaceItem)
                {
                    UpsertItem(updated);
                }
                else
                {
                    item.Update(updated);
                }

            }
            if (resolution.Outcome == SetEnabledOutcome.Uncertain)
            {
                if (!ReferenceEquals(item.Entry, original))
                    return item.Entry.IsEnabled == enable;
                item.MarkToggleOutcomeUncertain();
                ConnectionStatus = _localization.Translate("SetEnabledOutcomeUncertainStatus");
                await FrontendMessageBox.ShowErrorAsync(ConnectionStatus, _localization.Translate("WindowTitle"));
                // Preserve the optimistic state until a late notification or refresh.
                return true;
            }
            return resolution.Outcome == SetEnabledOutcome.Applied;
        }

        catch (OperationCanceledException) when (_shutdownCts.IsCancellationRequested)
        {
            return false;
        }
        catch (BackendRequestException ex) when (ex.ErrorCode == PipeErrorCodes.MenuItemRemoved)
        {
            await FrontendMessageBox.ShowInfoAsync(
                _localization.Translate("MenuItemRemovedMessage"),
                _localization.Translate("MenuItemRemovedTitle"));
            return false;
        }
        catch (Exception ex)
        {
            FrontendDebugLog.Error(
                "ContextMenuWorkspaceService",
                ex,
                $"SetEnabledAsync failed for {item.Id}. BackendRegistryPath={item.Entry?.BackendRegistryPath ?? "<none>"}, HandlerClsid={item.Entry?.HandlerClsid ?? "<none>"}.");
            if (RegistryProtectionDialog.IsRegistryProtectionError(ex))
            {
                await RegistryProtectionDialog.ShowAsync(_localization);
                return false;
            }

            var message = _localization.Format("ItemUpdateFailedStatus", item.DisplayName, ex.Message);
            ConnectionStatus = message;
            await FrontendMessageBox.ShowErrorAsync(
                message,
                _localization.Translate("WindowTitle"));
        }

        return false;
    }

    /// <summary>
    /// Executes acknowledge Item State Async.
    /// </summary>
    public async Task<bool> AcknowledgeItemStateAsync(ContextMenuItemViewModel item)
    {
        var original = item.Entry;
        try
        {
            var result = await AcknowledgeOperationResolver.ExecuteAsync(_backendClient, original, _shutdownCts.Token);
            if (!ReferenceEquals(item.Entry, original)) return true;
            if (result.Outcome == AcknowledgementOutcome.Uncertain)
            {
                item.MarkAcknowledgementUncertain();
                ConnectionStatus = _localization.Translate("AcknowledgementUncertain");
                return false;
            }
            if (result.Item is { } updated) UpsertItem(updated);
            else if (result.Removed) RemoveItem(item.Id);
            return result.Outcome == AcknowledgementOutcome.Applied;
        }
        catch (BackendRequestException ex) when (ex.ErrorCode == PipeErrorCodes.MenuItemRemoved)
        {
            return false;
        }
        catch (Exception ex)
        {
            FrontendDebugLog.Error("ContextMenuWorkspaceService", ex, $"AcknowledgeItemStateAsync failed for {item.Id}.");
            ConnectionStatus = _localization.Format("ItemUpdateFailedStatus", item.DisplayName, ex.Message);
            _infoBarService?.ShowInformationalInfoBar(_localization.Translate("WindowTitle"), ConnectionStatus);
            return false;
        }
    }

    /// <summary>
    /// Deletes or Undo Async.
    /// </summary>
    public async Task DeleteOrUndoAsync(ContextMenuItemViewModel item)
    {
        if (item.IsDeleteBusy || item.IsDeleteOutcomeUncertain || !_deleteOperations.Add(item.Id)) return;
        item.IsDeleteBusy = true;
        try
        {
            if (!item.IsDeleted
                && ProtectedMenuItemGuard.IsProtectedOpenItem(item)
                && !await ProtectedMenuItemGuard.ConfirmAsync(_localization))
            {
                return;
            }

            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            var updated = item.IsDeleted
                ? await _backendClient.UndoDeleteAsync(item.Id, cts.Token)
                : await _backendClient.DeleteItemAsync(item.Id, cts.Token, item.Entry);

            if (updated is not null)
            {
                UpsertItem(updated);
            }
            else
            {
                await RefreshAsync();
            }
        }
        catch (BackendRequestException ex) when (ex.ErrorCode == PipeErrorCodes.MenuItemRemoved)
        {
            return;
        }
        catch (Exception ex)
        {
            await HandleItemOperationFailureAsync(
                item,
                item.IsDeleted ? "UndoDeleteFailedStatus" : "DeleteFailedStatus",
                ex,
                item.IsDeleted ? "UndoDeleteAsync" : "DeleteItemAsync");
        }
        finally
        {
            _deleteOperations.Remove(item.Id);
            item.IsDeleteBusy = false;
        }
    }

    public async Task<FileTypeBatchOperationOutcome> DeleteOrUndoFileTypeBatchItemAsync(
        ContextMenuItemViewModel item, CancellationToken cancellationToken, Guid? operationId = null)
    {
        var deleting = !item.IsDeleted;
        if (cancellationToken.IsCancellationRequested)
            return new(FileTypeBatchOperationStatus.Cancelled);
        if (deleting && ProtectedMenuItemGuard.IsProtectedFileTypeBatchDeleteItem(item))
            return new(FileTypeBatchOperationStatus.Skipped);
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
            // Cancellation stops scheduling the next item. A request already sent
            // is allowed to complete its Backend transaction and rollback.
            var updated = deleting
                ? await _backendClient.DeleteFileTypeBatchItemAsync(item.Entry, operationId ?? Guid.NewGuid(), timeout.Token)
                : await _backendClient.UndoDeleteAsync(item.Id, timeout.Token);
            return deleting
                ? updated is { IsDeleted: true, HasBackup: true }
                    ? new(FileTypeBatchOperationStatus.ConfirmedSuccess)
                    : await ReconcileFileTypeBatchOperationAsync(item.Entry, deleting: true)
                : await ReconcileFileTypeBatchOperationAsync(item.Entry, deleting: false);
        }
        catch (BackendRequestException ex)
        {
            var reconciled = await ReconcileFileTypeBatchOperationAsync(item.Entry, deleting);
            return reconciled.Status == FileTypeBatchOperationStatus.ConfirmedFailure
                ? reconciled with { ErrorCode = ex.ErrorCode }
                : reconciled;
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException or TimeoutException)
        {
            return await ReconcileFileTypeBatchOperationAsync(item.Entry, deleting);
        }
        catch (Exception ex)
        {
            FrontendDebugLog.Error(nameof(ContextMenuWorkspaceService), ex,
                $"File-type batch item failed. ItemId={item.Id}.");
            return await ReconcileFileTypeBatchOperationAsync(item.Entry, deleting);
        }
    }

    private async Task<FileTypeBatchOperationOutcome> ReconcileFileTypeBatchOperationAsync(
        ContextMenuEntry expected, bool deleting)
    {
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(12));
            var current = await _backendClient.GetFileTypeBatchItemStateAsync(expected, timeout.Token);
            if (deleting && current is { IsDeleted: true, HasBackup: true }
                || !deleting && current is { IsPresentInRegistry: true, IsDeleted: false })
                return new(FileTypeBatchOperationStatus.ConfirmedSuccess);
            if (deleting && current is { IsPresentInRegistry: true, IsDeleted: false }
                && string.Equals(current.FileTypeBatchFingerprint, expected.FileTypeBatchFingerprint,
                    StringComparison.Ordinal))
                return new(FileTypeBatchOperationStatus.ConfirmedFailure, "PHYSICAL_SOURCE_UNCHANGED");
            return new(FileTypeBatchOperationStatus.Uncertain, "RECONCILIATION_INCONCLUSIVE");
        }
        catch (Exception ex)
        {
            FrontendDebugLog.Warning(nameof(ContextMenuWorkspaceService),
                $"File-type batch reconciliation failed. ItemId={expected.Id}, Error={ex.GetType().Name}.");
            return new(FileTypeBatchOperationStatus.Uncertain, "RECONCILIATION_UNAVAILABLE");
        }
    }

    /// <summary>
    /// Executes permanently Delete Async.
    /// </summary>
    public async Task PermanentlyDeleteAsync(ContextMenuItemViewModel item)
    {
        if (item.IsDeleteBusy || item.IsDeleteOutcomeUncertain || !_deleteOperations.Add(item.Id)) return;
        item.IsDeleteBusy = true;
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            await _backendClient.PurgeDeletedItemAsync(item.Id, cts.Token);
            RemoveItem(item.Id);
        }
        catch (BackendRequestException ex) when (ex.ErrorCode == PipeErrorCodes.MenuItemRemoved)
        {
            return;
        }
        catch (Exception ex)
        {
            await HandleItemOperationFailureAsync(item, "PermanentDeleteFailedStatus", ex, "PurgeDeletedItemAsync");
        }
        finally
        {
            _deleteOperations.Remove(item.Id);
            item.IsDeleteBusy = false;
        }
    }

    public async Task PurgeDeletedItemsAsync(DeletedItemsPurgeRequest request)
    {
        var ids = request.Items.Select(item => item.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var selected = Items.Where(item => ids.Contains(item.Id)).ToArray();
        var reserved = request.Items.Where(item => _deleteOperations.Add(item.Id)).ToArray();
        if (reserved.Length != request.Items.Count)
        {
            foreach (var item in reserved) _deleteOperations.Remove(item.Id);
            _infoBarService?.ShowInformationalInfoBar(_localization.Translate("PurgeDeletedItems"), _localization.Translate("PurgeDeletedItemsBusy"));
            return;
        }
        foreach (var item in selected) item.IsDeleteBusy = true;
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_shutdownCts.Token);
            timeout.CancelAfter(BackendRequestBudgets.ClassicMutation);
            var result = await _backendClient.PurgeDeletedItemsAsync(request, timeout.Token);
            foreach (var purged in result.PurgedItems)
                if (Items.FirstOrDefault(item => item.Id.Equals(purged.Id, StringComparison.OrdinalIgnoreCase)) is { IsDeleted: true } current
                    && current.DeletedAtUtc == purged.DeletedAtUtc) RemoveItem(purged.Id);
            var message = _localization.Format("PurgeDeletedItemsResult", result.PurgedItems.Count,
                result.SkippedItemIds.Count, result.BackupCleanupFailedItemIds.Count);
            ConnectionStatus = message;
            _infoBarService?.ShowInformationalInfoBar(_localization.Translate("PurgeDeletedItems"), message);
        }
        catch (Exception ex) when (!_shutdownCts.IsCancellationRequested
            && ex is OperationCanceledException or TimeoutException or IOException)
        {
            foreach (var item in selected) { item.IsDeleteOutcomeUncertain = true; item.IsDeleteBusy = false; }
            // A fresh complete snapshot can reconcile the records, but cannot prove backup cleanup.
            await RefreshAsync();
            ConnectionStatus = _localization.Translate("PurgeDeletedItemsUncertain");
            _infoBarService?.ShowInformationalInfoBar(_localization.Translate("PurgeDeletedItems"), ConnectionStatus);
        }
        catch (Exception ex)
        {
            FrontendDebugLog.Error(nameof(ContextMenuWorkspaceService), ex, "Bulk deleted-item cleanup failed.");
            await FrontendMessageBox.ShowErrorAsync(_localization.Translate("PurgeDeletedItemsFailed"),
                _localization.Translate("PurgeDeletedItems"));
        }
        finally
        {
            foreach (var item in request.Items) _deleteOperations.Remove(item.Id);
            foreach (var item in selected) item.IsDeleteBusy = false;
        }
    }

    public async Task ResetStateDatabaseAsync(CancellationToken cancellationToken)
    {
        await _backendClient.ResetStateDatabaseAsync(cancellationToken);
#if !CONTEXTMENUMGR_IN_PROCESS
        await OpenWithReviews.RefreshAsync(cancellationToken);
#endif
        _refreshGeneration++;
        _refreshTask = null;
        await RefreshAsync();
    }

    /// <summary>
    /// Applies decision Async.
    /// </summary>
    public async Task ApplyDecisionAsync(ContextMenuItemViewModel item, ContextMenuDecision decision)
    {
        if (decision is ContextMenuDecision.Deny or ContextMenuDecision.Remove
            && ProtectedMenuItemGuard.IsProtectedOpenItem(item)
            && !await ProtectedMenuItemGuard.ConfirmAsync(_localization))
        {
            return;
        }

        await ApplyDecisionAsync(item.Id, decision);
    }

    /// <summary>
    /// Applies decision Async.
    /// </summary>
    public async Task ApplyDecisionAsync(string itemId, ContextMenuDecision decision)
    {
        lock (_decisionSync)
        {
            if (_decisionsInProgress.Contains(itemId)
                || _uncertainDecisions.TryGetValue(itemId, out var uncertain)
                   && uncertain.RetryAfterUtc > DateTimeOffset.UtcNow)
            {
                return;
            }

            _uncertainDecisions.Remove(itemId);
            _decisionsInProgress.Add(itemId);
        }

        using var cts = new CancellationTokenSource(BackendRequestBudgets.ApprovalDecision);
        try
        {
            var updated = await _backendClient.ApplyDecisionAsync(itemId, decision, cts.Token);
            lock (_decisionSync)
            {
                _uncertainDecisions.Remove(itemId);
            }
            var isWpsOfficeApproval = IsWpsOfficeApprovalItemId(itemId);
            if (updated is not null)
            {
                if (isWpsOfficeApproval)
                {
                    UpsertWpsOfficeApprovalItem(updated);
                }
                else
                {
                    UpsertItem(updated);
                }

                _notificationState.RemoveApproval(itemId);
            }
            else
            {
                if (decision == ContextMenuDecision.Remove)
                {
                    RemoveItem(itemId);
                    _notificationState.RemoveApproval(itemId);
                }

                await RefreshAsync();
            }

            if (isWpsOfficeApproval)
            {
                await RefreshWpsOfficeApprovalsAsync();
            }
        }
        catch (Exception ex) when (ex is TimeoutException || ex is OperationCanceledException && cts.IsCancellationRequested)
        {
            FrontendDebugLog.Warning("ContextMenuWorkspaceService", $"ApplyDecisionAsync timed out for {itemId}; verifying backend state. {ex.Message}");
            if (await TryVerifyTimedOutDecisionAsync(itemId, decision))
            {
                return;
            }

            lock (_decisionSync)
            {
                _uncertainDecisions[itemId] = (decision, DateTimeOffset.UtcNow.AddMinutes(1));
            }

            ConnectionStatus = _localization.Translate("DecisionOutcomeUncertainStatus");
            await FrontendMessageBox.ShowErrorAsync(
                _localization.Translate("DecisionOutcomeUncertainStatus"),
                _localization.Translate("WindowTitle"));
        }
        catch (Exception ex)
        {
            FrontendDebugLog.Error("ContextMenuWorkspaceService", ex, $"ApplyDecisionAsync failed for {itemId}.");
            ConnectionStatus = _localization.Format("DecisionApplyFailedStatus", ex.Message);
            await FrontendMessageBox.ShowErrorAsync(
                _localization.Format("DecisionApplyFailedStatus", ex.Message),
                _localization.Translate("WindowTitle"));
        }
        finally
        {
            lock (_decisionSync)
            {
                _decisionsInProgress.Remove(itemId);
            }
        }
    }

    private async Task<bool> TryVerifyTimedOutDecisionAsync(string itemId, ContextMenuDecision decision)
    {
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            if (IsWpsOfficeApprovalItemId(itemId))
            {
                var approvals = await _backendClient.GetWpsOfficePendingApprovalsAsync(cts.Token);
                ApplyWpsOfficeApprovalSnapshot(approvals);
                return !approvals.Any(entry => string.Equals(entry.Id, itemId, StringComparison.OrdinalIgnoreCase)
                                               && entry.IsPendingApproval);
            }

            var snapshot = await _backendClient.GetSnapshotAsync(cts.Token);
            ApplySnapshot(snapshot);
            return IsDecisionApplied(snapshot, itemId, decision);
        }
        catch (Exception ex)
        {
            FrontendDebugLog.Warning("ContextMenuWorkspaceService", $"Decision outcome verification failed for {itemId}: {ex.Message}");
            return false;
        }
    }

    internal static bool IsDecisionApplied(
        IReadOnlyList<ContextMenuEntry> snapshot,
        string itemId,
        ContextMenuDecision decision)
    {
        var item = snapshot.FirstOrDefault(entry => string.Equals(entry.Id, itemId, StringComparison.OrdinalIgnoreCase));
        return decision switch
        {
            ContextMenuDecision.Allow => item is { IsPendingApproval: false, IsEnabled: true },
            ContextMenuDecision.Deny => item is null or { IsPendingApproval: false, IsEnabled: false },
            ContextMenuDecision.Remove => item is null or { IsPendingApproval: false, IsDeleted: true },
            _ => false
        };
    }

    public async Task<bool> RefreshWpsOfficeApprovalsAsync()
    {
        if (!await _wpsOfficeApprovalRefreshLock.WaitAsync(TimeSpan.FromSeconds(1)))
        {
            return false;
        }

        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            if (!_hasWpsSnapshot)
            {
                var cached = await _backendClient.ReadCachedListAsync<ContextMenuEntry>(new PipeRequest {
                    Command = PipeCommand.GetWpsOfficePendingApprovals }, cts.Token);
                if (cached is not null) await System.Windows.Application.Current.Dispatcher.InvokeAsync(() => ApplyWpsOfficeApprovalSnapshot(cached, false));
            }
            var snapshot = await _backendClient.GetWpsOfficePendingApprovalsAsync(cts.Token);
            _hasWpsSnapshot = true;
            await System.Windows.Application.Current.Dispatcher.InvokeAsync(
                () => ApplyWpsOfficeApprovalSnapshot(snapshot));
            return true;
        }
        catch (Exception ex)
        {
            FrontendDebugLog.Warning(
                "ContextMenuWorkspaceService",
                $"RefreshWpsOfficeApprovalsAsync failed: {ex.Message}");
            await System.Windows.Application.Current.Dispatcher.InvokeAsync(
                static () => { });
            return false;
        }
        finally
        {
            _wpsOfficeApprovalRefreshLock.Release();
        }
    }

    /// <summary>
    /// Executes install Or Repair Service Async.
    /// </summary>
    public async Task<BackendServiceBootstrapResult> InstallOrRepairServiceAsync()
    {
        var result = await _backendServiceManager.InstallOrRepairServiceAsync(CancellationToken.None);
        if (result.Success)
        {
            IsBackendReady = true; // Bootstrap success includes verified pipe Ping.
#if !CONTEXTMENUMGR_IN_PROCESS
            _trayHostEnsured = false;
#endif
            UpdateServiceAttention(ServiceAttentionState.None);
            await EnsureTrayHostAsync();
            await RefreshAsync();
            return result;
        }

        return result;
    }

    /// <summary>
    /// Stops monitoring Async.
    /// </summary>
    public async Task<BackendServiceBootstrapResult> StopMonitoringAsync()
    {
        var result = await _backendServiceManager.StopServiceAsync(CancellationToken.None);
        if (result.Success)
        {
            UpdateServiceAttention(ServiceAttentionState.Unavailable);
            ConnectionStatus = _localization.Translate("ServiceStoppedStatus");
        }

        return result;
    }

    /// <summary>
    /// Executes uninstall Service Async.
    /// </summary>
    public Task<BackendServiceBootstrapResult> UninstallServiceAsync()
    {
        return _backendServiceManager.UninstallServiceAsync(CancellationToken.None);
    }

    public Task<BackendServiceBootstrapResult> ForceRemoveServiceAsync()
    {
        return _backendServiceManager.ForceRemoveServiceAsync(CancellationToken.None);
    }

    /// <summary>
    /// Sets service Auto Start Enabled Async.
    /// </summary>
    public Task<BackendServiceBootstrapResult> SetServiceAutoStartEnabledAsync(bool enabled, bool? removePortableServiceOnExit = null)
    {
        return _backendServiceManager.SetServiceAutoStartEnabledAsync(enabled, CancellationToken.None, removePortableServiceOnExit);
    }

    public Task RepairRuntimeDataAclAsync(CancellationToken cancellationToken)
    {
        return _backendClient.RepairRuntimeDataAclAsync(cancellationToken);
    }

    /// <summary>
    /// Executes is Service Installed.
    /// </summary>
    public bool IsServiceInstalled() => _backendServiceManager.IsServiceInstalled();

    public ContextMenuItemActionsService ItemActions => _itemActionsService;

    /// <summary>
    /// Sets shell Attribute Async.
    /// </summary>
    public async Task<bool> SetShellAttributeAsync(ContextMenuItemViewModel item, ContextMenuShellAttribute attribute, bool enable)
    {
        try
        {
            if (ProtectedMenuItemGuard.IsProtectedOpenItem(item)
                && !await ProtectedMenuItemGuard.ConfirmAsync(_localization))
            {
                return false;
            }

            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            var updated = await _backendClient.SetShellAttributeAsync(item.Id, attribute, enable, cts.Token);
            if (updated is not null)
            {
                UpsertItem(updated);
                return true;
            }
        }
        catch (BackendRequestException ex) when (ex.ErrorCode == PipeErrorCodes.MenuItemRemoved)
        {
            return false;
        }
        catch (Exception ex)
        {
            FrontendDebugLog.Error("ContextMenuWorkspaceService", ex, $"SetShellAttributeAsync failed for {item.Id}/{attribute}.");
            if (RegistryProtectionDialog.IsRegistryProtectionError(ex))
            {
                await RegistryProtectionDialog.ShowAsync(_localization);
                return false;
            }

            ConnectionStatus = _localization.Format("ItemUpdateFailedStatus", item.DisplayName, ex.Message);
        }

        return false;
    }

    /// <summary>
    /// Sets display Text Async.
    /// </summary>
    public async Task<bool> SetDisplayTextAsync(ContextMenuItemViewModel item, string textValue)
    {
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            var updated = await _backendClient.SetDisplayTextAsync(item.Id, textValue, cts.Token);
            if (updated is not null)
            {
                UpsertItem(updated);
                return true;
            }
        }
        catch (BackendRequestException ex) when (ex.ErrorCode == PipeErrorCodes.MenuItemRemoved)
        {
            return false;
        }
        catch (Exception ex)
        {
            FrontendDebugLog.Error("ContextMenuWorkspaceService", ex, $"SetDisplayTextAsync failed for {item.Id}.");
            if (RegistryProtectionDialog.IsRegistryProtectionError(ex))
            {
                await RegistryProtectionDialog.ShowAsync(_localization);
                return false;
            }

            ConnectionStatus = _localization.Format("ItemUpdateFailedStatus", item.DisplayName, ex.Message);
        }

        return false;
    }

    public async Task<bool> SetCommandTextAsync(ContextMenuItemViewModel item, string commandText)
    {
        try
        {
            if (ProtectedMenuItemGuard.IsProtectedOpenItem(item)
                && !await ProtectedMenuItemGuard.ConfirmAsync(_localization))
            {
                return false;
            }

            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            var updated = await _backendClient.SetCommandTextAsync(item.Id, commandText, cts.Token);
            if (updated is not null)
            {
                UpsertItem(updated);
                return true;
            }
        }
        catch (BackendRequestException ex) when (ex.ErrorCode == PipeErrorCodes.MenuItemRemoved)
        {
            return false;
        }
        catch (Exception ex)
        {
            FrontendDebugLog.Error("ContextMenuWorkspaceService", ex, $"SetCommandTextAsync failed for {item.Id}.");
            if (RegistryProtectionDialog.IsRegistryProtectionError(ex))
            {
                await RegistryProtectionDialog.ShowAsync(_localization);
                return false;
            }

            ConnectionStatus = _localization.Format("ItemUpdateFailedStatus", item.DisplayName, ex.Message);
        }

        return false;
    }

    public async Task<InterceptionSettings> GetInterceptionSettingsAsync()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        return await _backendClient.GetInterceptionSettingsAsync(cts.Token);
    }

    public async Task<InterceptionSettings> SetInterceptionSettingAsync(string name, bool enabled)
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        return await _backendClient.SetInterceptionSettingAsync(name, enabled, cts.Token);
    }

    /// <summary>
    /// Gets registry Protection Setting Async.
    /// </summary>
    public async Task<RegistryProtectionState> GetRegistryProtectionSettingAsync()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        return await _backendClient.GetRegistryProtectionSettingAsync(cts.Token);
    }

    /// <summary>
    /// Sets registry Protection Setting Async.
    /// </summary>
    public async Task<RegistryProtectionState> SetRegistryProtectionSettingAsync(bool enable)
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        return await _backendClient.SetRegistryProtectionSettingAsync(enable, cts.Token);
    }

    public async Task<bool> GetWin11ModernContextMenuDisabledAsync()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        return await _backendClient.GetWin11ModernContextMenuDisabledAsync(cts.Token);
    }

    public async Task<bool> SetWin11ModernContextMenuDisabledAsync(bool disabled)
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        return await _backendClient.SetWin11ModernContextMenuDisabledAsync(disabled, cts.Token);
    }

    /// <summary>
    /// Gets service Status Text.
    /// </summary>
    public string GetServiceStatusText()
    {
        return (_backendServiceManager.GetServiceStatus()?.ToString() ?? "Missing");
    }

    /// <summary>
    /// Releases resources used by the current instance.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        _shutdownCts.Cancel();
        _wpsOfficeApprovalRefreshCts?.Cancel();
        if (_wpsOfficeApprovalRefreshTask is not null)
        {
            try
            {
                await _wpsOfficeApprovalRefreshTask;
            }
            catch (OperationCanceledException)
            {
            }
        }

        _wpsOfficeApprovalRefreshCts?.Dispose();
        _wpsOfficeApprovalRefreshLock.Dispose();
        _backendClient.NotificationReceived -= OnBackendNotificationReceived;
        _backendClient.ItemsRemoved -= OnItemsRemoved;
        await _backendClient.DisposeAsync();
        _shutdownCts.Dispose();
    }

    private void StartWpsOfficeApprovalRefreshLoop()
    {
        if (_wpsOfficeApprovalRefreshTask is { IsCompleted: false })
        {
            return;
        }

        _wpsOfficeApprovalRefreshCts?.Cancel();
        _wpsOfficeApprovalRefreshCts?.Dispose();
        _wpsOfficeApprovalRefreshCts = new CancellationTokenSource();
        var token = _wpsOfficeApprovalRefreshCts.Token;
        _wpsOfficeApprovalRefreshTask = Task.Run(() => WpsOfficeApprovalRefreshLoopAsync(token), token);
    }

    private async Task WpsOfficeApprovalRefreshLoopAsync(CancellationToken cancellationToken)
    {
        var retryDelay = TimeSpan.FromSeconds(5);
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(retryDelay, cancellationToken);
                var success = await RefreshWpsOfficeApprovalsAsync();
                success = await OpenWithReviews.RefreshAsync(cancellationToken) && success;
                retryDelay = success
                    ? TimeSpan.FromSeconds(15)
                    : TimeSpan.FromSeconds(Math.Min(retryDelay.TotalSeconds * 2, 60));
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                FrontendDebugLog.Warning(
                    "ContextMenuWorkspaceService",
                    $"WpsOfficeApprovalRefreshLoopAsync failed: {ex.Message}");
            }
        }
    }

    private async Task<bool> EnsureBackendReadyAsync(bool suppressBootstrapPrompt)
    {
#if CONTEXTMENUMGR_IN_PROCESS
        try
        {
            using var localReady = CancellationTokenSource.CreateLinkedTokenSource(_shutdownCts.Token);
            localReady.CancelAfter(TimeSpan.FromSeconds(15));
            await _backendClient.ConnectAsync(localReady.Token);
            IsBackendReady = true;
            ClearMenuLoadFailure();
            UpdateServiceAttention(ServiceAttentionState.None);
            ConnectionStatus = _localization.Translate("ConnectedStatus");
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !_shutdownCts.IsCancellationRequested)
        {
            FrontendDebugLog.Error("ContextMenuWorkspaceService", ex, "Local backend initialization failed.");
            UpdateServiceAttention(ServiceAttentionState.Unavailable);
            ConnectionStatus = ex.Message;
            SetMenuLoadFailure(MenuLoadFailureState.ServiceUnavailable);
            return false;
        }
#else
        var probeBackend = true;
        if (RuntimePaths.PackageKind == RuntimePackageKind.Portable)
        {
            var backend = Path.Combine(AppContext.BaseDirectory, "ContextMenuManagerPlus.Service.exe");
            var state = await PortableServiceStartup.WaitForSettledAsync(
                () => PortableServiceStartup.Observe(backend), TimeSpan.FromSeconds(4), _shutdownCts.Token);
            if (state is PortableServiceRegistrationState.PendingDeletion or PortableServiceRegistrationState.Foreign or PortableServiceRegistrationState.Uncertain)
            {
                UpdateServiceAttention(ServiceAttentionState.Unavailable);
                ConnectionStatus = _localization.Translate(state == PortableServiceRegistrationState.PendingDeletion
                    ? "PortableServicePendingDeletion" : "PortableServiceOwnershipUncertain");
                MenuLoadFailureText = ConnectionStatus;
                return false;
            }
            // A service proven absent/stopped cannot answer its pipe. Avoid
            // paying the two-second connection timeout on every portable launch.
            probeBackend = state != PortableServiceRegistrationState.Absent
                && _backendServiceManager.GetServiceStatus() != System.ServiceProcess.ServiceControllerStatus.Stopped;
        }
        if (probeBackend && await CanReachBackendAsync())
        {
            ClearMenuLoadFailure();
            UpdateServiceAttention(ServiceAttentionState.None);
            await EnsureTrayHostAsync();
            return true;
        }

        if (suppressBootstrapPrompt)
        {
            FrontendDebugLog.Info(
                "ContextMenuWorkspaceService",
                "Backend unreachable during silent startup. Skipping elevation/UI prompts.");

            if (_backendServiceManager.IsServiceInstalled())
            {
                var backendReady = await WaitForBackendAsync(TimeSpan.FromSeconds(12));
                FrontendDebugLog.Info(
                    "ContextMenuWorkspaceService",
                    $"Silent startup wait finished. BackendReady={backendReady}");
                UpdateServiceAttention(backendReady ? ServiceAttentionState.None : ServiceAttentionState.Unavailable);
                return backendReady;
            }

            UpdateServiceAttention(ServiceAttentionState.Missing);
            return false;
        }

        UpdateServiceAttention(ServiceAttentionState.Installing);
        ConnectionStatus = _localization.Translate("ServiceBootstrapInProgress");
        BackendServiceBootstrapResult result;
        IsServiceBootstrapInProgress = true;
        ClearMenuLoadFailure();
        try
        {
            result = await _backendServiceManager.InstallOrRepairServiceAsync(CancellationToken.None);
        }
        catch (Exception ex)
        {
            UpdateServiceAttention(
                _backendServiceManager.IsServiceInstalled()
                    ? ServiceAttentionState.Unavailable
                    : ServiceAttentionState.Missing);
            ConnectionStatus = _localization.Format("ServiceInstallFailedDetailed", ex.Message);
            SetMenuLoadFailure(MenuLoadFailureState.ServiceUnavailable);
            await FrontendMessageBox.ShowErrorAsync(
                _localization.Format("ServiceInstallFailedDetailed", ex.Message),
                _localization.Translate("WindowTitle"));
            return false;
        }
        finally
        {
            IsServiceBootstrapInProgress = false;
        }

        if (!result.Success)
        {
            UpdateServiceAttention(
                _backendServiceManager.IsServiceInstalled()
                    ? ServiceAttentionState.Unavailable
                    : ServiceAttentionState.Missing);
            ConnectionStatus = result.Cancelled
                ? _localization.Translate("ServiceOperationCancelled")
                : (string.Equals(result.Code, "PORTABLE_RUNTIME_FILES_BLOCKED", StringComparison.OrdinalIgnoreCase)
                    ? _localization.Translate("PortableRuntimeBlockedWarningText")
                    : _localization.Format("ServiceInstallFailedDetailed", result.Detail));
            SetMenuLoadFailure(result.Cancelled
                ? MenuLoadFailureState.Cancelled
                : MenuLoadFailureState.ServiceUnavailable);

            if (!result.Cancelled)
            {
                if (string.Equals(result.Code, "PORTABLE_RUNTIME_FILES_BLOCKED", StringComparison.OrdinalIgnoreCase))
                {
                    await PromptUnblockPortableRuntimeFilesAndRetryAsync();
                }
                else
                {
                    await FrontendMessageBox.ShowErrorAsync(
                        _localization.Format("ServiceInstallFailedDetailed", result.Detail),
                        _localization.Translate("WindowTitle"));
                }
            }

            return false;
        }

        var ready = await WaitForBackendAsync(TimeSpan.FromSeconds(8));
        UpdateServiceAttention(ready ? ServiceAttentionState.None : ServiceAttentionState.Unavailable);
        ConnectionStatus = ready
            ? _localization.Translate("ServiceInstallSucceeded")
            : _localization.Translate("ServicePipeUnavailableSimple");

        if (ready)
        {
            ClearMenuLoadFailure();
            _trayHostEnsured = false;
            await EnsureTrayHostAsync();
        }
        else
        {
            SetMenuLoadFailure(MenuLoadFailureState.ServiceUnavailable);
        }

        return ready;
#endif
    }

    private async Task PromptUnblockPortableRuntimeFilesAndRetryAsync()
    {
        var shouldUnblock = await FrontendMessageBox.ShowConfirmAsync(
            _localization.Translate("PortableRuntimeBlockedWarningText"),
            _localization.Translate("PortableRuntimeBlockedWarningTitle"),
            _localization.Translate("UnblockPortableFilesAndRetry"),
            _localization.Translate("DialogCancel"));
        if (!shouldUnblock)
        {
            return;
        }

        var unblockReport = await _portablePackageTrustService.UnblockPortableRuntimeFilesAsync(CancellationToken.None);
        if (unblockReport.FailedFiles.Count > 0)
        {
            var failedFiles = string.Join(
                Environment.NewLine,
                unblockReport.FailedFiles.Select(static file => $"{Path.GetFileName(file.FilePath)}: {file.Error}"));
            await FrontendMessageBox.ShowErrorAsync(
                _localization.Format("PortableRuntimeUnblockFailed", failedFiles),
                _localization.Translate("PortableRuntimeBlockedWarningTitle"));
            return;
        }

        await EnsureBackendReadyAsync(suppressBootstrapPrompt: false);
    }

    private async Task<bool> CanReachBackendAsync()
    {
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            await _backendClient.PingAsync(cts.Token);
            IsBackendReady = true;
            return true;
        }
        catch
        {
            IsBackendReady = false;
            return false;
        }
    }

    private async Task EnsureTrayHostAsync()
    {
#if CONTEXTMENUMGR_IN_PROCESS
        return;
#else
        if (_trayHostEnsured)
        {
            return;
        }

        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            await _backendClient.EnsureTrayHostAsync(cts.Token);
            _trayHostEnsured = true;
            await SyncTrayHostLogLevelAsync();
            FrontendDebugLog.Info("ContextMenuWorkspaceService", "EnsureTrayHostAsync succeeded.");
        }
        catch (Exception ex)
        {
            FrontendDebugLog.Error("ContextMenuWorkspaceService", ex, "EnsureTrayHostAsync failed.");
        }
#endif
    }

    /// <summary>
    /// Executes release Ui State.
    /// </summary>
    public void ReleaseUiState()
    {
        _uiStateActive = false;
        _fullyInitialized = false;
        _hasSnapshot = false;
        _refreshGeneration++;
        _refreshTask = null;
        foreach (var item in Items.ToArray())
        {
            item.Dispose();
        }

        Items.Clear();
        Notifications.Clear();
    }

    private async Task EnsureNotificationConnectionAsync()
    {
        if (_notificationsInitialized)
        {
            return;
        }

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(_shutdownCts.Token);
        cts.CancelAfter(TimeSpan.FromSeconds(5));
        try
        {
            await _backendClient.ConnectAsync(cts.Token);
            _notificationsInitialized = true;
        }
        catch (Exception ex) when (ex is OperationCanceledException || ex is IOException || ex is TimeoutException)
        {
            // The subscription loop retries in the background. A slow reachability
            // check must not block the first menu snapshot indefinitely.
            FrontendDebugLog.Warning("ContextMenuWorkspaceService", "Notification readiness check deferred: " + ex.Message);
        }
    }

    private async Task<bool> WaitForBackendAsync(TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            if (await CanReachBackendAsync())
            {
                return true;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(300));
        }

        return false;
    }

    private void ApplySnapshot(IReadOnlyList<ContextMenuEntry> snapshot, bool notify = true, IReadOnlyDictionary<string, ContextMenuEntry>? beforeScan = null)
    {
        snapshot = MenuListData.Current(snapshot);
        _hasSnapshot = true;
        OnPropertyChanged(nameof(HasSnapshot));
        if (notify) ClearResolvedDecisions(snapshot);
        var existing = Items.ToDictionary(item => item.Id, StringComparer.OrdinalIgnoreCase);

        foreach (var entry in snapshot)
        {
            if (existing.Remove(entry.Id, out var item))
            {
                if (!item.IsToggleBusy && !item.IsAttributesBusy && !item.IsDeleteBusy && (beforeScan is null || !beforeScan.TryGetValue(entry.Id, out var before) || ReferenceEquals(before, item.Entry)))
                    item.Update(entry);
            }
            else
            {
                Items.Add(CreateItemViewModel(entry));
            }
        }

        foreach (var removed in existing.Values.Where(item => MenuListData.AllowsRemoval(snapshot, item.Entry)).ToList())
        {
            if (removed.IsToggleBusy || removed.IsAttributesBusy || removed.IsDeleteBusy || beforeScan is not null && (!beforeScan.TryGetValue(removed.Id, out var before) || !ReferenceEquals(before, removed.Entry))) continue;
            removed.Dispose();
            Items.Remove(removed);
        }

        if (notify) _notificationState.UpdateRegular(snapshot);
    }

    private void ClearResolvedDecisions(IReadOnlyList<ContextMenuEntry> snapshot)
    {
        lock (_decisionSync)
        {
            foreach (var pending in _uncertainDecisions.ToArray())
            {
                if (!IsWpsOfficeApprovalItemId(pending.Key)
                    && IsDecisionApplied(snapshot, pending.Key, pending.Value.Decision))
                {
                    _uncertainDecisions.Remove(pending.Key);
                }
            }
        }
    }

    private void ApplyWpsOfficeApprovalSnapshot(IReadOnlyList<ContextMenuEntry> snapshot, bool notify = true)
    {
        snapshot = MenuListData.Current(snapshot);
        lock (_decisionSync)
        {
            foreach (var id in _uncertainDecisions.Keys.Where(id => IsWpsOfficeApprovalItemId(id)
                && !snapshot.Any(entry => string.Equals(entry.Id, id, StringComparison.OrdinalIgnoreCase)
                                          && entry.IsPendingApproval)).ToArray())
            {
                _uncertainDecisions.Remove(id);
            }
        }

        var existing = WpsOfficeApprovalItems.ToDictionary(item => item.Id, StringComparer.OrdinalIgnoreCase);
        var pendingItems = snapshot.Where(static entry => entry.IsPendingApproval).ToArray();
        foreach (var entry in pendingItems)
        {
            if (existing.Remove(entry.Id, out var item))
            {
                item.Update(entry);
            }
            else
            {
                WpsOfficeApprovalItems.Add(CreateItemViewModel(entry));
            }
        }

        foreach (var removed in existing.Values.Where(item => MenuListData.AllowsRemoval(snapshot, item.Entry)).ToList())
        {
            removed.Dispose();
            WpsOfficeApprovalItems.Remove(removed);
        }

        if (notify) _notificationState.UpdateWpsOffice(snapshot);
    }

    private void UpsertItem(ContextMenuEntry entry)
    {
        if (!_uiStateActive) return;
        var existing = Items.FirstOrDefault(item => string.Equals(item.Id, entry.Id, StringComparison.OrdinalIgnoreCase));
        if (existing is not null)
        {
            existing.Update(entry);
            if (!entry.IsPendingApproval)
            {
                _notificationState.RemoveApproval(entry.Id);
            }

            return;
        }

        Items.Add(CreateItemViewModel(entry));
    }

    private void UpsertWpsOfficeApprovalItem(ContextMenuEntry entry)
    {
        var existing = WpsOfficeApprovalItems.FirstOrDefault(item => string.Equals(item.Id, entry.Id, StringComparison.OrdinalIgnoreCase));
        if (existing is not null)
        {
            existing.Update(entry);
            return;
        }

        WpsOfficeApprovalItems.Add(CreateItemViewModel(entry));
    }

    private ContextMenuItemViewModel CreateItemViewModel(ContextMenuEntry entry)
    {
        return new ContextMenuItemViewModel(entry, _localization, _iconPreviewService, _itemActionsService, SetEnabledAsync, SetShellAttributeAsync, SetDisplayTextAsync, AcknowledgeItemStateAsync, SetCommandTextAsync, _deepAnalysisService, _settingsService, _shellSubMenuDialogService, _detailedEditMenuDialogService) { IsBackendAvailable = IsBackendReady };
    }

    private void OnItemsRemoved(object? sender, MenuItemsRemovedEventArgs e)
    {
        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        void Apply() { foreach (var item in Items.Concat(WpsOfficeApprovalItems).Where(item => e.Matches(item.Entry)).ToArray()) RemoveItem(item.Id); }
        if (dispatcher is not null && !dispatcher.CheckAccess()) _ = dispatcher.BeginInvoke((Action)Apply);
        else Apply();
    }

    private void RemoveItem(string itemId)
    {
        var existing = Items.FirstOrDefault(item => string.Equals(item.Id, itemId, StringComparison.OrdinalIgnoreCase));
        if (existing is not null)
        {
            existing.Dispose();
            Items.Remove(existing);
        }

        var existingWpsApproval = WpsOfficeApprovalItems.FirstOrDefault(item => string.Equals(item.Id, itemId, StringComparison.OrdinalIgnoreCase));
        if (existingWpsApproval is not null)
        {
            existingWpsApproval.Dispose();
            WpsOfficeApprovalItems.Remove(existingWpsApproval);
        }
    }

    /// <summary>
    /// Refreshes service Attention Text.
    /// </summary>
    public void RefreshServiceAttentionText()
    {
        ServiceAttentionText = GetServiceAttentionText(_serviceAttentionState);
    }

    private void UpdateServiceAttention(ServiceAttentionState state)
    {
        if (state != ServiceAttentionState.None) IsBackendReady = false;
        _serviceAttentionState = state;
        ServiceAttentionText = GetServiceAttentionText(state);
    }

    private string GetServiceAttentionText(ServiceAttentionState state) => state switch
    {
        ServiceAttentionState.None => string.Empty,
        ServiceAttentionState.Missing => _localization.Translate("SystemServiceRequiredBanner"),
        ServiceAttentionState.Unavailable => _localization.Translate("SystemServiceUnavailableBanner"),
        ServiceAttentionState.Installing => _localization.Translate("SystemServiceInstallingBanner"),
        _ => string.Empty
    };

    private static bool IsWpsOfficeApprovalItemId(string? itemId)
        => !string.IsNullOrWhiteSpace(itemId)
           && itemId.StartsWith("special:wps-", StringComparison.OrdinalIgnoreCase);

    private void ClearMenuLoadFailure()
    {
        MenuLoadFailureText = string.Empty;
    }

    private void SetMenuLoadFailure(MenuLoadFailureState state)
    {
        MenuLoadFailureText = state switch
        {
            MenuLoadFailureState.Cancelled => _localization.Translate("MenuLoadCancelledText"),
            MenuLoadFailureState.ServiceUnavailable => _localization.Translate("MenuLoadServiceUnavailableText"),
            MenuLoadFailureState.DataUnavailable => _localization.Translate("MenuLoadDataUnavailableText"),
            _ => string.Empty
        };
    }

    partial void OnMenuLoadFailureTextChanged(string value)
    {
        OnPropertyChanged(nameof(HasMenuLoadFailure));
    }

    public event EventHandler? InterceptionSettingsChanged;

    private void OnBackendNotificationReceived(object? sender, BackendNotification notification)
    {
        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.HasShutdownStarted) return;
        _ = dispatcher.BeginInvoke((Action)(() =>
        {
            if (notification.Kind == PipeNotificationKind.InterceptionSettingsChanged)
            {
                InterceptionSettingsChanged?.Invoke(this, EventArgs.Empty);
                return;
            }
            if (notification.SpecialKind == SpecialMenuKind.OpenWith)
            {
                if (!OpenWithReviews.Invalidate(notification, _shutdownCts.Token)) return;
            }
            if (notification.Kind is PipeNotificationKind.ServiceMessage or PipeNotificationKind.OpenWithChanged
                && notification.MessageResourceKey != "OpenWithMonitoringChanged"
                && !string.IsNullOrWhiteSpace(notification.Message))
                ServiceAttentionText = string.IsNullOrWhiteSpace(notification.MessageResourceKey)
                    ? notification.Message : _localization.Translate(notification.MessageResourceKey);
            if (notification.Item is not { } entry) return;
            if (!_uiStateActive) { _notificationState.Observe(notification); return; }
            if (!ShouldUpsertNotificationItem(notification, Items.Select(item => item.Id))) return;
            var alreadyRunning = _notificationQueries.ContainsKey(entry.Id);
            _notificationQueries[entry.Id] = notification;
            if (!alreadyRunning) _ = ReconcileNotificationAsync(entry.Id);
        }));
    }

    private async Task ReconcileNotificationAsync(string id)
    {
        try
        {
            while (_notificationQueries.TryGetValue(id, out var notification))
            {
                var current = Items.FirstOrDefault(item => item.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
                var original = current?.Entry;
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_shutdownCts.Token);
                timeout.CancelAfter(BackendRequestBudgets.MutationOutcomeVerification);
                try
                {
                    var verified = await _backendClient.GetContextMenuItemStateAsync(id, original ?? notification.Item!, timeout.Token);
                    if (_uiStateActive && verified is not null && (current is null || !current.IsToggleBusy && !current.IsAttributesBusy && ReferenceEquals(current.Entry, original)))
                    {
                        UpsertItem(verified);
                        _notificationState.Observe(notification with { Item = verified });
                    }
                }
                catch (BackendRequestException ex) when (ex.ErrorCode == PipeErrorCodes.MenuItemRemoved) { }
                catch (Exception ex) { FrontendDebugLog.Warning(nameof(ContextMenuWorkspaceService), $"Notification verification deferred for {id}: {ex.Message}"); }
                if (_notificationQueries.TryGetValue(id, out var latest) && ReferenceEquals(latest, notification)) break;
            }
        }
        finally { _notificationQueries.Remove(id); }
    }

    internal static bool ShouldUpsertNotificationItem(
        BackendNotification notification,
        IEnumerable<string> existingWorkspaceItemIds)
    {
        if (notification.Item is not { } item)
        {
            return false;
        }

        return notification.Kind == PipeNotificationKind.ItemDetected
               || existingWorkspaceItemIds.Any(existingId =>
                   string.Equals(existingId, item.Id, StringComparison.OrdinalIgnoreCase));
    }

    private async Task HandleItemOperationFailureAsync(
        ContextMenuItemViewModel item,
        string resourceKey,
        Exception ex,
        string operationName)
    {
        FrontendDebugLog.Error(
            "ContextMenuWorkspaceService",
            ex,
            $"{operationName} failed for {item.Id}.");

        var detail = ex is TimeoutException
            ? _localization.Translate("DeleteOperationTimeoutDetail")
            : ex.Message;

        if (RegistryProtectionDialog.IsRegistryProtectionError(ex))
        {
            await RegistryProtectionDialog.ShowAsync(_localization);
            return;
        }

        var message = _localization.Format(resourceKey, item.DisplayName, detail);
        ConnectionStatus = message;

        await FrontendMessageBox.ShowErrorAsync(
            message,
            _localization.Translate("WindowTitle"));
    }

    private enum ServiceAttentionState
    {
        None,
        Missing,
        Unavailable,
        Installing
    }

    private enum MenuLoadFailureState
    {
        None,
        Cancelled,
        ServiceUnavailable,
        DataUnavailable
    }
}
