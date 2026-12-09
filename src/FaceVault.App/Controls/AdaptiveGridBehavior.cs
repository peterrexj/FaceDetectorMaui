using FaceVault.App.Services;
using FaceVault.Core.Services;

namespace FaceVault.App.Controls;

/// <summary>
/// Makes a vertical <see cref="GridItemsLayout"/> responsive: whenever the CollectionView is resized, the column
/// count is recomputed so every tile is at least <see cref="MinItemWidth"/> wide (scaled by the user's tile-size
/// setting in <see cref="TileSizeService"/>). Wide windows get more columns, narrow ones fewer (never below
/// <see cref="MinSpan"/>, never above <see cref="MaxSpan"/>). The column math itself lives in
/// <see cref="AdaptiveGrid"/> so it can be unit-tested without MAUI.
/// </summary>
public sealed class AdaptiveGridBehavior : Behavior<CollectionView>
{
    public static readonly BindableProperty MinItemWidthProperty = BindableProperty.Create(nameof(MinItemWidth), typeof(double), typeof(AdaptiveGridBehavior), 120d, propertyChanged: (b, _, _) => ((AdaptiveGridBehavior)b).Update());
    public static readonly BindableProperty MinSpanProperty = BindableProperty.Create(nameof(MinSpan), typeof(int), typeof(AdaptiveGridBehavior), 2, propertyChanged: (b, _, _) => ((AdaptiveGridBehavior)b).Update());
    public static readonly BindableProperty MaxSpanProperty = BindableProperty.Create(nameof(MaxSpan), typeof(int), typeof(AdaptiveGridBehavior), 12, propertyChanged: (b, _, _) => ((AdaptiveGridBehavior)b).Update());

    private CollectionView? _view;

    /// <summary>Smallest width a tile may shrink to before another column is dropped (at the Medium tile-size setting).</summary>
    public double MinItemWidth { get => (double)GetValue(MinItemWidthProperty); set => SetValue(MinItemWidthProperty, value); }
    public int MinSpan { get => (int)GetValue(MinSpanProperty); set => SetValue(MinSpanProperty, value); }
    public int MaxSpan { get => (int)GetValue(MaxSpanProperty); set => SetValue(MaxSpanProperty, value); }
    /// <summary>False for grids of text cards (lists, folders): the face/people tile-size setting shouldn't resize them.</summary>
    public bool UseTileSize { get; set; } = true;

    protected override void OnAttachedTo(CollectionView bindable)
    {
        base.OnAttachedTo(bindable);
        _view = bindable;
        BindingContext = bindable.BindingContext;
        bindable.SizeChanged += OnSizeChanged;
        TileSizeService.Changed += Update;
        Update();
    }

    protected override void OnDetachingFrom(CollectionView bindable)
    {
        bindable.SizeChanged -= OnSizeChanged;
        TileSizeService.Changed -= Update;
        _view = null;
        base.OnDetachingFrom(bindable);
    }

    private void OnSizeChanged(object? sender, EventArgs e) => Update();

    private void Update()
    {
        if (_view is not { Width: > 0 } view || view.ItemsLayout is not GridItemsLayout grid) return;
        var scale = UseTileSize ? TileSizeScale.Multiplier(TileSizeService.Current) : 1.0;
        var span = AdaptiveGrid.ComputeSpan(view.Width, grid.HorizontalItemSpacing, MinItemWidth, MinSpan, MaxSpan, scale);
        if (grid.Span != span) grid.Span = span;
    }
}
