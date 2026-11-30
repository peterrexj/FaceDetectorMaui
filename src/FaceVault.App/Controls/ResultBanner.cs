namespace FaceVault.App.Controls;

/// <summary>Coloured takeaway line at the bottom of a card ("about $1,547/mo headroom remaining" in the Loan app).</summary>
public sealed class ResultBanner : Border
{
    public static readonly BindableProperty TextProperty = BindableProperty.Create(nameof(Text), typeof(string), typeof(ResultBanner), "", propertyChanged: (b, _, n) => ((ResultBanner)b)._label.Text = (string)n);
    /// <summary>Theme colour key: FaceAppAccent (default), FaceAppSuccess, FaceAppWarning, FaceAppDanger.</summary>
    public static readonly BindableProperty ToneKeyProperty = BindableProperty.Create(nameof(ToneKey), typeof(string), typeof(ResultBanner), "FaceAppAccent", propertyChanged: (b, _, _) => ((ResultBanner)b).Refresh());

    private readonly Label _label = new() { FontFamily = "LatoBold", FontSize = 14, LineBreakMode = LineBreakMode.WordWrap };

    public string Text { get => (string)GetValue(TextProperty); set => SetValue(TextProperty, value); }
    public string ToneKey { get => (string)GetValue(ToneKeyProperty); set => SetValue(ToneKeyProperty, value); }

    public ResultBanner()
    {
        StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = new CornerRadius(10) };
        StrokeThickness = 0; Padding = new Thickness(14, 10);
        _label.SetDynamicResource(Label.TextColorProperty, "FaceAppAccentFg");
        Content = _label; Refresh();
    }

    private void Refresh() => this.SetDynamicResource(BackgroundColorProperty, string.IsNullOrEmpty(ToneKey) ? "FaceAppAccent" : ToneKey);
}
