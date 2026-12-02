namespace ContextMenuMgr.Frontend.Views;

/// <summary>
/// Represents the windows11 Context Menu Page View.
/// </summary>
public partial class Windows11ContextMenuPageView : System.Windows.Controls.Page
{
    /// <summary>
    /// Initializes a new instance of the <see cref="Windows11ContextMenuPageView"/> class.
    /// </summary>
    public Windows11ContextMenuPageView()
    {
        InitializeComponent();
    }

    private void MoreActionsButton_Click(object sender, System.Windows.RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { ContextMenu: { } contextMenu } button) return;
        contextMenu.PlacementTarget = button;
        contextMenu.IsOpen = true;
        e.Handled = true;
    }
}
