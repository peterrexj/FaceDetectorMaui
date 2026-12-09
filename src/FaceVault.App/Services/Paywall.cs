namespace FaceVault.App.Services;

/// <summary>Opens the "Unlock FaceVault" screen from anywhere.</summary>
public static class Paywall
{
    public static async Task OpenAsync(string? feature = null)
    {
        try
        {
            if (Shell.Current?.CurrentPage?.GetType().Name == "PaywallPage") return;
            var q = string.IsNullOrWhiteSpace(feature) ? "" : "?feature=" + Uri.EscapeDataString(feature);
            await MainThread.InvokeOnMainThreadAsync(() => Shell.Current!.GoToAsync("premium" + q));
        }
        catch { /* the shell isn't ready; nothing to show */ }
    }
}
