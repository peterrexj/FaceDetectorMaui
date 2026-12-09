namespace FaceVault.App.Controls;

/// <summary>Dialog helpers that hide the busy overlay while the user is being asked something (we're waiting on them, not working).</summary>
public static class Dialogs
{
    public static async Task<bool> AlertAsync(this Page page, string title, string message, string accept, string cancel)
    { using (BusyOverlay.Pause()) return await page.DisplayAlertAsync(title, message, accept, cancel); }

    public static async Task AlertAsync(this Page page, string title, string message, string cancel)
    { using (BusyOverlay.Pause()) await page.DisplayAlertAsync(title, message, cancel); }

    public static async Task<string> SheetAsync(this Page page, string title, string cancel, string? destruction, params string[] buttons)
    { using (BusyOverlay.Pause()) return await page.DisplayActionSheetAsync(title, cancel, destruction, buttons); }
}
