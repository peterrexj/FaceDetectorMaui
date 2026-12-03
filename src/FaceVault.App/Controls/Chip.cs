namespace FaceVault.App.Controls;

/// <summary>Small rounded pill with one line of text; <see cref="IsAccent"/> fills it with the accent colour.</summary>
public sealed class Chip : Border
{
    public static readonly BindableProperty TextProperty = BindableProperty.Create(nameof(Text), typeof(string), typeof(Chip), "", propertyChanged: (b, _, n) => { var c = (Chip)b; c._label.Text = (string)n; c.InvalidateMeasure(); });
    public static readonly BindableProperty IsAccentProperty = BindableProperty.Create(nameof(IsAccent), typeof(bool), typeof(Chip), false, propertyChanged: (b, _, _) => ((Chip)b).Paint());

    private readonly Label _label = new() { FontFamily = "LatoBold", FontSize = 13, LineBreakMode = LineBreakMode.NoWrap };
    public string Text { get => (string)GetValue(TextProperty); set => SetValue(TextProperty, value); }
    public bool IsAccent { get => (bool)GetValue(IsAccentProperty); set => SetValue(IsAccentProperty, value); }

    public Chip()
    {
        StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = new CornerRadius(16) };
        StrokeThickness = 0; Padding = new Thickness(12, 6); Content = _label; Paint();
    }

    private void Paint()
    {
        this.SetDynamicResource(BackgroundColorProperty, IsAccent ? "FaceAppAccent" : "FaceAppTile");
        _label.SetDynamicResource(Label.TextColorProperty, IsAccent ? "FaceAppAccentFg" : "FaceAppFg");
    }
}
