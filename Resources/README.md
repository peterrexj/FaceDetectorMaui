# Resources: release, store and marketing

Everything needed to take FaceVault from "it works" to "it is in the stores", plus the tools that make the store graphics.
The pattern comes from the Loan Affordability Calculator repo (`LoanCalculatorMaui`): text and scripts are committed, generated
images and videos are not, and nothing secret is ever in git.

```
Resources/
  README.md                this guide
  Docs/
    RELEASE-GUIDE.md         the whole release, step by step (start here)
    RELEASE-CHECKLIST.md     blockers, known gaps, per-release list, a 20-minute test pass
    LICENSING.md             the face-model licence problem (a release BLOCKER) and third-party notices
    SIGNING.md               Android upload key, Apple certificate/profile, API key; env vars; what never goes in git
    PRIVACY-POLICY.md        draft policy to host at a public URL (both stores require one)
    STORE-PRIVACY-ANSWERS.md Apple App Privacy, Play Data safety, Play photo-permission declaration, review notes
    CAPTURE-GUIDE.md         which screenshots to take, how, with whose faces
  StoreListing/            copy-paste text for both stores + check_listing.py (character limits) + release-notes.md
  Release/
    preflight.sh             fails on blockers (secrets in git, licence, privacy, debug hooks, listing)
    bump-version.sh          sets version and build number
    upload-ios.sh            App Store Connect upload with an API key
  Screenshots/             Python tools: store images, feature graphic, promo video/MP4/music, WebP; see its README
    Captures/<device>/       raw screenshots (committed)
    Store/                   generated output (git-ignored)
```

## Quick start

```bash
pip3 install pillow
# 1. take raw screenshots           -> Docs/CAPTURE-GUIDE.md
# 2. build the images
cd Resources/Screenshots
python3 make_store_images.py -s 1,2             # App Store / Play phone + iPad images
python3 make_store_images.py tablet10 -s 1      # Android 10" tablet
python3 make_feature_graphic.py                 # Play feature graphic
python3 make_promo_video.py                     # promo page (MP4: see Screenshots/README.md)
# 3. check and publish
cd ..; Release/preflight.sh --tests
python3 StoreListing/check_listing.py
# then follow Docs/RELEASE-GUIDE.md
```

## What was taken from the Loan repo, and what was not

| Taken and adapted | Notes |
|---|---|
| Store-image generator (20 styles, 13 phone skins, tablet 10" and landscape) | Headlines, captures and font changed for FaceVault (Lato) |
| Feature graphic generator | The card is now a FaceVault Scan-hero mock |
| Promo video (HTML), MP4 renderer, music generator, WebP converter | Scenes, figures and copy rewritten; Loan-only mock scenes removed |
| Store-listing text structure and character-limit checks | Rewritten for FaceVault; `check_listing.py` is new |
| Release checklist, version rules | FaceVault's own blockers and known gaps |
| `.gitignore` rules for generated store assets | |

| Deliberately not taken | Why |
|---|---|
| Keystore, `.cer`, Apple ID, signing identity, passwords | They belong to the Loan app and must not be reused or copied |
| `publish-ios.sh`, `mac-upload-script.sh`, `publish-ios-from-windows.ps1` | They pass an Apple ID password on the command line; replaced by API-key upload |
| Appium UI-test screenshot automation | Out of scope (you take captures by hand); `capture_ios.sh` covers part of it |
| Website guide generator (`make_guide_*.py`) | It writes into the Loan website repo; add a FaceVault guide there when the site exists |
| Sentry / premium / IAP release items | FaceVault has none of them today |

## Things still to decide (also in the checklist)

1. Model licence (blocker).
2. App name availability, support email and the privacy-policy URL.
3. Whether to offer Windows (never compiled yet), and whether to add crash reporting (changes the privacy answers).

What is still open before release: `Docs/PENDING.md`.
