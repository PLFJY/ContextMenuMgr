using System.Windows.Controls;
using System.ComponentModel;
using System.Windows.Data;
using System.Windows.Threading;
using ContextMenuMgr.Contracts;
using ContextMenuMgr.Frontend.ViewModels;

namespace ContextMenuMgr.Frontend.Views;

/// <summary>
/// Represents the reusable special menu content view.
/// </summary>
public partial class SpecialMenuContentView : UserControl
{
    private SpecialMenuPageViewModel? _viewModel;
    private readonly CollectionContainer _readOnlyRows = new();
    private bool _subscribed;
    private System.Windows.Window? _owner;
    private readonly DispatcherTimer _documentIconRepairInfoCloseTimer = new(DispatcherPriority.Background);
    /// <summary>
    /// Initializes a new instance of the <see cref="SpecialMenuContentView"/> class.
    /// </summary>
    public SpecialMenuContentView()
    {
        InitializeComponent();
        _documentIconRepairInfoCloseTimer.Interval = TimeSpan.FromMilliseconds(250);
        _documentIconRepairInfoCloseTimer.Tick += OnDocumentIconRepairInfoCloseTimerTick;
        Loaded += OnLoaded;
        DataContextChanged += (_, _) => ConfigureRows();
        Unloaded += OnUnloaded;
    }

    private void ConfigureRows()
    {
        Unsubscribe();
        _viewModel = DataContext as SpecialMenuPageViewModel;
        if (_viewModel is null) { NormalMenuList.ItemsSource = null; return; }
        var rows = new CompositeCollection { new CollectionContainer { Collection = _viewModel.ItemsView } };
        if (_viewModel.Kind == SpecialMenuKind.OpenWith)
        {
            rows.Add(_viewModel);
            rows.Add(_readOnlyRows);
        }
        NormalMenuList.ItemsSource = rows;
        UpdateReadOnlyRows();
        if (IsLoaded) Subscribe();
    }

    private void Subscribe()
    {
        if (_subscribed || _viewModel is null) return;
        _viewModel.PropertyChanged += OnViewModelPropertyChanged;
        _owner = System.Windows.Window.GetWindow(this);
        if (_owner is not null) _owner.Activated += OnOwnerActivated;
        _subscribed = true;
    }

    private void Unsubscribe()
    {
        if (_subscribed && _viewModel is not null) _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        if (_owner is not null) _owner.Activated -= OnOwnerActivated;
        _owner = null;
        _subscribed = false;
    }

    private async void OnOwnerActivated(object? sender, EventArgs e)
    {
        try
        {
            if (_viewModel is not null) await _viewModel.RefreshDocumentIconRepairOnActivationAsync();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            ContextMenuMgr.Frontend.Services.FrontendDebugLog.Warning(nameof(SpecialMenuContentView),
                $"Document icon state refresh after activation failed: {ex}");
        }
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SpecialMenuPageViewModel.IsOpenWithReadOnlyExpanded)) UpdateReadOnlyRows();
    }

    private void UpdateReadOnlyRows() => _readOnlyRows.Collection = _viewModel is { IsOpenWithReadOnlyExpanded: true }
        ? _viewModel.OpenWithReadOnlyItemsView : Array.Empty<SpecialMenuItemViewModel>();

    private void DocumentIconRepairInfoButton_Click(object sender, System.Windows.RoutedEventArgs e)
    {
        OpenDocumentIconRepairInfo();
    }

    private void DocumentIconRepairInfoButton_GotKeyboardFocus(object sender, System.Windows.RoutedEventArgs e)
    {
        OpenDocumentIconRepairInfo();
    }

    private void DocumentIconRepairInfoButton_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == System.Windows.Input.Key.Escape)
        {
            _documentIconRepairInfoCloseTimer.Stop();
            DocumentIconRepairInfoPopup.IsOpen = false;
            e.Handled = true;
        }
    }

    private void DocumentIconRepairInfoButton_LostKeyboardFocus(object sender, System.Windows.Input.KeyboardFocusChangedEventArgs e)
    {
        ScheduleDocumentIconRepairInfoClose();
    }

    private void DocumentIconRepairInfoButton_MouseEnter(object sender, System.Windows.Input.MouseEventArgs e)
    {
        OpenDocumentIconRepairInfo();
    }

    private void DocumentIconRepairInfoButton_MouseLeave(object sender, System.Windows.Input.MouseEventArgs e)
    {
        ScheduleDocumentIconRepairInfoClose();
    }

    private void DocumentIconRepairInfoPopupSurface_MouseEnter(object sender, System.Windows.Input.MouseEventArgs e)
    {
        _documentIconRepairInfoCloseTimer.Stop();
    }

    private void DocumentIconRepairInfoPopupSurface_MouseLeave(object sender, System.Windows.Input.MouseEventArgs e)
    {
        ScheduleDocumentIconRepairInfoClose();
    }

    private void DocumentIconRepairInfoPopup_Closed(object? sender, EventArgs e)
    {
        _documentIconRepairInfoCloseTimer.Stop();
    }

    private void OpenDocumentIconRepairInfo()
    {
        _documentIconRepairInfoCloseTimer.Stop();
        DocumentIconRepairInfoPopup.IsOpen = true;
    }

    private void ScheduleDocumentIconRepairInfoClose()
    {
        if (DocumentIconRepairInfoButton.IsMouseOver || DocumentIconRepairInfoPopupSurface.IsMouseOver)
        {
            _documentIconRepairInfoCloseTimer.Stop();
            return;
        }

        _documentIconRepairInfoCloseTimer.Stop();
        _documentIconRepairInfoCloseTimer.Start();
    }

    private void OnDocumentIconRepairInfoCloseTimerTick(object? sender, EventArgs e)
    {
        _documentIconRepairInfoCloseTimer.Stop();
        if (!DocumentIconRepairInfoButton.IsMouseOver && !DocumentIconRepairInfoPopupSurface.IsMouseOver)
        {
            DocumentIconRepairInfoPopup.IsOpen = false;
        }
    }

    private void OnUnloaded(object sender, System.Windows.RoutedEventArgs e)
    {
        _documentIconRepairInfoCloseTimer.Stop();
        DocumentIconRepairInfoPopup.IsOpen = false;
        Unsubscribe();
    }

    private async void OnLoaded(object sender, System.Windows.RoutedEventArgs e)
    {
        Subscribe();
        UpdateReadOnlyRows();
        if (DataContext is not SpecialMenuPageViewModel viewModel || viewModel.IsNavigationTransitioning)
        {
            return;
        }

        try
        {
            await viewModel.RefreshAsync();
        }
        catch (OperationCanceledException)
        {
        }
    }

}
