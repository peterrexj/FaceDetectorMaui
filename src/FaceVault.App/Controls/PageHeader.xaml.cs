namespace FaceVault.App.Controls;

public partial class PageHeader : ContentView
{
    public static readonly BindableProperty TitleProperty = BindableProperty.Create(nameof(Title), typeof(string), typeof(PageHeader), "", propertyChanged: (b, _, n) => ((PageHeader)b).TitleLabel.Text = (string)n);
    public static readonly BindableProperty SubtitleProperty = BindableProperty.Create(nameof(Subtitle), typeof(string), typeof(PageHeader), "", propertyChanged: (b, _, n) => { var h = (PageHeader)b; h.SubtitleLabel.Text = (string)n; h.SubtitleLabel.IsVisible = !string.IsNullOrEmpty((string)n); });
    public string Title { get => (string)GetValue(TitleProperty); set => SetValue(TitleProperty, value); }
    public string Subtitle { get => (string)GetValue(SubtitleProperty); set => SetValue(SubtitleProperty, value); }
    public PageHeader() { InitializeComponent(); SubtitleLabel.IsVisible = false; }
}
