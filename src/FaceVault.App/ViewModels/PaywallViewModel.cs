using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FaceVault.App.Services;
using FaceVault.Core.Services;

namespace FaceVault.App.ViewModels;

[QueryProperty(nameof(Feature), "feature")]
public sealed partial class PaywallViewModel(PremiumState premium, PurchaseService store, FreeTierService free) : ObservableObject
{
    [ObservableProperty] private string feature = "";
    [ObservableProperty] private string price = "";
    [ObservableProperty] private string unlockText = "Unlock FaceVault";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasMessage))] private string? message;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(IsIdle))] private bool isBusy;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(IsLocked), nameof(LockEmoji), nameof(CloseText))] private bool isUnlocked;
    [ObservableProperty] private string headline = "Unlock FaceVault";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasReason))] private string reason = "";
    public bool HasReason => !string.IsNullOrEmpty(Reason);
    public bool HasMessage => !string.IsNullOrEmpty(Message);
    public bool IsIdle => !IsBusy;
    public bool IsLocked => !IsUnlocked;
    public string LockEmoji => IsUnlocked ? "🎉" : "🔓";
    public string CloseText => IsUnlocked ? "Done" : "Maybe later";
    public int FreePhotos => free.Limits.MaxScannedPhotos;
    public int FreePeople => free.Limits.MaxPeople;
    public string FreePhotosText => $"First {FreePhotos} photos";
    public string FreePeopleText => $"{FreePeople} people";

    partial void OnFeatureChanged(string value) => Reason = string.IsNullOrWhiteSpace(value) ? "" : $"{value} is part of the full version.";

    public async Task LoadAsync()
    {
        IsUnlocked = premium.IsPremium;
        Headline = IsUnlocked ? "FaceVault is unlocked" : "Unlock FaceVault";
        var p = await store.GetPriceAsync();
        Price = p ?? "";
        UnlockText = string.IsNullOrEmpty(p) ? "Unlock FaceVault" : $"Unlock for {p}";
    }

    [RelayCommand]
    private async Task BuyAsync()
    {
        if (IsBusy) return;
        IsBusy = true; Message = null;
        try { await Apply(await store.PurchaseAsync()); } finally { IsBusy = false; }
    }

    [RelayCommand]
    private async Task RestoreAsync()
    {
        if (IsBusy) return;
        IsBusy = true; Message = null;
        try { await Apply(await store.RestoreAsync()); } finally { IsBusy = false; }
    }

    private Task Apply(PurchaseOutcome r)
    {
        Message = r.Message;
        if (r.Success) { IsUnlocked = true; Headline = "FaceVault is unlocked"; free.Invalidate(); }
        return Task.CompletedTask;
    }

    [RelayCommand] private Task CloseAsync() => Shell.Current.GoToAsync("..");
}
