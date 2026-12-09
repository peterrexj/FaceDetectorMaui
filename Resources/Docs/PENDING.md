# Pending items

What is still open before FaceVault can be released. Update this file as items close. Last updated 2026-12-08.

## The short version (what is left)
1. **Stores:** create the product `com.pj.facevault.unlock`, set the price, test buy / restore with testers.
2. **Model licence:** decide (see `LICENSING.md`, "If you release with what you have"), then create `Resources/Release/model-licence-cleared.txt`.
3. **Your photos:** run the benchmark, tune SFace thresholds.
4. **A real phone:** try the new screens, the paywall and SFace speed.
5. **Release prep:** name and trademark check, screenshots, privacy answers, first upload.
6. **Windows (only if offered):** replace the SCRFD detector, compile on Windows.

Details for each are below.

## Needs you (cannot be done from code)

| # | Item | Why it matters | Where |
|---|---|---|---|
| 1 | **Create the in-app product** `com.pj.facevault.unlock` (non-consumable) in App Store Connect and Play Console; enable the In-App Purchase capability on the iOS App ID | Without it the Unlock button cannot sell anything | `IN-APP-PURCHASE-PLAN.md` |
| 2 | **Test buying**: buy, cancel, restore on a second device, airplane mode, pending payment, reinstall, refund. Use an iOS sandbox tester and an Android licence tester from a Play testing track | None of the purchase code has run against a real store | `IN-APP-PURCHASE-PLAN.md` |
| 3 | **Model licence decision.** Ship SFace (Apache 2.0) in Release. Confirm what SFace was trained on, get a lawyer to review, and send the InsightFace email if you still want that model. Then create `Resources/Release/model-licence-cleared.txt` | Release preflight fails until this file exists; shipping InsightFace unlicensed in a paid app is a legal risk | `LICENSING.md`, `INSIGHTFACE-LICENCE-EMAIL.md` |
| 4 | **Labelled benchmark** (50+ people, 10+ photos each): `dotnet run --project tools/FaceVault.Benchmark -c Release -- <photos>`, then tune SFace thresholds (now provisional: strong 0.60, cluster 0.55) | The wiring check only proved the model runs, not how accurate it is | `MODEL-BENCHMARK.md` |
| 5 | **Measure speed and memory on a real phone** with SFace (37 MB model; an int8 version could shrink it) | Only measured on the Mac so far | `MODEL-BENCHMARK.md` |
| 6 | **Name check**: availability in both stores, plus a trademark search for "FaceVault" | A taken name blocks the listing | `../StoreListing/NAMING.md` |
| 7 | **Pick the price** (suggested one-time $4.99 to $9.99) and set it in both stores | Needed before submission | `IN-APP-PURCHASE-PLAN.md` |
| 8a | **Build a demo photo library with no real people** (people who signed a release, or licensed stock, or generated faces) and take the screenshots from it | Real faces in store images can cause legal and store-review trouble | `CAPTURE-GUIDE.md` ("No real people") |
| 8b | **Publish the policy pages**: `facevault-privacy.html` and `facevault-disclaimer.html` are written in `YourSimpleAppsPages/privacy-policies/` but not committed or pushed. Read them, push, then paste the live URL into both stores | Both stores require a public privacy URL | `STORE-PRIVACY-ANSWERS.md` |
| 8c | **Check Google ML Kit's data disclosure** (developers.google.com/ml-kit/android-data-disclosure) and the Play Data safety form: if ML Kit sends any technical data to Google, add a sentence to the privacy policy and the form | The policy says nothing leaves the device; it must stay true | `PRIVACY-POLICY.md` |
| 8d | Fill the store privacy answers and run the store image scripts | Required by both stores | `RELEASE-GUIDE.md` |
| 9 | **First real upload**: signing, then `Resources/Release/upload-ios.sh` (never run) | Untested path | `SIGNING.md` |

## Windows (only if you offer Windows)
- The face detector is still InsightFace SCRFD (research-only). Replace it with YuNet (MIT) first.
- The Windows build has never been compiled (needs a Windows machine). Windows is always unlocked and is not sold.

## Known gaps in code
- **Hidden photos and matching:** the matching engine can still read faces from photos the free version hides (for example in suggestions). They are not shown in any list. Not audited path by path.
- **iOS refunds:** an unlock is only re-locked after a refund on Android (Google Play lists what the account owns). On iOS a refunded purchase stays unlocked on that device until reinstall.
- **No automated tests** for the Clean up page or the paywall screens (the logic lives in MAUI view models). The Core free-tier rules are tested.
- **Device checks not done:** Clean up (bulk select, progress, back arrow), the blurred cards, the Photos "hidden" banner and the paywall have been built but not tried on a device in this round.

## Done recently
- Feature graphic (`card`, no people) builds; privacy policy and disclaimer pages written for the website repo (not pushed)
- Settings and Scan tab totals now show the same capped numbers as the other tabs on the free version (scan logic still uses the real counts)
- Free tier (100 photos, top 2 people) with paywall, restore and Debug-only "Simulate full version"
- Free version shows only the first 100 scanned photos everywhere, with an unlock card on Photos
- Clean up page for bulk stop tracking and remove, with progress and a back button
- Blurred face chips for locked people on the photo tagging screen
- Store listing text now describes the free version and one-time unlock
- Startup restore now also re-checks a purchase (Android refunds) and clears a finished pending payment
- Settings picker keeps the saved model choice
