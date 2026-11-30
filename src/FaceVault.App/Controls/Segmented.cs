using System.Collections;

namespace FaceVault.App.Controls;

/// <summary>Pill-style segmented selector (like the Monthly | Fortnightly | Weekly row in the Loan app). Two-way <see cref="SelectedIndex"/>.</summary>
public sealed class Segmented : Border
{
    public static readonly BindableProperty ItemsProperty = BindableProperty.Create(nameof(Items), typeof(IList), typeof(Segmented), null, propertyChanged: (b, _, _) => ((Segmented)b).Rebuild());
    public static readonly BindableProperty SelectedIndexProperty = BindableProperty.Create(nameof(SelectedIndex), typeof(int), typeof(Segmented), 0, BindingMode.TwoWay, propertyChanged: (b, _, _) => ((Segmented)b).Paint());

    public IList? Items { get => (IList?)GetValue(ItemsProperty); set => SetValue(ItemsProperty, value); }
    public int SelectedIndex { get => (int)GetValue(SelectedIndexProperty); set => SetValue(SelectedIndexProperty, value); }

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
        _grid.Children.Clear(); _grid.ColumnDefinitions.Clear(); _cells.Clear();
        if (Items == null) return;
        for (var i = 0; i < Items.Count; i++)
        {
            var idx = i;
            _grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
            var label = new Label { Text = Items[i]?.ToString(), FontFamily = "LatoBold", FontSize = 14, HorizontalTextAlignment = TextAlignment.Center, VerticalTextAlignment = TextAlignment.Center };
            var cell = new Border { StrokeThickness = 0, Padding = new Thickness(8, 9), StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = new CornerRadius(9) }, Content = label };
            cell.GestureRecognizers.Add(new TapGestureRecognizer { Command = new Command(() => SelectedIndex = idx) });
            SemanticProperties.SetDescription(cell, label.Text);
            _grid.Add(cell, i, 0); _cells.Add((cell, label));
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
