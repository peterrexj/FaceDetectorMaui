using System.Collections;

namespace FaceVault.App.Controls;

/// <summary>Pill-style segmented selector (like the Monthly | Fortnightly | Weekly row in the Loan app). Two-way <see cref="SelectedIndex"/>.</summary>
public sealed class Segmented : Border
{
    public static readonly BindableProperty ItemsProperty = BindableProperty.Create(nameof(Items), typeof(IList), typeof(Segmented), null, propertyChanged: (b, _, _) => ((Segmented)b).Rebuild());
    public static readonly BindableProperty SelectedIndexProperty = BindableProperty.Create(nameof(SelectedIndex), typeof(int), typeof(Segmented), 0, BindingMode.TwoWay, propertyChanged: (b, _, _) => ((Segmented)b).Paint());

    public static readonly BindableProperty IsVerticalProperty = BindableProperty.Create(nameof(IsVertical), typeof(bool), typeof(Segmented), false, propertyChanged: (b, _, _) => ((Segmented)b).Rebuild());

    public IList? Items { get => (IList?)GetValue(ItemsProperty); set => SetValue(ItemsProperty, value); }
    public int SelectedIndex { get => (int)GetValue(SelectedIndexProperty); set => SetValue(SelectedIndexProperty, value); }
    /// <summary>Stack the options top to bottom, left-aligned (e.g. as a sidebar on wide screens).</summary>
    public bool IsVertical { get => (bool)GetValue(IsVerticalProperty); set => SetValue(IsVerticalProperty, value); }

    private readonly Grid _grid = new() { ColumnSpacing = 0 };
    private readonly List<(Border cell, Label label)> _cells = [];

    public Segmented()
    {
        StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = new CornerRadius(12) };
        StrokeThickness = 1; Padding = new Thickness(3);
        this.SetDynamicResource(Border.StrokeProperty, "FaceAppBorder");
        this.SetDynamicResource(BackgroundColorProperty, "FaceAppTile");
        Content = _grid;
    }

    private void Rebuild()
    {
        _grid.Children.Clear(); _grid.ColumnDefinitions.Clear(); _grid.RowDefinitions.Clear(); _cells.Clear();
        if (Items == null) return;
        for (var i = 0; i < Items.Count; i++)
        {
            var idx = i;
            if (IsVertical) _grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            else _grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
            var label = new Label
            {
                Text = Items[i]?.ToString(), FontFamily = "LatoBold", FontSize = 14, VerticalTextAlignment = TextAlignment.Center,
                HorizontalTextAlignment = IsVertical ? TextAlignment.Start : TextAlignment.Center
            };
            var cell = new Border { StrokeThickness = 0, Padding = IsVertical ? new Thickness(12, 10) : new Thickness(8, 9), StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = new CornerRadius(9) }, Content = label };
            cell.GestureRecognizers.Add(new TapGestureRecognizer { Command = new Command(() => SelectedIndex = idx) });
            SemanticProperties.SetDescription(cell, label.Text);
            if (IsVertical) _grid.Add(cell, 0, i); else _grid.Add(cell, i, 0);
            _cells.Add((cell, label));
        }
        Paint();
    }

    private void Paint()
    {
        for (var i = 0; i < _cells.Count; i++)
        {
            var on = i == SelectedIndex;
            _cells[i].cell.SetDynamicResource(BackgroundColorProperty, on ? "FaceAppAccent" : "FaceAppTile");
            _cells[i].label.SetDynamicResource(Label.TextColorProperty, on ? "FaceAppAccentFg" : "FaceAppMuted");
        }
    }
}
