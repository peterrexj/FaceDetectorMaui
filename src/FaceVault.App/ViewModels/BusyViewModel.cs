using CommunityToolkit.Mvvm.ComponentModel;

namespace FaceVault.App.ViewModels;

/// <summary>
/// Base for view models that load things. Gives them (1) <see cref="RunAsync"/> so the page's
/// <see cref="Controls.BusyOverlay"/> can show a spinner, and (2) a page-level cancellation token:
/// when the user leaves the page, <see cref="CancelLoading"/> stops whatever is still loading so nothing keeps
/// the app busy behind their back; if something was cut short, <see cref="WasInterrupted"/> tells the page to reload on return.
/// </summary>
public abstract partial class BusyViewModel : ObservableObject
{
    [ObservableProperty] private bool isWorking;
    [ObservableProperty] private string? workingText;
    private int _depth;
    private CancellationTokenSource _page = new();

    /// <summary>Cancelled when the user leaves the page. Pass it into every long load / thumbnail loop.</summary>
    protected CancellationToken PageToken => _page.Token;
    /// <summary>True when a load was cut short by leaving the page (so the page should load again when it comes back).</summary>
    public bool WasInterrupted { get; protected set; }

    /// <summary>Call from the page's OnDisappearing.</summary>
    public void CancelLoading() => _page.Cancel();

    /// <summary>Call from OnAppearing: returns true if a fresh token was issued because work had been interrupted.</summary>
    public bool TakeInterrupted()
    {
        if (!_page.IsCancellationRequested) return false;
        _page.Dispose(); _page = new();
        var was = WasInterrupted; WasInterrupted = false;
        return was;
    }

    protected async Task RunAsync(string? text, Func<Task> work)
    {
        if (_depth++ == 0) { WorkingText = text; IsWorking = true; }
        try { await work(); }
        catch (OperationCanceledException) when (_page.IsCancellationRequested) { WasInterrupted = true; }
        catch (FaceVault.Core.Services.PremiumRequiredException e) { await FaceVault.App.Services.Paywall.OpenAsync(e.Feature); }
        finally { if (--_depth == 0) IsWorking = false; }
    }

    /// <summary>Runs a user action; if the free version doesn't allow it, shows the unlock screen instead of failing.</summary>
    protected static async Task<bool> GuardAsync(Func<Task> action)
    {
        try { await action(); return true; }
        catch (FaceVault.Core.Services.PremiumRequiredException e) { await FaceVault.App.Services.Paywall.OpenAsync(e.Feature); return false; }
    }
}
