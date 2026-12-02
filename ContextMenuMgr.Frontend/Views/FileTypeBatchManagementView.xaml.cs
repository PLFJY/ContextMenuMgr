using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using ContextMenuMgr.Frontend.Services;
using ContextMenuMgr.Frontend.ViewModels;

namespace ContextMenuMgr.Frontend.Views;

public partial class FileTypeBatchManagementView : UserControl
{
    private readonly ObservableCollection<object> _rows = [];
    private readonly HashSet<FileTypeBatchActionGroup> _subscribedGroups = [];
    private FileTypeBatchManagementViewModel? _viewModel;
    private DispatcherOperation? _pendingRows;
    private bool _attached;

    public FileTypeBatchManagementView()
    {
        InitializeComponent();
        BatchRows.ItemsSource = _rows;
        DataContextChanged += OnDataContextChanged;
        Loaded += (_, _) => Attach();
        Unloaded += (_, _) => Detach();
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        Detach();
        _viewModel = e.NewValue as FileTypeBatchManagementViewModel;
        if (IsLoaded) Attach();
    }

    private void Attach()
    {
        if (_attached || _viewModel is null) return;
        _attached = true;
        _viewModel.ActionGroups.CollectionChanged += OnGroupsChanged;
        SynchronizeRows();
    }

    private void Detach()
    {
        _pendingRows?.Abort();
        _pendingRows = null;
        if (_viewModel is not null && _attached)
            _viewModel.ActionGroups.CollectionChanged -= OnGroupsChanged;
        foreach (var group in _subscribedGroups)
            group.PropertyChanged -= OnGroupPropertyChanged;
        _subscribedGroups.Clear();
        _attached = false;
    }

    private void OnGroupsChanged(object? sender, NotifyCollectionChangedEventArgs e) => QueueRows();

    private void OnGroupPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(FileTypeBatchActionGroup.IsExpanded)) QueueRows();
    }

    private void QueueRows()
    {
        if (_pendingRows is not null) return;
        _pendingRows = Dispatcher.BeginInvoke(DispatcherPriority.Loaded, (Action)(() =>
        {
            _pendingRows = null;
            if (_attached) SynchronizeRows();
        }));
    }

    private void SynchronizeRows()
    {
        if (_viewModel is null) return;
        var groups = _viewModel.ActionGroups.ToHashSet();
        foreach (var removed in _subscribedGroups.Except(groups).ToArray())
        {
            removed.PropertyChanged -= OnGroupPropertyChanged;
            _subscribedGroups.Remove(removed);
        }
        foreach (var added in groups.Except(_subscribedGroups))
        {
            added.PropertyChanged += OnGroupPropertyChanged;
            _subscribedGroups.Add(added);
        }

        var rows = new List<object>();
        foreach (var group in _viewModel.ActionGroups)
        {
            rows.Add(group);
            if (group.IsExpanded) rows.AddRange(group.Registrations);
        }
        IncrementalCollection.Apply(_rows, rows);
    }
}
