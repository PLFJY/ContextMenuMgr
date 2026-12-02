using System.Windows.Controls;
using ContextMenuMgr.Frontend.ViewModels;

namespace ContextMenuMgr.Frontend.Views;

/// <summary>
/// Represents the other Rules Page View.
/// </summary>
public partial class OtherRulesPageView : Page
{
    /// <summary>
    /// Initializes a new instance of the <see cref="OtherRulesPageView"/> class.
    /// </summary>
    public OtherRulesPageView()
    {
        InitializeComponent();
        Loaded += OnLoaded;
    }

    private async void OnLoaded(object sender, System.Windows.RoutedEventArgs e)
    {
        if (DataContext is not OtherRulesPageViewModel viewModel)
        {
            return;
        }

        try
        {
            await viewModel.EnsureSelectedTabLoadedAsync();
        }
        catch
        {
            // The owning tab ViewModel keeps failures local and user-readable.
        }
    }

    private void GroupLayout_SizeChanged(object sender, System.Windows.SizeChangedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Grid grid || grid.ActualWidth <= 0)
        {
            return;
        }

        var width = System.Math.Clamp(grid.ActualWidth * 0.28, 150, 240);
        if (grid.Name == nameof(EnhanceLayoutGrid))
        {
            EnhanceNavigationColumn.Width = new System.Windows.GridLength(width);
        }
        else if (grid.Name == nameof(DetailedEditLayoutGrid))
        {
            DetailedEditNavigationColumn.Width = new System.Windows.GridLength(width);
        }
    }
}
