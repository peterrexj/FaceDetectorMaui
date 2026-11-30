namespace FaceVault.Core.Models;

/// <summary>A decoded, orientation-corrected, downscaled JPEG handed to detectors/preprocessors.</summary>
public sealed class ImageData
{
    public required byte[] Jpeg { get; init; }
    public int Width { get; init; }
    public int Height { get; init; }
}

public sealed class DetectedFace
{
    public required NormalizedRect Bounds { get; init; }
    public float? Roll { get; init; }
    public float? Yaw { get; init; }
    public float Confidence { get; init; } = 1f;
    public FaceLandmarks? Landmarks { get; init; }
}

/// <summary>Model-ready face: aligned crop converted to a tensor plus display/quality by-products.</summary>
public sealed class FaceCrop
{
    /// <summary>NCHW float32, length 3*Height*Width, already normalised for the embedding model.</summary>
    public required float[] Tensor { get; init; }
    public int Width { get; init; }
    public int Height { get; init; }
    public float Sharpness { get; init; }
    public byte[]? ThumbnailJpeg { get; init; }
    public bool WasAligned { get; init; }
}

public sealed class FaceQuality
{
    public float Overall { get; init; }
    public float Sharpness { get; init; }
    public float Pose { get; init; }
    public float Size { get; init; }
}

public enum PhotoPermissionResult { Granted, Limited, Denied }

public sealed class DevicePhoto
{
    public required string Id { get; init; }
    public string? FileName { get; init; }
    public int Width { get; init; }
    public int Height { get; init; }
    public DateTime DateCreated { get; init; }
    public DateTime DateModified { get; init; }
}
