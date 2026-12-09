# Store listing text

Copy each file's contents straight into the console field named below. Nothing here is generated; edit the files,
then run `python3 check_listing.py` to confirm every field is inside its limit.

| File | Goes in | Limit | Format |
|---|---|---|---|
| `play-short-description.txt` | Google Play ▸ Short description | 80 | Plain text |
| `play-full-description.html` | Google Play ▸ Full description | 4000 | Basic HTML (`<b>`, `<i>`, `<u>`) |
| `appstore-description.txt` | App Store Connect ▸ Description | 4000 | Plain text only |
| `appstore-fields.txt` | App Store Connect ▸ Name, Subtitle, Promotional text, Keywords | 30 / 30 / 170 / 100 | Plain text only |

- **Google Play:** keep to `<b>`, `<i>`, `<u>` and plain line breaks. Line breaks are kept as they are, so the file uses
  real newlines and no `<br>` tags (they would double the spacing). Preview the listing before publishing.
- **App Store:** no HTML (tags show as literal text). Bullets are the `•` character. Keywords are comma separated with no
  spaces; the name and subtitle are indexed too, so do not repeat their words (the checker warns about it).
- **Claims:** the text says the app is private and offline. That is true today (no network code of its own; the INTERNET permission in the built Android app comes from the Play Billing library;
  `allowBackup=false`). If that ever changes, change the text, the privacy policy and both stores' privacy
  answers at the same time. See `../Docs/STORE-PRIVACY-ANSWERS.md`.
- **Free version and one-time unlock are described** in both descriptions and the release notes. If the limits in
  `FreeLimits` change, change the numbers here too (`../Docs/IN-APP-PURCHASE-PLAN.md` has the full table).
- The last line ("can make mistakes, review matches") is deliberate honesty about face matching. Keep it.
- **Release notes ("What's new")** go in `release-notes.md` (one block per version); paste the newest into both consoles.
- **Name:** the App Store name is "FaceVault: Photo People Finder" (30 characters, the maximum). The Play Store title can
  be just "FaceVault" or the same text (30 characters max). Check the name is free in both stores before you commit.
  Reasoning, alternatives and the pre-launch checks are in `NAMING.md`.
