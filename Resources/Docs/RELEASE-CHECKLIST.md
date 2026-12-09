# Release checklist

Tick these for every release. `Release/preflight.sh --tests` automates the ones marked (auto).

## Already good in the code today

- Android `allowBackup=false`, no INTERNET permission in our own manifest (auto; Play Billing adds one to the built app)
- iOS privacy manifest present, declares UserDefaults, tracking off, no collected data (auto)
- `NSPhotoLibraryUsageDescription` present and matches behaviour (auto)
- `ITSAppUsesNonExemptEncryption = false` (auto)
- Test hooks are `#if DEBUG` only (auto)
- No hard-coded secrets; signing via environment variables (auto)
- Display name, bundle id `com.pj.facevault`, icon and splash set via `MauiIcon` / `MauiSplashScreen`

## Blockers before the first public release

| # | Item | Where |
|---|---|---|
| 1 | **Model licence**: the bundled InsightFace models are non-commercial. License or replace them. (auto) | `Docs/LICENSING.md` |
| 2 | Create your own Android upload key and Apple distribution certificate and profile | `Docs/SIGNING.md` |
| 3 | Publish the privacy policy at a public URL | `Docs/PRIVACY-POLICY.md` |
| 4 | Real-device testing of scan, naming, deep match on a physical iPhone and Android phone (so far verified on simulator/emulator only; the emulator photo picker was empty) | `docs/manual-test-scenarios.md` |
| 5 | Play **photo permission declaration** and demo video | `Docs/STORE-PRIVACY-ANSWERS.md` |
| 6 | Screenshots taken with faces you have the right to publish | `Docs/CAPTURE-GUIDE.md` |

## Known gaps to decide on (not necessarily blockers)

- **No database encryption.** Data is in the app sandbox and out of backups, but not encrypted at rest. Say nothing in the
  store text that implies encryption.
- **Recognition thresholds are provisional** (strong 0.55, possible 0.42, cluster 0.50): not measured on a labelled set. Expect
  wrong matches; the store text already tells people to review them.
- **Windows build** has never been compiled or run. Do not advertise Windows until it has.
- **Publish scripts untested end to end** (Android AAB, iOS IPA, upload). Do a dry run to TestFlight and Play internal testing
  before the real release date.
- **SQLite advisory** NU1903 on `SQLitePCLRaw.lib.e_sqlite3`: recheck for a patched package at release time.
- **iOS Vision landmarks on the simulator** are unreliable; check alignment on hardware.
- **Background scanning** is not attempted: scans run while the app is open and resume.
- **Crash reporting is absent** (the Loan app uses Sentry). That keeps the privacy answers simple. If you add it, update every
  privacy answer (see `STORE-PRIVACY-ANSWERS.md`).
- **Accessibility:** face tiles and cards have no screen-reader labels yet; both stores favour apps that work with VoiceOver / TalkBack.
- **Localisation:** English only (`DefaultLanguage` en-au).

## Every release

| Item | iOS | Android |
|---|---|---|
| Version up (`Release/bump-version.sh`) | ApplicationDisplayVersion + ApplicationVersion | same csproj values feed `versionName` / `versionCode` |
| `preflight.sh --tests` shows no blockers | ✓ | ✓ |
| Release notes written | `StoreListing/release-notes.md` | same |
| Screenshots current with the UI | 6.9" iPhone + 13" iPad | phone (+ tablet 10" if offered) |
| Listing text within limits | `check_listing.py` | `check_listing.py` |
| Tested on a real device from the store test track | TestFlight, iPhone and iPad | Internal testing, phone (and tablet) |
| Fresh install and upgrade-from-previous both tested | ✓ | ✓ |
| Privacy answers still true | App Privacy | Data safety |
| Tag the commit, keep the `.ipa` / `.aab` | `git tag vX.Y.Z` | |

## Test pass (about 20 minutes, on a real device)

1. Fresh install ▸ allow photo access ▸ scan ▸ progress ring moves ▸ finishes with a summary.
2. Deny photo access ▸ the app explains how to allow it ▸ allow it in Settings ▸ coming back works.
3. Android only: choose "Select photos" ▸ the app says it can only see those photos.
4. Name people (guided flow) ▸ merge two ▸ a name that exists joins the person.
5. Deep match ▸ tick faces ▸ they join the person ▸ Confirm matches ▸ nothing reappears after you confirm it.
6. Kill the app mid-scan ▸ reopen ▸ scan resumes.
7. Settings ▸ Delete all face data ▸ People and Photos are empty ▸ the photo library itself is untouched.
8. Light theme: every page readable. Rotate the iPad / tablet: layouts hold.
9. A library of 1,000+ photos: Photos, People and Not grouped yet scroll smoothly and show spinners while loading.

## History

| Version | Date | Store | Notes |
|---|---|---|---|
| | | | |

## In-App Purchase
- [ ] Product `com.pj.facevault.unlock` created in App Store Connect and Play Console (see `IN-APP-PURCHASE-PLAN.md`)
- [ ] Bought / cancelled / restored with a sandbox tester (iOS) and a licence tester (Android)
- [ ] "Simulate full version" is a Debug-only switch (nothing to remove for Release)
- [ ] Store listing mentions the free version and the one-time unlock
