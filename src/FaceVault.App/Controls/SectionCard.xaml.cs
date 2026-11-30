namespace FaceVault.App.Controls;

/// <summary>Card with a coloured strip down its left edge, a title, an optional one-line subtitle and free content.</summary>
[ContentProperty(nameof(Body))]
public partial class SectionCard : ContentView
{
    public static readonly BindableProperty TitleProperty = BindableProperty.Create(nameof(Title), typeof(string), typeof(SectionCard), "", propertyChanged: (b, _, _) => ((SectionCard)b).Refresh());
    public static readonly BindableProperty SubtitleProperty = BindableProperty.Create(nameof(Subtitle), typeof(string), typeof(SectionCard), "", propertyChanged: (b, _, _) => ((SectionCard)b).Refresh());
    /// <summary>Theme colour key for the strip: FaceAppAccent (default), FaceAppSuccess, FaceAppWarning, FaceAppDanger.</summary>
    public static readonly BindableProperty StripKeyProperty = BindableProperty.Create(nameof(StripKey), typeof(string), typeof(SectionCard), "FaceAppAccent", propertyChanged: (b, _, _) => ((SectionCard)b).Refresh());
    public static readonly BindableProperty BodyProperty = BindableProperty.Create(nameof(Body), typeof(View), typeof(SectionCard), null, propertyChanged: (b, _, n) => ((SectionCard)b).Host.Content = n as View);

    public string Title { get => (string)GetValue(TitleProperty); set => SetValue(TitleProperty, value); }
    public string Subtitle { get => (string)GetValue(SubtitleProperty); set => SetValue(SubtitleProperty, value); }
    public string StripKey { get => (string)GetValue(StripKeyProperty); set => SetValue(StripKeyProperty, value); }
    public View? Body { get => (View?)GetValue(BodyProperty); set => SetValue(BodyProperty, value); }

    public SectionCard() { InitializeComponent(); Refresh(); }

    protected override void OnBindingContextChanged()
    {
        base.OnBindingContextChanged();
        if (Host.Content != null) SetInheritedBindingContext(Host.Content, BindingContext);
    }

    private void Refresh()
    {
        TitleLabel.Text = Title; SubtitleLabel.Text = Subtitle;
        TitleLabel.IsVisible = !string.IsNullOrEmpty(Title);
        SubtitleLabel.IsVisible = !string.IsNullOrEmpty(Subtitle);
        HeaderStack.IsVisible = TitleLabel.IsVisible || SubtitleLabel.IsVisible;
        Strip.SetDynamicResource(BoxView.ColorProperty, string.IsNullOrEmpty(StripKey) ? "FaceAppAccent" : StripKey);
    }
}
