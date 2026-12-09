# App name

**Decision: keep the brand "FaceVault" and say what it does next to it.** Not yet checked for availability or trademarks.

## Why keep FaceVault
- "Face" says what it does and "Vault" says private/on-device, which is the main reason to buy.
- Bundle ID, product ID (`com.pj.facevault.unlock`), code and listing text already use it. Renaming later only changes
  the display name; IDs cannot change once published.

## The one risk
Many "vault" apps hide or lock photos, so users may expect a photo locker and you share search with them. Fix: put the
purpose right beside the name and in the subtitle.

## Store names (limit is 30 characters in both stores)

| Option | Chars | Use |
|---|---|---|
| **FaceVault: Photo People Finder** | 30 | **Chosen.** App Store name and Play title (`appstore-fields.txt`) |
| FaceVault: Sort Photos by Face | 30 | Alternative if the above is taken or reads badly |
| FaceVault | 9 | Short name on the device home screen (the app's display name) |

"FaceVault: Find People in Photos" is 32 characters, too long for either store; use it in descriptions instead.
Subtitle (App Store, 30): "Find people in your photos". Put "private, offline, no account" in the promotional text.

## If you want a different brand
Descriptive names without the "vault" confusion: "FaceSort", "PeopleSort". Blander and probably more crowded; only
switch if "FaceVault" is taken or a trademark search finds a problem.

## Before committing
1. Search the name in App Store Connect (create the app record to reserve it) and Play Console.
2. Run a trademark search for "FaceVault" (it is a common name).
3. If it changes, update: `appstore-fields.txt`, `play-*` files, `Resources/Screenshots` captions, privacy policy,
   `ApplicationTitle` in `FaceVault.App.csproj`, and the docs.
