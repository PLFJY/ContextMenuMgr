using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using ContextMenuMgr.Contracts;

namespace ContextMenuMgr.Frontend.Views;

/// <summary>
/// Represents the file Types Page View.
/// </summary>
public partial class FileTypesPageView : Page
{
    private bool _synchronizingTabSelection;

    /// <summary>
    /// Initializes a new instance of the <see cref="FileTypesPageView"/> class.
    /// </summary>
    public FileTypesPageView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
        Loaded += (_, _) => ApplySelectedTab();
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.OldValue is INotifyPropertyChanged oldVm)
        {
            oldVm.PropertyChanged -= OnViewModelPropertyChanged;
        }

        if (e.NewValue is INotifyPropertyChanged newVm)
        {
            newVm.PropertyChanged += OnViewModelPropertyChanged;
        }

        ApplySelectedTab();
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ViewModels.FileTypesPageViewModel.SelectedSceneKind))
        {
            ApplySelectedTab();
        }
    }

    private void ApplySelectedTab()
    {
        if (DataContext is not ViewModels.FileTypesPageViewModel vm)
        {
            return;
        }

        var selectedTab = MainTabControl.Items
            .OfType<TabItem>()
            .FirstOrDefault(tab => tab.Tag is ContextMenuSceneKind sceneKind && sceneKind == vm.SelectedSceneKind);
        if (selectedTab is null || ReferenceEquals(MainTabControl.SelectedItem, selectedTab)) return;

        _synchronizingTabSelection = true;
        try
        {
            MainTabControl.SelectedItem = selectedTab;
        }
        finally
        {
            _synchronizingTabSelection = false;
        }
    }

    private void MainTabControl_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_synchronizingTabSelection
            || !ReferenceEquals(e.Source, MainTabControl)
            || MainTabControl.SelectedItem is not TabItem { Tag: ContextMenuSceneKind sceneKind }
            || DataContext is not ViewModels.FileTypesPageViewModel vm)
        {
            return;
        }

        vm.SelectedSceneKind = sceneKind;
    }
}
