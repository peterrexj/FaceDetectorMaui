namespace FaceVault.Core.Services;

/// <summary>The width-breakpoint math behind layout behaviors that switch between a stacked (narrow) and
/// side-by-side (wide) arrangement, kept pure/testable separately from the MAUI behaviors that use it.</summary>
public static class ResponsiveLayout
{
    public static bool IsWide(double width, double breakpoint) => width >= breakpoint;
}
