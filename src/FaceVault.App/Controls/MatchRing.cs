namespace FaceVault.App.Controls;

/// <summary>
/// A face photo inside a ring that fills clockwise to the match percentage and shifts red → amber → green as the match gets stronger.
/// Percent &lt;= 0 draws only a faint neutral track (nothing to compare yet).
/// </summary>
public sealed class MatchRing : Grid, IDrawable
{
    public static readonly BindableProperty SourceProperty = BindableProperty.Create(nameof(Source), typeof(ImageSource), typeof(MatchRing), null,
        propertyChanged: (b, _, n) => ((MatchRing)b)._image.Source = (ImageSource?)n);
    public static readonly BindableProperty PercentProperty = BindableProperty.Create(nameof(Percent), typeof(double), typeof(MatchRing), 0.0,
        propertyChanged: (b, _, _) => ((MatchRing)b)._ring.Invalidate());
    public ImageSource? Source { get => (ImageSource?)GetValue(SourceProperty); set => SetValue(SourceProperty, value); }
    public double Percent { get => (double)GetValue(PercentProperty); set => SetValue(PercentProperty, value); }

    private readonly GraphicsView _ring = new();
    private readonly Border _photo = new() { StrokeThickness = 0 };
    private readonly Image _image = new() { Aspect = Aspect.AspectFill };

    public MatchRing()
    {
        _ring.Drawable = this;
        _photo.SetDynamicResource(BackgroundProperty, "FaceAppSurface");
        _photo.Content = _image;
        // GraphicsView swallows touches on Android, which would stop a tap on the ring reaching whatever wraps it.
        _ring.InputTransparent = true; _photo.InputTransparent = true;
        Children.Add(_ring);
        Children.Add(_photo);
        SizeChanged += (_, _) => Relayout();
    }

    private static float Thickness(double size) => (float)Math.Max(3.5, size * 0.085);

    private void Relayout()
    {
        var size = Math.Min(Width, Height);
        if (size <= 0) return;
        var inset = Thickness(size) + 3;
        _photo.Margin = new Thickness(inset);
        _photo.StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = new CornerRadius((size - 2 * inset) / 2) };
        _ring.Invalidate();
    }

    private static Color Res(string key, Color fallback)
        => Application.Current?.Resources.TryGetValue(key, out var v) == true && v is Color c ? c : fallback;

    /// <summary>0 → red, 0.5 → amber, 0.8+ → green (smooth in between).</summary>
    public static Color ColorFor(double fraction)
    {
        var red = Color.FromRgb(0xE5, 0x48, 0x4D); var amber = Color.FromRgb(0xF2, 0xB6, 0x65); var green = Color.FromRgb(0x3D, 0xD6, 0x8C);
        var p = Math.Clamp(fraction, 0, 1);
        if (p <= 0.5) return Lerp(red, amber, p / 0.5);
        return Lerp(amber, green, Math.Min(1, (p - 0.5) / 0.3));
    }

    private static Color Lerp(Color a, Color b, double t)
        => new((float)(a.Red + (b.Red - a.Red) * t), (float)(a.Green + (b.Green - a.Green) * t), (float)(a.Blue + (b.Blue - a.Blue) * t));

    public void Draw(ICanvas canvas, RectF rect)
    {
        var thick = Thickness(Math.Min(rect.Width, rect.Height));
        var size = Math.Min(rect.Width, rect.Height) - thick;
        if (size <= 0) return;
        var x = rect.Center.X - size / 2; var y = rect.Center.Y - size / 2;

        canvas.StrokeSize = thick; canvas.StrokeLineCap = LineCap.Round;
        canvas.StrokeColor = Res("FaceAppFg", Colors.White).WithAlpha(0.14f);
        canvas.DrawEllipse(x, y, size, size);

        var p = (float)Math.Clamp(Percent / 100.0, 0, 1);
        if (p <= 0.004f) return;
        canvas.StrokeColor = ColorFor(p);
        if (p >= 0.999f) canvas.DrawEllipse(x, y, size, size);
        else canvas.DrawArc(x, y, size, size, 90, 90 - 360 * p, true, false);   // from 12 o'clock, clockwise
    }
}
