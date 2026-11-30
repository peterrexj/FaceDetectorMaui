namespace FaceVault.Core.Models;

/// <summary>Canonical rectangle: origin top-left, every value 0..1 relative to the oriented image.</summary>
public readonly record struct NormalizedRect(float X, float Y, float Width, float Height)
{
    public float Right => X + Width;
    public float Bottom => Y + Height;
    public float Area => Width * Height;

    public NormalizedRect Clamp()
    {
        var x = Math.Clamp(X, 0, 1);
        var y = Math.Clamp(Y, 0, 1);
        var r = Math.Clamp(Right, 0, 1);
        var b = Math.Clamp(Bottom, 0, 1);
        return new NormalizedRect(x, y, Math.Max(0, r - x), Math.Max(0, b - y));
    }
}

/// <summary>Canonical point: origin top-left, 0..1.</summary>
public readonly record struct NormalizedPoint(float X, float Y);

/// <summary>Five-point landmarks. "Left" means the left side of the image, not of the person.</summary>
public sealed class FaceLandmarks
{
    public NormalizedPoint LeftEye { get; init; }
    public NormalizedPoint RightEye { get; init; }
    public NormalizedPoint Nose { get; init; }
    public NormalizedPoint MouthLeft { get; init; }
    public NormalizedPoint MouthRight { get; init; }
}
