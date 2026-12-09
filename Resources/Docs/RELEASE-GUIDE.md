# How to release FaceVault

Everything you need to ship a version, in order. Run the commands from the repository root unless a folder is named.
The scripts and text this guide mentions are all in `Resources/`; the build scripts are in `src/FaceVault.App/`.

## 0. Once only

1. **Settle the model licence.** `Docs/LICENSING.md`. Nothing else matters until this is resolved. (Blocker.)
2. Create the accounts: Apple Developer Program (paid), Google Play Console (one-off fee), and a place to host the privacy policy.
3. Create credentials and keep them out of git: `Docs/SIGNING.md`.
4. Host the privacy policy: `Docs/PRIVACY-POLICY.md` (fill in the blanks, publish at a public URL).
5. Create the app records: App Store Connect (bundle id `com.pj.facevault`) and Play Console (package `com.pj.facevault`).
6. Check the name is available in both stores (`StoreListing/appstore-fields.txt`).
7. Make the demo library and capture the screenshots: `Docs/CAPTURE-GUIDE.md`.

## 1. Every release

### a. Prepare

```bash
git switch main && git pull
Resources/Release/bump-version.sh 1.1.0          # display version + build number (build number must always go up)
$EDITOR Resources/StoreListing/release-notes.md  # what's new
python3 Resources/StoreListing/check_listing.py
Resources/Release/preflight.sh --tests           # blockers must be zero
git commit -am "Release 1.1.0" && git tag v1.1.0
```

If the UI changed since the last release: retake the screenshots and rebuild the store images (see the capture guide).

### b. Android (Google Play)

```bash
export FACEVAULT_KEYSTORE=... FACEVAULT_KEY_ALIAS=... FACEVAULT_KEYSTORE_PASS=...
cd src/FaceVault.App && pwsh ./publish-android-facevault.ps1
```

Upload the printed `.aab` to Play Console ▸ Testing ▸ Internal testing first, install it from the Play link on a real phone,
run through `docs/manual-test-scenarios.md`, then promote to Production. A **new personal developer account must run a closed
test with at least 12 testers for 14 days before it can publish to production** (check Google's current rule).

### c. iOS (App Store)

```bash
export IOS_CODESIGN_KEY="Apple Distribution: ..." IOS_PROVISION="..."
cd src/FaceVault.App && ./publish-ios-facevault.sh
APP_STORE_KEY_ID=... APP_STORE_ISSUER_ID=... ../../Resources/Release/upload-ios.sh <the .ipa it printed>
```

Wait for processing, then in App Store Connect: attach the build to the version, upload the screenshots (iPhone 6.9" and iPad
13"), paste the text from `StoreListing/`, fill the App Privacy and review-notes fields from `Docs/STORE-PRIVACY-ANSWERS.md`, and
use **TestFlight** on a real iPhone and iPad before submitting for review.

### d. Windows (optional, not a store listing yet)

```powershell
cd src\FaceVault.App; .\publish-windows-facevault.ps1      # produces publish\windows-win-x64.zip
```

The Windows target has never been compiled or run (see the README). Build and test it on a Windows machine before offering
it to anyone. Microsoft Store distribution needs an MSIX package, which is not set up.

### e. After submitting

- Keep the tag and the signed artefacts (`.aab`, `.ipa`) for that release.
- Watch the review. Common rejections for this kind of app: missing/unclear photo-permission justification (Play), privacy
  answers that do not match the app, a broken privacy URL, screenshots that do not show the real app.
- Put the date and version in `Docs/RELEASE-CHECKLIST.md` history.

## 2. What the scripts do

| Script | Purpose |
|---|---|
| `Release/preflight.sh [--tests]` | Fails on blockers: secrets in git, model licence undecided, backup/INTERNET/privacy-manifest problems, test hooks outside `#if DEBUG`, listing over limits. |
| `Release/bump-version.sh <ver> [build]` | Sets version and build number in the csproj. |
| `Release/upload-ios.sh <ipa>` | Uploads to App Store Connect with an API key. Not yet run end to end. |
| `StoreListing/check_listing.py` | Counts characters against each console limit. |
| `Screenshots/make_store_images.py` | Raw captures into framed store images (20 styles). |
| `Screenshots/make_feature_graphic.py` | Play feature graphic 1024 x 500, several variants. |
| `Screenshots/make_promo_video.py`, `make_promo_mp4.py`, `make_promo_music.py` | Promo video as HTML, then a real MP4 with generated music. |
| `Screenshots/convert_to_webp.py`, `compress_images.py` | Image helpers. |
| `Screenshots/capture_ios.sh` | Semi-automatic iOS captures using the Debug hooks. |
