using System.Windows;
using System.Windows.Controls;

namespace ContextMenuMgr.Frontend.Views;

/// <summary>
/// Represents the scene Browser View.
/// </summary>
public partial class SceneBrowserView : System.Windows.Controls.UserControl
{
    /// <summary>
    /// Initializes a new instance of the <see cref="SceneBrowserView"/> class.
    /// </summary>
    public SceneBrowserView()
    {
        InitializeComponent();
        Loaded += (_, _) => (DataContext as ViewModels.SceneContextMenuTabViewModel)?.RefreshSearchImmediately();
        Unloaded += (_, _) => (DataContext as ViewModels.SceneContextMenuTabViewModel)?.CancelPendingSearch();
    }

    private void MoreActionsButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { ContextMenu: { } contextMenu } button)
        {
            return;
        }

        contextMenu.PlacementTarget = button;
        contextMenu.IsOpen = true;
        e.Handled = true;
    }
}
