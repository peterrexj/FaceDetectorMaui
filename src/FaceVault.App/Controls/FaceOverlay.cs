using FaceVault.Core.Models;

namespace FaceVault.App.Controls;

public sealed record OverlayFace(Guid Id, NormalizedRect Bounds, string? Label, bool Confirmed);

/// <summary>
/// Draws face boxes over an AspectFit image and reports which box was tapped.
/// Each face gets a small numbered badge (a tick once confirmed) so nothing covers the faces themselves;
/// only the selected face shows its name, in a single label above its box.
/// </summary>
public sealed class FaceOverlay : GraphicsView, IDrawable
{
    private const float BadgeRadius = 11f;
    private const float MinTouch = 44f;

    private IReadOnlyList<OverlayFace> _faces = [];
    private double _aspect = 1;
    private Guid? _selected;

    public event EventHandler<Guid>? FaceTapped;

    public FaceOverlay()
    {
        Drawable = this;
        StartInteraction += (_, e) =>
        {
            var p = e.Touches.FirstOrDefault();
            // Small faces get a bigger invisible touch target; nearest centre wins when targets overlap.
            var hit = _faces.Select(f => (f, r: TouchRect(f.Bounds)))
                            .Where(x => x.r.Contains(p))
                            .OrderBy(x => Distance(x.r, p))
                            .Select(x => x.f)
                            .FirstOrDefault();
            if (hit != null) FaceTapped?.Invoke(this, hit.Id);
        };
    }

    public void Set(IReadOnlyList<OverlayFace> faces, double aspect, Guid? selected)
    {
        _faces = faces; _aspect = aspect <= 0 ? 1 : aspect; _selected = selected;
        Invalidate();
    }

    private RectF ImageRect()
    {
        var w = (float)Width; var h = (float)Height;
        if (w <= 0 || h <= 0) return RectF.Zero;
        var viewAspect = w / h;
        if (_aspect > viewAspect) { var ih = w / (float)_aspect; return new RectF(0, (h - ih) / 2, w, ih); }
        var iw = h * (float)_aspect; return new RectF((w - iw) / 2, 0, iw, h);
    }

    private RectF Rect(NormalizedRect n)
    {
        var r = ImageRect();
        return new RectF(r.X + n.X * r.Width, r.Y + n.Y * r.Height, n.Width * r.Width, n.Height * r.Height);
    }

    private RectF TouchRect(NormalizedRect n)
    {
        var r = Rect(n);
        var dx = Math.Max(0, (MinTouch - r.Width) / 2);
        var dy = Math.Max(0, (MinTouch - r.Height) / 2);
        return new RectF(r.X - dx, r.Y - dy, r.Width + 2 * dx, r.Height + 2 * dy);
    }

    private static float Distance(RectF r, PointF p)
    {
        var cx = r.X + r.Width / 2; var cy = r.Y + r.Height / 2;
        return (cx - p.X) * (cx - p.X) + (cy - p.Y) * (cy - p.Y);
    }

    private static Color Res(string key, Color fallback)
        => Application.Current?.Resources.TryGetValue(key, out var v) == true && v is Color c ? c : fallback;

    public void Draw(ICanvas canvas, RectF dirtyRect)
    {
        var accent = Res("FaceAppAccent", Colors.Teal);
        var success = Res("FaceAppSuccess", Colors.Green);
        var warn = Res("FaceAppWarning", Colors.Orange);
        var onColor = Res("FaceAppAccentFg", Colors.Black);
        var w = (float)Width; var h = (float)Height;

        // Selected face is drawn last so it sits on top of any neighbour.
        var ordered = _faces.Select((f, i) => (f, i)).OrderBy(x => x.f.Id == _selected ? 1 : 0).ToList();
        foreach (var (f, i) in ordered)
        {
            var r = Rect(f.Bounds);
            var selected = f.Id == _selected;
            var color = f.Confirmed ? success : f.Label != null ? accent : warn;

            canvas.StrokeColor = selected ? accent : color;
            canvas.StrokeSize = selected ? 4 : 2.5f;
            canvas.DrawRoundedRectangle(r, 8);
            if (selected) { canvas.FillColor = accent.WithAlpha(0.16f); canvas.FillRoundedRectangle(r, 8); }

            // Numbered badge floating just above the head (tick when confirmed) — never on top of the face, even for tiny faces.
            var cx = Math.Clamp(r.X + r.Width / 2, BadgeRadius, Math.Max(BadgeRadius, w - BadgeRadius));
            var cy = Math.Clamp(r.Y - BadgeRadius - 2, BadgeRadius, Math.Max(BadgeRadius, h - BadgeRadius));
            canvas.FillColor = color;
            canvas.FillCircle(cx, cy, BadgeRadius);
            canvas.StrokeColor = Colors.Black.WithAlpha(0.35f);
            canvas.StrokeSize = 1;
            canvas.DrawCircle(cx, cy, BadgeRadius);
            canvas.Font = Microsoft.Maui.Graphics.Font.DefaultBold;
            canvas.FontSize = 12;
            canvas.FontColor = onColor;
            canvas.DrawString(f.Confirmed ? "✓" : (i + 1).ToString(), cx - BadgeRadius, cy - BadgeRadius, BadgeRadius * 2, BadgeRadius * 2,
                HorizontalAlignment.Center, VerticalAlignment.Center);

            // Only the selected face shows its name — one label, above the box, kept inside the image.
            if (selected && f.Label != null)
            {
                canvas.FontSize = 13;
                var chipW = Math.Min(Math.Max(60, f.Label.Length * 8f + 20), w - 8);
                var chipX = Math.Clamp(r.X + r.Width / 2 - chipW / 2, 4, Math.Max(4, w - chipW - 4));
                var chipY = cy - BadgeRadius - 28 >= 2 ? cy - BadgeRadius - 28 : Math.Min(r.Bottom + 6, h - 26);
                var chip = new RectF(chipX, chipY, chipW, 24);
                canvas.FillColor = accent;
                canvas.FillRoundedRectangle(chip, 12);
                canvas.FontColor = onColor;
                canvas.DrawString(f.Label, chip, HorizontalAlignment.Center, VerticalAlignment.Center, TextFlow.ClipBounds);
            }
        }
    }
}
