namespace FaceVault.App.Controls;

/// <summary>
/// Makes a vertical <see cref="GridItemsLayout"/> responsive: whenever the CollectionView is resized, the column
/// count is recomputed so every tile is at least <see cref="MinItemWidth"/> wide. Wide windows get more columns,
/// narrow ones fewer (never below <see cref="MinSpan"/>, never above <see cref="MaxSpan"/>).
/// </summary>
public sealed class AdaptiveGridBehavior : Behavior<CollectionView>
{
    public static readonly BindableProperty MinItemWidthProperty = BindableProperty.Create(nameof(MinItemWidth), typeof(double), typeof(AdaptiveGridBehavior), 120d, propertyChanged: (b, _, _) => ((AdaptiveGridBehavior)b).Update());
    public static readonly BindableProperty MinSpanProperty = BindableProperty.Create(nameof(MinSpan), typeof(int), typeof(AdaptiveGridBehavior), 2, propertyChanged: (b, _, _) => ((AdaptiveGridBehavior)b).Update());
    public static readonly BindableProperty MaxSpanProperty = BindableProperty.Create(nameof(MaxSpan), typeof(int), typeof(AdaptiveGridBehavior), 12, propertyChanged: (b, _, _) => ((AdaptiveGridBehavior)b).Update());

    private CollectionView? _view;

    /// <summary>Smallest width a tile may shrink to before another column is dropped.</summary>
    public double MinItemWidth { get => (double)GetValue(MinItemWidthProperty); set => SetValue(MinItemWidthProperty, value); }
    public int MinSpan { get => (int)GetValue(MinSpanProperty); set => SetValue(MinSpanProperty, value); }
    public int MaxSpan { get => (int)GetValue(MaxSpanProperty); set => SetValue(MaxSpanProperty, value); }

    protected override void OnAttachedTo(CollectionView bindable)
    {
        base.OnAttachedTo(bindable);
        _view = bindable;
        BindingContext = bindable.BindingContext;
        bindable.SizeChanged += OnSizeChanged;
        Update();
    }

    protected override void OnDetachingFrom(CollectionView bindable)
    {
        bindable.SizeChanged -= OnSizeChanged;
        _view = null;
        base.OnDetachingFrom(bindable);
    }

    private void OnSizeChanged(object? sender, EventArgs e) => Update();

    private void Update()
    {
        if (_view is not { Width: > 0 } view || view.ItemsLayout is not GridItemsLayout grid) return;
        var gap = grid.HorizontalItemSpacing;
        var span = (int)Math.Floor((view.Width + gap) / (Math.Max(1, MinItemWidth) + gap));
        span = Math.Clamp(span, Math.Max(1, MinSpan), Math.Max(MinSpan, MaxSpan));
        if (grid.Span != span) grid.Span = span;
    }
}
