namespace FaceVault.Core.Models;

/// <summary>A folder / album of photos on the device (Android: a MediaStore bucket such as "Camera").</summary>
public sealed record PhotoFolder(string Id, string Name, int Count);
