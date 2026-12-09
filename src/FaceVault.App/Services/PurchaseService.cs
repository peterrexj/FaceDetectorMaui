using Plugin.InAppBilling;

namespace FaceVault.App.Services;

public sealed record PurchaseOutcome(bool Success, string Message);

/// <summary>The single "full version" purchase (non-consumable) through the App Store / Google Play.</summary>
public sealed class PurchaseService(PremiumState premium)
{
    /// <summary>Same id in App Store Connect and Play Console. See Resources/Docs/IN-APP-PURCHASE-PLAN.md.</summary>
    public const string ProductId = "com.pj.facevault.unlock";
    private const string PendingKey = "PendingProductId";

    private IInAppBilling Billing => CrossInAppBilling.Current;

    /// <summary>The price in the user's currency, from the store; null when it can't be fetched.</summary>
    public async Task<string?> GetPriceAsync()
    {
#if WINDOWS
        return null;
#else
        try
        {
            if (!await Billing.ConnectAsync()) return null;
            var items = await Billing.GetProductInfoAsync(ItemType.InAppPurchase, new[] { ProductId });
            return items?.FirstOrDefault()?.LocalizedPrice;
        }
        catch { return null; }
        finally { try { await Billing.DisconnectAsync(); } catch { } }
#endif
    }

    public async Task<PurchaseOutcome> PurchaseAsync()
    {
#if WINDOWS
        return new(true, "Everything is already unlocked on Windows.");
#else
        try
        {
            if (!await Billing.ConnectAsync()) return new(false, "Can't reach the store. Check your connection and try again.");
            var p = await Billing.PurchaseAsync(ProductId, ItemType.InAppPurchase);
            if (p == null) return new(false, "Purchase cancelled.");
            switch (p.State)
            {
                case PurchaseState.Purchased or PurchaseState.Restored:
                    var ack = await Billing.FinalizePurchaseAsync([p.PurchaseToken], CancellationToken.None);
                    await premium.SetPurchasedAsync(true);          // paid: unlock even if acknowledging needs a retry
                    await SecureStorage.SetAsync(PendingKey, string.Empty);
                    return new(true, ack.All(r => r.Success)
                        ? "Thank you! FaceVault is fully unlocked."
                        : "Unlocked. The store hasn't confirmed the receipt yet — use Restore if it doesn't stay unlocked.");
                case PurchaseState.PaymentPending or PurchaseState.Purchasing or PurchaseState.Deferred:
                    await SecureStorage.SetAsync(PendingKey, ProductId);
                    return new(false, "Your payment is still processing. FaceVault unlocks as soon as the store confirms it.");
                case PurchaseState.Canceled: return new(false, "Purchase cancelled.");
                default: return new(false, "The purchase didn't go through. You haven't been charged. Please try again.");
            }
        }
        catch (InAppBillingPurchaseException e) when (e.PurchaseError == PurchaseError.UserCancelled) { return new(false, "Purchase cancelled."); }
        catch (InAppBillingPurchaseException e) when (e.PurchaseError == PurchaseError.AlreadyOwned)
        {
            await premium.SetPurchasedAsync(true);
            return new(true, "You already own FaceVault. It's unlocked again.");
        }
        catch (Exception e) { return new(false, "The purchase didn't go through: " + e.Message); }
        finally { try { await Billing.DisconnectAsync(); } catch { } }
#endif
    }

    /// <summary>Asks the store whether this account already bought it (new phone, reinstall).</summary>
    public async Task<PurchaseOutcome> RestoreAsync(bool silent = false)
    {
#if WINDOWS
        return new(true, "Everything is already unlocked on Windows.");
#else
        try
        {
            if (!await Billing.ConnectAsync()) return new(false, silent ? "" : "Can't reach the store. Check your connection and try again.");
            var owned = await Billing.GetPurchasesAsync(ItemType.InAppPurchase);
            var mine = owned?.FirstOrDefault(p => p.ProductId == ProductId && p.State is PurchaseState.Purchased or PurchaseState.Restored);
            if (mine == null)
            {
#if ANDROID
                // Google Play lists what the account owns. If it was refunded or revoked, the list no longer has it: lock again.
                if (owned != null && premium.IsPurchased) { await premium.SetPurchasedAsync(false); return new(false, silent ? "" : "The store no longer lists this purchase, so the free version is back."); }
#endif
                return new(false, silent ? "" : "No earlier purchase was found for this store account.");
            }
            try { await Billing.FinalizePurchaseAsync([mine.PurchaseToken], CancellationToken.None); } catch { }
            await premium.SetPurchasedAsync(true);
            try { SecureStorage.Remove(PendingKey); } catch { }    // a payment that was "processing" has now completed
            return new(true, "Welcome back! FaceVault is fully unlocked.");
        }
        catch (Exception e) { return new(false, silent ? "" : "Couldn't restore: " + e.Message); }
        finally { try { await Billing.DisconnectAsync(); } catch { } }
#endif
    }
}
