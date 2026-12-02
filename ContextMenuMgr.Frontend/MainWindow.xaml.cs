using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ContextMenuMgr.Frontend.Services;
using ContextMenuMgr.Frontend.ViewModels;
using ContextMenuMgr.Frontend.Views;
using ContextMenuMgr.Frontend.Views.Pages;
using Microsoft.Extensions.DependencyInjection;
using Wpf.Ui;

namespace ContextMenuMgr.Frontend;

/// <summary>
/// Represents the main Window.
/// </summary>
public partial class MainWindow : Wpf.Ui.Controls.FluentWindow
{
    private readonly UpdateCheckService _updateCheckService;
    private readonly MainWindowPlacementService _windowPlacementService;
#if DEBUG
    private readonly IServiceProvider _serviceProvider;
    private DebugToolsWindow? _debugToolsWindow;
#endif
    private Type? _pendingPageType;
    private bool _isCompactTitleBar;
    private bool _titleBarLayoutUpdateQueued;

    /// <summary>
    /// Initializes a new instance of the <see cref="MainWindow"/> class.
    /// </summary>
    public MainWindow(
        ViewModels.ShellViewModel viewModel,
        IServiceProvider serviceProvider,
        INavigationService navigationService,
        IInfoBarService infoBarService,
        UpdateCheckService updateCheckService,
        FrontendThemeService themeService,
        MainWindowPlacementService windowPlacementService)
    {
        _updateCheckService = updateCheckService;
        _windowPlacementService = windowPlacementService;
#if DEBUG
        _serviceProvider = serviceProvider;
#endif
        themeService.Initialize(this);
        InitializeComponent();
        WindowChromeTitleBarFactory.Apply(this, 44);
        infoBarService.SetInfoBarControl(RootInfoBar);
        RootNavigation.SetServiceProvider(serviceProvider);
        navigationService.SetNavigationControl(RootNavigation);
        DataContext = viewModel;
        viewModel.RefreshCurrentPage = () => RootNavigation.CurrentContent?.DataContext switch
        {
            SpecialMenuPageViewModel special => special.RefreshAsync(),
            Windows11ContextMenuPageViewModel windows11 => windows11.RefreshCommand.ExecuteAsync(null),
            FileTypesPageViewModel fileTypes => fileTypes.RefreshAsync(),
            OtherRulesPageViewModel rules => rules.RefreshAsync(),
            SceneContextMenuTabViewModel scene => scene.RefreshAsync(),
            FileTypeBatchManagementViewModel batch => batch.RefreshAsync(),
            SettingsPageViewModel settings => settings.RefreshAsync(),
            _ => null
        };
        Closed += (_, _) => viewModel.RefreshCurrentPage = null;

        ApplyWindowIcon();
#if DEBUG
        PreviewKeyDown += OnPreviewKeyDown;
#endif
        StateChanged += (_, _) => UpdateMaximizeButtonIcon();
        Closing += OnClosing;
        _windowPlacementService.ApplySavedPlacement(this);
        UpdateMaximizeButtonIcon();
        Loaded += OnLoaded;
    }

    /// <summary>
    /// Navigates to to.
    /// </summary>
    public void NavigateTo(Type pageType)
    {
        _pendingPageType = pageType;
        if (IsLoaded)
        {
            RootNavigation.Navigate(pageType);
        }
    }

    /// <summary>
    /// Gets a value indicating whether the navigation host is currently showing the given page type.
    /// Before the window loads, the pending page type is what OnLoaded will show.
    /// </summary>
    public bool IsShowingPage(Type pageType)
        => IsLoaded
            ? RootNavigation.CurrentContent?.GetType() == pageType
            : (_pendingPageType ?? typeof(FileContextMenuPage)) == pageType;

    /// <summary>
    /// Executes bring To Foreground.
    /// </summary>
    public void BringToForeground()
    {
        var previousTopmost = Topmost;
        Topmost = true;
        Activate();
        Topmost = previousTopmost;
        Focus();
    }

    private void MinimizeButton_Click(object sender, RoutedEventArgs e)
    {
        SystemCommands.MinimizeWindow(this);
    }

    private void MaximizeButton_Click(object sender, RoutedEventArgs e)
    {
        if (WindowState == WindowState.Maximized)
        {
            SystemCommands.RestoreWindow(this);
        }
        else
        {
            SystemCommands.MaximizeWindow(this);
        }
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e)
    {
        SystemCommands.CloseWindow(this);
    }

    private void GlobalSearchBox_GotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (DataContext is not ShellViewModel viewModel) return;
        viewModel.UpdateGlobalSearchText(GlobalSearchBox.Text);
        GlobalSearchBox.SetCurrentValue(Wpf.Ui.Controls.AutoSuggestBox.ItemsSourceProperty, viewModel.GlobalSearchResults);
        GlobalSearchBox.SetCurrentValue(Wpf.Ui.Controls.AutoSuggestBox.IsSuggestionListOpenProperty, true);
    }

    private void GlobalSearchBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        GlobalSearchBox.SetCurrentValue(Wpf.Ui.Controls.AutoSuggestBox.IsSuggestionListOpenProperty, false);
        e.Handled = true;
    }

    private void GlobalSearchBox_QuerySubmitted(
        Wpf.Ui.Controls.AutoSuggestBox sender,
        Wpf.Ui.Controls.AutoSuggestBoxQuerySubmittedEventArgs args)
    {
        args.Handled = true;

        if (DataContext is not ShellViewModel viewModel)
        {
            return;
        }

        var result = viewModel.GlobalSearchResults.FirstOrDefault(result => !result.IsPlaceholder);
        FrontendDebugLog.Info(
            nameof(MainWindow),
            "GlobalSearchQuerySubmitted: "
            + $"Query='{SanitizeLogText(args.QueryText)}', "
            + $"ResultCount={viewModel.GlobalSearchResults.Count}, "
            + $"OpeningItemId={result?.Id ?? "<null>"}.");

        if (result is not null)
        {
            OpenGlobalSearchResult(sender, result);
        }
    }

    private void GlobalSearchBox_SuggestionChosen(
        Wpf.Ui.Controls.AutoSuggestBox sender,
        Wpf.Ui.Controls.AutoSuggestBoxSuggestionChosenEventArgs args)
    {
        args.Handled = true;

        if (args.SelectedItem is not GlobalSearchResultViewModel { IsPlaceholder: false } result)
        {
            return;
        }

        FrontendDebugLog.Info(
            nameof(MainWindow),
            "GlobalSearchSuggestionChosen: "
            + $"ItemId={result.Id}, "
            + $"TargetPage={result.TargetPageType.Name}.");
        OpenGlobalSearchResult(sender, result);
    }

    private void GlobalSearchBox_TextChanged(
        Wpf.Ui.Controls.AutoSuggestBox sender,
        Wpf.Ui.Controls.AutoSuggestBoxTextChangedEventArgs args)
    {
        if (args.Reason != Wpf.Ui.Controls.AutoSuggestionBoxTextChangeReason.UserInput)
        {
            return;
        }

        args.Handled = true;

        if (DataContext is not ShellViewModel viewModel)
        {
            sender.IsSuggestionListOpen = false;
            return;
        }

        viewModel.UpdateGlobalSearchText(args.Text);
        sender.SetCurrentValue(Wpf.Ui.Controls.AutoSuggestBox.ItemsSourceProperty, viewModel.GlobalSearchResults);
        sender.IsSuggestionListOpen = sender.IsKeyboardFocusWithin;

        FrontendDebugLog.Info(
            nameof(MainWindow),
            "GlobalSearchAutoSuggestTextChanged: "
            + $"Reason={args.Reason}, "
            + $"Text='{SanitizeLogText(args.Text)}', "
            + "Handled=True, "
            + $"ResultCount={viewModel.GlobalSearchResults.Count}, "
            + $"PopupOpen={sender.IsSuggestionListOpen}.");
    }

    private void OpenGlobalSearchResult(
        Wpf.Ui.Controls.AutoSuggestBox sender,
        GlobalSearchResultViewModel result)
    {
        if (DataContext is not ShellViewModel viewModel)
        {
            return;
        }

        if (viewModel.OpenGlobalSearchResultCommand.CanExecute(result))
        {
            viewModel.OpenGlobalSearchResultCommand.Execute(result);
        }

        sender.IsSuggestionListOpen = false;
    }

    private static string SanitizeLogText(string? text)
    {
        return (text ?? string.Empty)
            .Replace("\r", "\\r", StringComparison.Ordinal)
            .Replace("\n", "\\n", StringComparison.Ordinal);
    }

    private void UpdateMaximizeButtonIcon()
    {
        MaximizeButton.Icon = WindowState == WindowState.Maximized
            ? new Wpf.Ui.Controls.SymbolIcon { Symbol = Wpf.Ui.Controls.SymbolRegular.SquareMultiple24 }
            : new Wpf.Ui.Controls.SymbolIcon { Symbol = Wpf.Ui.Controls.SymbolRegular.Maximize24 };
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        QueueTitleBarLayoutUpdate();
        var targetPageType = _pendingPageType ?? typeof(FileContextMenuPage);
        RootNavigation.Navigate(targetPageType);
        _updateCheckService.StartInitialCheck();
    }

    private void TitleBarLayout_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        QueueTitleBarLayoutUpdate();
    }

    private void QueueTitleBarLayoutUpdate()
    {
        if (_titleBarLayoutUpdateQueued || !IsLoaded)
        {
            return;
        }

        _titleBarLayoutUpdateQueued = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
        {
            _titleBarLayoutUpdateQueued = false;
            UpdateTitleBarLayout();
        }));
    }

    private void UpdateTitleBarLayout()
    {
        if (!IsLoaded || TitleBarRoot.ActualWidth <= 0)
        {
            return;
        }

        var iconWidth = WindowIcon.Width + WindowIcon.Margin.Left + WindowIcon.Margin.Right;
        var titleVisibility = WindowTitleText.Visibility;
        double titleWidth;
        try
        {
            // Keep the full title width in the breakpoint calculation while compact mode hides the title.
            WindowTitleText.Visibility = Visibility.Visible;
            WindowTitleText.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            titleWidth = WindowTitleText.DesiredSize.Width;
        }
        finally
        {
            WindowTitleText.Visibility = titleVisibility;
        }

        var captionWidth = MeasureWidth(CaptionControls);
        var searchMinimumWidth = GlobalSearchBox.MinWidth + GlobalSearchBox.Margin.Left + GlobalSearchBox.Margin.Right;
        var conditionalActionWidth = MeasureWidth(RestartExplorerButton) + MeasureWidth(RefreshIconCacheButton);
        var refreshButtonMargins = RefreshButton.Margin.Left + RefreshButton.Margin.Right;
        var fullRefreshWidth = Math.Max(110 + refreshButtonMargins, MeasureWidth(RefreshButton));
        var requiredFullWidth = iconWidth + titleWidth + searchMinimumWidth
            + conditionalActionWidth + fullRefreshWidth + captionWidth;

        var shouldUseCompactLayout = _isCompactTitleBar
            ? TitleBarRoot.ActualWidth < requiredFullWidth + 24
            : TitleBarRoot.ActualWidth < requiredFullWidth;

        if (_isCompactTitleBar == shouldUseCompactLayout)
        {
            return;
        }

        _isCompactTitleBar = shouldUseCompactLayout;
        WindowTitleText.Visibility = _isCompactTitleBar ? Visibility.Collapsed : Visibility.Visible;
        RefreshButtonText.Visibility = _isCompactTitleBar ? Visibility.Collapsed : Visibility.Visible;
        RefreshIndicator.Margin = _isCompactTitleBar ? new Thickness(0) : new Thickness(0, 0, 8, 0);

        if (_isCompactTitleBar)
        {
            RefreshButton.Width = 36;
            RefreshButton.MinWidth = 36;
            RefreshButton.Padding = new Thickness(0);
        }
        else
        {
            RefreshButton.ClearValue(FrameworkElement.WidthProperty);
            RefreshButton.MinWidth = 92;
            RefreshButton.Padding = new Thickness(14, 6, 14, 6);
        }
    }

    private static double MeasureWidth(FrameworkElement element)
    {
        if (element.Visibility != Visibility.Visible)
        {
            return 0;
        }

        element.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return element.DesiredSize.Width;
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        _windowPlacementService.SavePlacement(this);
    }

    private void ApplyWindowIcon()
    {
#if CONTEXTMENUMGR_PORTABLE_SINGLE_FILE
        var iconResource = Application.GetResourceStream(new Uri("/Assets/AppIcon.ico", UriKind.Relative));
        if (iconResource is not null) Icon = BitmapFrame.Create(iconResource.Stream);
#else
        var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico");
        if (File.Exists(iconPath))
        {
            Icon = BitmapFrame.Create(new Uri(iconPath, UriKind.Absolute));
        }
#endif
    }

#if DEBUG
    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.F12)
        {
            return;
        }

        e.Handled = true;
        ShowDebugToolsWindow();
    }

    private void ShowDebugToolsWindow()
    {
        if (_debugToolsWindow is { IsVisible: true })
        {
            _debugToolsWindow.Activate();
            return;
        }

        _debugToolsWindow = ActivatorUtilities.CreateInstance<DebugToolsWindow>(_serviceProvider);
        _debugToolsWindow.Owner = this;
        _debugToolsWindow.Closed += (_, _) => _debugToolsWindow = null;
        _debugToolsWindow.Show();
    }
#endif
}
