using System.Collections;

namespace FaceVault.App.Controls;

/// <summary>Row of overlapping circular faces, with a "+N" bubble when there are more than fit.</summary>
public sealed class AvatarStack : ContentView
{
    public static readonly BindableProperty ItemsProperty = BindableProperty.Create(nameof(Items), typeof(IEnumerable), typeof(AvatarStack), null, propertyChanged: (b, _, _) => ((AvatarStack)b).Rebuild());
    public static readonly BindableProperty TotalProperty = BindableProperty.Create(nameof(Total), typeof(int), typeof(AvatarStack), 0, propertyChanged: (b, _, _) => ((AvatarStack)b).Rebuild());
    public IEnumerable? Items { get => (IEnumerable?)GetValue(ItemsProperty); set => SetValue(ItemsProperty, value); }
    /// <summary>Real number of people, so the "+N" bubble can say how many aren't shown.</summary>
    public int Total { get => (int)GetValue(TotalProperty); set => SetValue(TotalProperty, value); }

    private const double Size = 54, Step = 36;

    private void Rebuild()
    {
        var shown = Items?.Cast<ImageSource>().Take(6).ToList() ?? [];
        var extra = Math.Max(0, Total - shown.Count);
        var slots = shown.Count + (extra > 0 ? 1 : 0);
        if (slots == 0) { Content = null; return; }
        var layout = new AbsoluteLayout { WidthRequest = Size + (slots - 1) * Step, HeightRequest = Size };
        for (var i = 0; i < shown.Count; i++)
        {
            var ring = new Border { StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = new CornerRadius(Size / 2) }, StrokeThickness = 3, Content = new Image { Source = shown[i], Aspect = Aspect.AspectFill } };
            ring.SetDynamicResource(Border.StrokeProperty, "FaceAppHeroPeopleStart");
            ring.SetDynamicResource(BackgroundColorProperty, "FaceAppSurface");
            AbsoluteLayout.SetLayoutBounds(ring, new Rect(i * Step, 0, Size, Size));
            layout.Add(ring);
        }
        if (extra > 0)
        {
            var more = new Border { StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = new CornerRadius(Size / 2) }, StrokeThickness = 3 };
            more.SetDynamicResource(Border.StrokeProperty, "FaceAppHeroPeopleStart");
            more.SetDynamicResource(BackgroundColorProperty, "FaceAppAccent");
            var l = new Label { Text = $"+{extra}", FontFamily = "LatoBold", FontSize = 15, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center };
            l.SetDynamicResource(Label.TextColorProperty, "FaceAppAccentFg");
            more.Content = l;
            AbsoluteLayout.SetLayoutBounds(more, new Rect(shown.Count * Step, 0, Size, Size));
            layout.Add(more);
        }
        Content = layout;
    }
}
