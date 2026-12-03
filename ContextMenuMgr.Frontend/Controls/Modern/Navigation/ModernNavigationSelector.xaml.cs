using System.Collections;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace ContextMenuMgr.Frontend.Controls.Modern.Navigation;

/// <summary>
/// A compact NavigationView-like selector for in-page grouping. It only selects items
/// and does not create frames or run navigation.
/// </summary>
public partial class ModernNavigationSelector : UserControl
{
    public static readonly DependencyProperty ItemsSourceProperty = DependencyProperty.Register(
        nameof(ItemsSource),
        typeof(IEnumerable),
        typeof(ModernNavigationSelector),
        new PropertyMetadata(null, OnItemsSourceChanged));

    public static readonly DependencyProperty SelectedItemProperty = DependencyProperty.Register(
        nameof(SelectedItem),
        typeof(object),
        typeof(ModernNavigationSelector),
        new FrameworkPropertyMetadata(
            null,
            FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
            OnSelectedItemChanged));

    public static readonly DependencyProperty ItemTemplateProperty = DependencyProperty.Register(
        nameof(ItemTemplate),
        typeof(DataTemplate),
        typeof(ModernNavigationSelector),
        new PropertyMetadata(null));

    public static readonly DependencyProperty HeaderProperty = DependencyProperty.Register(
        nameof(Header),
        typeof(object),
        typeof(ModernNavigationSelector),
        new PropertyMetadata(null, OnHeaderChanged));

    public static readonly DependencyProperty DescriptionProperty = DependencyProperty.Register(
        nameof(Description),
        typeof(object),
        typeof(ModernNavigationSelector),
        new PropertyMetadata(null, OnHeaderChanged));

    public static readonly DependencyProperty IsSelectionRequiredProperty = DependencyProperty.Register(
        nameof(IsSelectionRequired),
        typeof(bool),
        typeof(ModernNavigationSelector),
        new PropertyMetadata(true, OnIsSelectionRequiredChanged));

    private bool _coercingSelection;

    public ModernNavigationSelector()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            UpdateHeaderVisibility();
            EnsureRequiredSelection();
        };
        LayoutUpdated += (_, _) => UpdateIndicator();
        Unloaded += (_, _) =>
        {
            IndicatorTranslation.BeginAnimation(TranslateTransform.YProperty, null);
            IndicatorScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            ActiveIndicator.Visibility = Visibility.Collapsed;
            _indicatorTarget = null;
        };
    }

    private double? _indicatorTarget;
    private object? _indicatorItem;

    private void UpdateIndicator()
    {
        if (!IsLoaded) return;
        var container = PART_ListBox.SelectedItem is { } selected
            ? PART_ListBox.ItemContainerGenerator.ContainerFromItem(selected) as ListBoxItem
            : null;
        if (container is null || !container.IsVisible)
        {
            ActiveIndicator.Visibility = Visibility.Collapsed;
            _indicatorTarget = null;
            return;
        }
        var target = container.TranslatePoint(new Point(0, (container.ActualHeight - 18) / 2), IndicatorViewport).Y;
        if (_indicatorTarget == target && ReferenceEquals(_indicatorItem, PART_ListBox.SelectedItem)) return;
        var animate = _indicatorTarget is not null && !ReferenceEquals(_indicatorItem, PART_ListBox.SelectedItem)
            && SystemParameters.ClientAreaAnimation;
        var from = _indicatorTarget ?? target;
        IndicatorTranslation.BeginAnimation(TranslateTransform.YProperty, null);
        IndicatorScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        IndicatorTranslation.Y = target;
        ActiveIndicator.Visibility = Visibility.Visible;
        _indicatorTarget = target;
        _indicatorItem = PART_ListBox.SelectedItem;
        if (animate)
        {
            // WinUI NavigationView::PlayIndicatorAnimations: stretch over the first
            // third of 600 ms, then contract. This flat selector has one depth/size.
            var split = TimeSpan.FromMilliseconds(600 * 0.333);
            var end = TimeSpan.FromMilliseconds(600);
            var stretch = new KeySpline(0.9, 0.1, 1, 0.2);
            var contract = new KeySpline(0.1, 0.9, 0.2, 1);
            var motion = new DoubleAnimationUsingKeyFrames { FillBehavior = FillBehavior.Stop };
            motion.KeyFrames.Add(new DiscreteDoubleKeyFrame(from, TimeSpan.Zero));
            motion.KeyFrames.Add(new SplineDoubleKeyFrame(Math.Min(from, target), split, stretch));
            motion.KeyFrames.Add(new SplineDoubleKeyFrame(target, end, contract));
            var scale = new DoubleAnimationUsingKeyFrames { FillBehavior = FillBehavior.Stop };
            scale.KeyFrames.Add(new DiscreteDoubleKeyFrame(1, TimeSpan.Zero));
            scale.KeyFrames.Add(new SplineDoubleKeyFrame(1 + Math.Abs(target - from) / 18, split, stretch));
            scale.KeyFrames.Add(new SplineDoubleKeyFrame(1, end, contract));
            IndicatorTranslation.BeginAnimation(TranslateTransform.YProperty, motion, HandoffBehavior.SnapshotAndReplace);
            IndicatorScale.BeginAnimation(ScaleTransform.ScaleYProperty, scale, HandoffBehavior.SnapshotAndReplace);
        }
    }

    public IEnumerable? ItemsSource
    {
        get => (IEnumerable?)GetValue(ItemsSourceProperty);
        set => SetValue(ItemsSourceProperty, value);
    }

    public object? SelectedItem
    {
        get => GetValue(SelectedItemProperty);
        set => SetValue(SelectedItemProperty, value);
    }

    public DataTemplate? ItemTemplate
    {
        get => (DataTemplate?)GetValue(ItemTemplateProperty);
        set => SetValue(ItemTemplateProperty, value);
    }

    public object? Header
    {
        get => GetValue(HeaderProperty);
        set => SetValue(HeaderProperty, value);
    }

    public object? Description
    {
        get => GetValue(DescriptionProperty);
        set => SetValue(DescriptionProperty, value);
    }

    public bool IsSelectionRequired
    {
        get => (bool)GetValue(IsSelectionRequiredProperty);
        set => SetValue(IsSelectionRequiredProperty, value);
    }

    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_coercingSelection)
        {
            return;
        }

        if (PART_ListBox.SelectedItem is null && IsSelectionRequired)
        {
            EnsureRequiredSelection();
        }
    }

    private static void OnItemsSourceChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
        ((ModernNavigationSelector)d).EnsureRequiredSelection();

    private static void OnSelectedItemChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var selector = (ModernNavigationSelector)d;
        if (selector.IsSelectionRequired && e.NewValue is null)
        {
            selector.EnsureRequiredSelection();
        }
    }

    private static void OnHeaderChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
        ((ModernNavigationSelector)d).UpdateHeaderVisibility();

    private static void OnIsSelectionRequiredChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
        ((ModernNavigationSelector)d).EnsureRequiredSelection();

    private void EnsureRequiredSelection()
    {
        if (!IsSelectionRequired || ItemsSource is null || SelectedItem is not null)
        {
            return;
        }

        var firstItem = ItemsSource.Cast<object?>().FirstOrDefault();
        if (firstItem is null)
        {
            return;
        }

        _coercingSelection = true;
        try
        {
            SetCurrentValue(SelectedItemProperty, firstItem);
        }
        finally
        {
            _coercingSelection = false;
        }
    }

    private void UpdateHeaderVisibility()
    {
        HeaderPresenter.Visibility = Header is null ? Visibility.Collapsed : Visibility.Visible;
        DescriptionPresenter.Visibility = Description is null ? Visibility.Collapsed : Visibility.Visible;
        HeaderPanel.Visibility = Header is null && Description is null ? Visibility.Collapsed : Visibility.Visible;
    }
}
