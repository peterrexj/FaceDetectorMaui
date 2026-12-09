# In-App Purchase plan

One **non-consumable** purchase, "FaceVault Full Version", unlocks everything. No subscription, no account. Same pattern as LoanCalculatorMaui (`Plugin.InAppBilling`, flag kept in SecureStorage, restore flow).

## Free vs full

| | Free | Full |
|---|---|---|
| Photos scanned | first **100** (`FreeLimits.MaxScannedPhotos`) | unlimited |
| People you can open / name / edit | the **2 with the most photos** (`FreeLimits.MaxPeople`) | everyone |
| Other people | shown **blurred** with a lock; tap opens the unlock screen | normal |
| Merge duplicates (review + suggestions) | no | yes |
| Stop tracking / remove a person | no (it would shift who the "top 2" are) | yes |
| Naming a 3rd person, "not grouped" faces, quick confirm/deep match for locked people | no | yes |
| Privacy, offline use | same | same |

Change the numbers in one place: `src/FaceVault.Core/Services/FreeTier.cs` (`FreeLimits`).

## How it is enforced
- **Core** (`FreeTierService`): the unlocked set is recomputed, not stored: top 2 by photo count, ignoring removed/ignored people. Guards throw `PremiumRequiredException` in `TaggingService`, `PersonService` (rename, merge, primary face, confirm/reject, remove, stop tracking), `PersonMatchService.AcceptAsync`; lists are filtered in `NamingService`, `QuickConfirmService`, `DeepMatchService`, `MergeSuggestionService`; `ScanCoordinator` stops at the photo allowance and reports `LimitReached`.
- **App**: `PremiumState` (SecureStorage `IsPremium`), `PurchaseService` (buy / restore / price), `PaywallPage` (route `premium`), blurred cards (`FaceBlur`), banners on People and Scan, plan card in Settings. A `PremiumRequiredException` anywhere in a view model opens the paywall instead of failing.
- **Windows** is not sold through a store, so it is always unlocked.
- **Debug builds**: Settings → "Simulate full version" toggles the unlock for testing. There is no compile-time switch to leave on by mistake.

## Store setup (do before the first release build)
1. **App Store Connect** → app → Monetization → In-App Purchases → *Non-Consumable*. Product ID `com.pj.facevault.unlock`, reference name "FaceVault Full Version", pick a price tier, add a localisation and a review screenshot (the paywall). Submit it with the first app version.
2. **Google Play Console** → Monetize → In-app products → create `com.pj.facevault.unlock` (managed product), set price, activate.
3. Keep the ID identical on both stores (`PurchaseService.ProductId`).
4. Agreements, tax and banking must be complete or products stay "Missing metadata / Not available".

Suggested price: a one-time **$4.99 to $9.99** (the app has no running cost to you; compare to subscription-based photo apps).

## Testing
- iOS: Sandbox tester (App Store Connect → Users and Access → Sandbox). Sign in under Settings → Developer on the device.
- Android: add testers under Play Console → License testing; install from an internal testing track (billing does not work from a sideloaded debug APK).
- Check: buy, cancel, restore on a second device, airplane mode (should fail politely), pending payment, reinstall (silent restore at startup brings the unlock back), refund (flag is cleared at next restore only if you add a revocation check, not done yet).

## Review notes (App Review)
Mention that the purchase is a one-time unlock, the free version is fully usable up to the limits, and that Restore is in Settings and on the paywall.

## Privacy
Purchases are handled by the stores; FaceVault receives no payment or account data. Android adds the `com.android.vending.BILLING` permission. Update the store privacy answers (`STORE-PRIVACY-ANSWERS.md`): still "no data collected" by the app.

## Open items
- Create the products in both stores and test with sandbox/license testers (not possible from code).
- Refunds: on Android the startup restore re-locks the app if Google Play no longer lists the purchase. On iOS a refund is not detected (see `PENDING.md`).
- Tune limits after real user feedback.
