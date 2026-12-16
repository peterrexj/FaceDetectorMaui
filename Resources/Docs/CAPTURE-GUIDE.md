# Taking the raw screenshots

You take **raw** screenshots by hand (or partly with `Screenshots/capture_ios.sh`). Do not frame or crop them. The scripts
in `Screenshots/` add the device frame, a clean 9:41 status bar and the headline, and build the feature graphic and promo
video from the same files. Raw captures are committed (they are the source); everything the scripts produce is not.

## 1. Whose faces? (read first)

FaceVault's screenshots are pictures of faces. Only use faces you have the right to publish:

- **Best:** AI-generated or licensed stock portraits, or photos of friends and family who have agreed in writing.
- **Never:** strangers, celebrities, children without a parent's consent, or anyone's private library.
- Names in the shots should be made up (Sam, Priya, Alex ...). Do not show your own contacts.
- The app does not label strangers, so a believable story is a family or friends group: 8 to 12 people, 6 to 10 photos each.

Make one **demo library** of ~150 to 300 photos with those faces, then keep it. The scripts in `../../scripts/transfer-photos.ps1`
copy a folder into an emulator or simulator's gallery.

## 2. Devices and sizes

| Store listing | Capture on | Raw size | Folder in `Screenshots/Captures/` | File prefix |
|---|---|---|---|---|
| iPhone 6.9" | iOS Simulator **iPhone 17 Pro Max** | 1320 x 2868 | `ios-iphone-6.9/` | `iOS-` |
| iPad 13" | iOS Simulator **iPad Pro 13-inch (M5)** | 2064 x 2752 | `ios-ipad-13/` | `iOS-` |
| Android phone | Emulator, e.g. `Medium_Phone_API_36.1` | 1080 x 2160 (or similar) | `android-phone/` | `Android-` |
| Android 10" tablet | **nothing to capture**: reuses the iPad shots | | | |

Check the size once: `sips -g pixelWidth -g pixelHeight <file>.png`. If the iPhone is not 1320 x 2868, use another
simulator; the frame is drawn for that size. Apple only requires one iPhone size (6.9") and one iPad size (13") now, and
scales them down; Google Play needs at least 2 phone screenshots (aim for 8).

## 3. Set up the app (once per device)

1. Install a **Debug** build: `cd src/FaceVault.App && ./run-ios.sh --device "iPhone 17 Pro Max"` (iPad: `--device "iPad Pro 13-inch (M5)"`;
   Android: `pwsh ./run-android.ps1`).
2. Add the demo library to the device's photos (see section 1).
3. Use the **Dark** theme (default) and leave the font alone.
4. In the Scan tab, scan the whole demo library. Wait until it says "Library up to date".
5. Name most people with the guided flow (People ▸ Name people), but **leave 4 to 6 unnamed** and a few "not grouped yet", so the
   screens show work still to do.
6. Open a group photo and name 2 or 3 faces so the face boxes show names.
7. iOS only: press **Shift+Cmd+K** to connect the hardware keyboard so you can type names.
8. No keyboard showing, no half-typed field, no error banner, no progress spinner in the shot.

## 4. The shots

Name each file exactly as shown (prefix + name), e.g. `iOS-default-04-photo-tag.png` / `Android-default-04-photo-tag.png`.
The scripts find files by name and skip any that are missing.

| # | Screen | What it should show | Save as | iPhone | iPad | Android |
|---|---|---|---|:-:|:-:|:-:|
| 1 | **Photos** tab | the grid full of thumbnails with face-count badges | `default-01-photos` | ✓ | ✓ | ✓ |
| 2 | **People** tab | grid of people cards with faces, some named, some "Person N" | `default-02-people` | ✓ | ✓ | ✓ |
| 3 | **Scan** tab | "Library up to date" with the ring and the numbers, plus the Next steps card | `default-03-scan` | ✓ | ✓ | ✓ |
| 4 | A group photo (tap one from Photos) | faces boxed, 2 or 3 named, the tag editor open on one | `default-04-photo-tag` | ✓ | ✓ | ✓ |
| 5 | People ▸ **Name people** | a big face, sample faces underneath, the name field | `default-05-naming` | ✓ | ✓ | ✓ |
| 6 | A **person** page | the hero, the face strip and a grid of their photos | `default-06-person` | ✓ | ✓ | ✓ |
| 7 | **Deep match** (from a face in a photo) | the "From your list" tiles with match rings, a few ticked | `default-07-deep-match` | ✓ | ✓ | ✓ |
| 8 | **Confirm matches** (Quick confirm) | two or three groups with ticked faces | `default-08-quick-confirm` | ✓ | ✓ | ✓ |
| 9 | **Home** tab | the home dashboard | `default-09-home` | ✓ | | |
| 10 | **Settings** tab | the "private by design" hero and the switches | `default-10-settings` | ✓ | ✓ | ✓ |

Shots 1 to 8 and 10 feed the store images (8 per device). The headline for each is in `HERO` in `make_store_images.py`; shot 9 is
unused by default (add it to `HERO` if you want it). The tablet list `TABLET_HERO` uses shots 1, 2, 3, 4, 6, 7, 8, 10.

## 5. How to take them

| Platform | How |
|---|---|
| iOS Simulator | **Cmd+S** (saves to the Desktop) or `xcrun simctl io booted screenshot ~/Desktop/<name>.png` |
| Android emulator | `adb exec-out screencap -p > <name>.png`, or the camera icon in the emulator toolbar |

**Semi-automatic (iOS):** with the Debug build installed and the demo library scanned, from `Resources/Screenshots/`:

```bash
./capture_ios.sh                           # iPhone: Photos, People, Scan, Naming, Quick confirm, Settings
./capture_ios.sh "iPad Pro 13-inch (M5)"   # iPad
```

It uses the app's Debug test hooks (`FACEVAULT_TAB`, `FACEVAULT_ROUTE`; see the README). Screens that need a specific photo
or person (4, 6, 7) cannot be opened that way: take those by hand. Check every picture before you keep it.

Then move the files into place and build:

```bash
cd Resources/Screenshots
python3 compress_images.py                    # shrink the committed PNGs (lossless)
python3 make_store_images.py -s 1,2           # classic + panorama, all three devices
python3 make_store_images.py tablet10 -s 1    # Android tablet, from the iPad shots
python3 make_feature_graphic.py               # Google Play feature graphic (1024 x 500)
python3 make_promo_video.py                   # HTML promo (open Store/promo/16x9/index.html)
```

Upload from `Store/<device>/<style>/` to App Store Connect and Play Console.

## 6. Traps

- A raw simulator status bar shows a real clock and carrier; the script repaints it. Raw files are not store-ready alone.
- The first run on a new simulator may show a permission prompt or an Apple sign-in sheet; dismiss them before shooting.
- Android: set the theme by hand and do not wipe app data between shots.
- Stale builds photograph the old UI. Rebuild after any UI change, then retake.
- After the UI changes, re-run `make_feature_graphic.py` too if the Scan screen figures changed (`CARD` at its top mirrors them).

## No real people in store images
Store screenshots, the feature graphic and the promo video must not show real people unless each one has agreed in writing.
Both stores expect you to own or have rights to everything shown, and a recognisable face is personal data in most places.
Never use photos from your own library or from the benchmark and test sets.

| Option | Good | Watch out |
|---|---|---|
| **People who agreed** (you, family, friends) with a short written release saying the images may appear in store listings and ads | Real, believable faces the detector finds | Get it in writing, from a parent for children. They can withdraw later, so keep the date and the release |
| **Stock photos with a model release** that allows commercial and advertising use | Easy, no one to chase | Read the licence: free sites often say people are *not* model-released. Use a paid or release-verified source |
| **Computer-generated faces** from a tool whose terms allow commercial use | No real person | Check the generator's licence. Faces must look real enough for the detector to find them |
| Cartoons or avatars | Zero risk | The detector will not find them, so the app screens will look empty |

Do not blur faces in the images: it hides what the app does. The app's own locked-person blur is fine to show.

Build one **demo library** of about 30 to 60 photos (a few people repeated across photos, plus a couple of group shots), put it
in a folder on the simulator or emulator, and scan only that folder before taking captures. The Scan, People, Photos and
Person screens then show faces you have the right to use.

The feature graphic (`make_feature_graphic.py card`) is drawn from scratch and contains no photos, so it is safe now.
The variants with phones (`card-thumbs`, `card-phone`, `phone-fan`, `phone-stats`, `light-duo`, `sunset-tablet`) use captures,
so only build them after the captures come from the demo library.

## Android / Google Play quick path

Everything above applies; this is the Play-only shortcut. You need nothing from an iPhone or iPad for a phone-only Play listing.

**What Play needs**

| Asset | Spec | Made by |
|---|---|---|
| Phone screenshots | 2 to 8, PNG/JPEG, 16:9 to 9:16, each side 320 to 3840 px | `make_store_images.py android` |
| 10" tablet screenshots (optional) | 1600 x 2560 | `make_store_images.py tablet10` (from the iPad shots) |
| Feature graphic | 1024 x 500 | `make_feature_graphic.py` |
| App icon | 512 x 512, 32-bit PNG | `StoreListing/iap/app-icon-512.png` |
| In-app product icon | 512 to 1080 px, 1:1, no text | `StoreListing/iap/iap-icon-1024.png` |
| Promo video (optional) | YouTube URL | `make_promo_video.py` / `make_promo_mp4.py` |
| Photo-permission demo video | short screen recording (see `STORE-PRIVACY-ANSWERS.md`) | record by hand, below |

**Steps**

1. Emulator: a Pixel-style AVD, API 34+ (for example `Medium_Phone_API_36.1`), 1080 x 2160 or similar. Dark theme.
2. Put the demo library on it: `adb push ./demo-photos /sdcard/Pictures/Demo`, then
   `adb shell am broadcast -a android.intent.action.MEDIA_SCANNER_SCAN_FILE -d file:///sdcard/Pictures/Demo`
   (or `scripts/transfer-photos.ps1` on Windows).
3. Install a Debug build: `cd src/FaceVault.App && pwsh ./run-android.ps1`. Grant photo access, scan the demo folder until "Library up to date", then stage the app as in section 3.
4. Capture shots 1 to 8 and 10 (section 4), in order, straight into place:
   ```bash
   adb exec-out screencap -p > Resources/Screenshots/Captures/android-phone/Android-default-01-photos.png
   ```
   Repeat with `-02-people`, `-03-scan`, `-04-photo-tag`, `-05-naming`, `-06-person`, `-07-deep-match`, `-08-quick-confirm`, `-10-settings`.
5. Look at each file. No keyboard, error banner, spinner, notification icons or real faces.
6. Build and upload:
   ```bash
   cd Resources/Screenshots
   python3 compress_images.py
   python3 make_store_images.py android -s 1,2
   python3 make_feature_graphic.py card
   ```
   Upload from `Store/android-phone/<style>/` and `Store/feature-graphic/`.

**Photo-permission demo video** (Play asks for it with the READ_MEDIA_IMAGES declaration): `adb shell screenrecord /sdcard/demo.mp4`
(Ctrl+C to stop, max 3 min), then `adb pull /sdcard/demo.mp4`. Show: open the Scan tab, start a full-library scan, progress,
then People filling with grouped faces. Say or caption that nothing leaves the device.

**In-app purchase screenshot:** Play does not ask for one, but App Store Connect does: capture the paywall (route `premium`) the same way.
