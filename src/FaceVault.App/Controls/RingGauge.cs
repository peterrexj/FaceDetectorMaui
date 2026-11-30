namespace FaceVault.App.Controls;

/// <summary>Circular progress ring with a big label in the middle.</summary>
public sealed class RingGauge : GraphicsView, IDrawable
{
    public static readonly BindableProperty ProgressProperty = BindableProperty.Create(nameof(Progress), typeof(double), typeof(RingGauge), 0.0, propertyChanged: (b, _, _) => ((RingGauge)b).Invalidate());
    public static readonly BindableProperty TextProperty = BindableProperty.Create(nameof(Text), typeof(string), typeof(RingGauge), "", propertyChanged: (b, _, _) => ((RingGauge)b).Invalidate());
    public double Progress { get => (double)GetValue(ProgressProperty); set => SetValue(ProgressProperty, value); }
    public string Text { get => (string)GetValue(TextProperty); set => SetValue(TextProperty, value); }

    public RingGauge() => Drawable = this;

    private static Color Res(string key, Color fallback)
        => Application.Current?.Resources.TryGetValue(key, out var v) == true && v is Color c ? c : fallback;

    public void Draw(ICanvas canvas, RectF rect)
    {
        const float thick = 11f;
        var size = Math.Min(rect.Width, rect.Height) - thick - 2;
        if (size <= 0) return;
        var x = rect.Center.X - size / 2; var y = rect.Center.Y - size / 2;
        var accent = Res("FaceAppAccent", Colors.Teal);
        var fg = Res("FaceAppFg", Colors.White);

        canvas.StrokeSize = thick; canvas.StrokeLineCap = LineCap.Round;
        canvas.StrokeColor = fg.WithAlpha(0.14f);
        canvas.DrawEllipse(x, y, size, size);

        var p = (float)Math.Clamp(Progress, 0, 1);
        canvas.StrokeColor = accent;
        if (p >= 0.999f) canvas.DrawEllipse(x, y, size, size);
        else if (p > 0.004f) canvas.DrawArc(x, y, size, size, 90, 90 - 360 * p, true, false);   // starts at 12 o'clock, clockwise

        canvas.FontColor = fg; canvas.Font = Microsoft.Maui.Graphics.Font.DefaultBold;
        canvas.FontSize = Text.Length > 4 ? 22 : 30;
        canvas.DrawString(Text, rect, HorizontalAlignment.Center, VerticalAlignment.Center);
    }
}
