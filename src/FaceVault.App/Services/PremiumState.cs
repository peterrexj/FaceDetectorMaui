using FaceVault.Core.Services;

namespace FaceVault.App.Services;

/// <summary>
/// Whether the full version is unlocked. The store is the source of truth; this is the on-device copy
/// (secure storage) so the app works offline. Windows is not sold through a store, so it is always unlocked.
/// </summary>
public sealed class PremiumState : IPremiumState
{
    private const string Key = "IsPremium";
    private bool _purchased;
    private bool _simulated;

    public event Action? Changed;

    public PremiumState()
    {
#if WINDOWS
        _purchased = true;
#else
        try { _purchased = SecureStorage.GetAsync(Key).GetAwaiter().GetResult() == "1"; } catch { _purchased = false; }
#endif
#if DEBUG
        _simulated = Preferences.Get("debug_simulate_premium", false);
#endif
    }

    public bool IsPremium => _purchased || _simulated;
    public bool IsPurchased => _purchased;

    public async Task SetPurchasedAsync(bool value)
    {
        if (_purchased == value) return;
        _purchased = value;
        try { await SecureStorage.SetAsync(Key, value ? "1" : "0"); } catch { }
        MainThread.BeginInvokeOnMainThread(() => Changed?.Invoke());
    }

#if DEBUG
    public bool Simulated
    {
        get => _simulated;
        set { _simulated = value; Preferences.Set("debug_simulate_premium", value); MainThread.BeginInvokeOnMainThread(() => Changed?.Invoke()); }
    }
#endif
}
