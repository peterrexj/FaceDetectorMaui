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

    /// <summary>Theme brush key (e.g. FaceAppHeroScanBrush): when set the card is drawn as a gradient hero card with no side strip.</summary>
    public static readonly BindableProperty HeroKeyProperty = BindableProperty.Create(nameof(HeroKey), typeof(string), typeof(SectionCard), "", propertyChanged: (b, _, _) => ((SectionCard)b).Refresh());
    public string HeroKey { get => (string)GetValue(HeroKeyProperty); set => SetValue(HeroKeyProperty, value); }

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
        var hero = !string.IsNullOrEmpty(HeroKey);
        Strip.IsVisible = !hero;
        Inner.ColumnDefinitions[0].Width = hero ? new GridLength(0) : new GridLength(6);
        if (hero)
        {
            if (Application.Current?.Resources.TryGetValue("HeroStyle", out var st) == true && st is Style hs) Card.Style = hs;
            Card.SetDynamicResource(Border.BackgroundProperty, HeroKey);
        }
        Strip.SetDynamicResource(BoxView.ColorProperty, string.IsNullOrEmpty(StripKey) ? "FaceAppAccent" : StripKey);
    }
}
