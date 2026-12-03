using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using ContextMenuMgr.Frontend.Controls.Modern.Frame;

namespace ContextMenuMgr.Frontend.Controls;

/// <summary>Two bound detail surfaces, using the WinUI Entrance timeline without a nested Frame.</summary>
public sealed class NavigationDetailPresenter : UserControl
{
    public static readonly DependencyProperty SelectionProperty = DependencyProperty.Register(
        nameof(Selection), typeof(object), typeof(NavigationDetailPresenter), new PropertyMetadata(null, OnSelectionChanged));
    public static readonly DependencyProperty DetailTemplateProperty = DependencyProperty.Register(
        nameof(DetailTemplate), typeof(DataTemplate), typeof(NavigationDetailPresenter), new PropertyMetadata(null, OnTemplateChanged));
    private readonly ContentPresenter[] _surfaces = [new(), new()];
    private int _active;
    private Storyboard? _enter;
    private Storyboard? _exit;
    private DispatcherOperation? _pending;
    private bool _hasContent;

    public object? Selection { get => GetValue(SelectionProperty); set => SetValue(SelectionProperty, value); }
    public DataTemplate? DetailTemplate { get => (DataTemplate?)GetValue(DetailTemplateProperty); set => SetValue(DetailTemplateProperty, value); }

    public NavigationDetailPresenter()
    {
        var viewport = new Grid { ClipToBounds = true };
        foreach (var surface in _surfaces) viewport.Children.Add(surface);
        Content = viewport;
        Loaded += (_, _) => Present(animate: false);
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible) Present(animate: false);
            else
            {
                Stop();
                _surfaces[1 - _active].Content = null;
                _surfaces[1 - _active].Visibility = Visibility.Collapsed;
            }
        };
        Unloaded += (_, _) => { Stop(); _hasContent = false; foreach (var surface in _surfaces) surface.Content = null; };
    }

    private static void OnSelectionChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) => ((NavigationDetailPresenter)d).Present(animate: true);
    private static void OnTemplateChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var owner = (NavigationDetailPresenter)d;
        foreach (var surface in owner._surfaces) surface.ContentTemplate = (DataTemplate?)e.NewValue;
    }

    private void Stop()
    {
        _pending?.Abort();
        _pending = null;
        _enter?.Remove(_surfaces[_active]);
        _exit?.Remove(_surfaces[1 - _active]);
        _enter = _exit = null;
        foreach (var surface in _surfaces) { surface.Opacity = 1; surface.IsHitTestVisible = true; }
    }

    private void Present(bool animate)
    {
        if (!IsLoaded || !IsVisible) return;
        if (_hasContent && ReferenceEquals(_surfaces[_active].Content, Selection)) return;
        Stop();
        var old = _surfaces[_active];
        var next = _surfaces[1 - _active];
        next.Content = Selection;
        next.Visibility = Visibility.Visible;
        _active = 1 - _active;
        if (!animate || !_hasContent || Selection is null || !SystemParameters.ClientAreaAnimation)
        {
            old.Content = null;
            old.Visibility = Visibility.Collapsed;
            _hasContent = Selection is not null;
            return;
        }
        next.Opacity = 0;
        old.IsHitTestVisible = next.IsHitTestVisible = false;
        // ContentPresenter must apply the new DataTemplate and complete layout first.
        _pending = Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(Start));
    }

    private void Start()
    {
        _pending = null;
        if (!IsLoaded) return;
        var next = _surfaces[_active];
        var old = _surfaces[1 - _active];
        var transition = new EntranceNavigationTransitionInfo();
        var duration = TimeSpan.FromMilliseconds(450);
        _enter = transition.CreateEnterStoryboard(next, false, duration);
        _exit = transition.CreateExitStoryboard(old, false, duration);
        _enter.Completed += (_, _) =>
        {
            Stop();
            old.Content = null;
            old.Visibility = Visibility.Collapsed;
        };
        next.Opacity = 1;
        _exit.Begin(old, true);
        _enter.Begin(next, true);
    }
}
