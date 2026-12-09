# FaceVault — offline face tagging & recognition (.NET MAUI, Android + iOS)

Pick a photo (a group shot works great), see every face boxed, **tap a face and give it a name**.
FaceVault learns those names and then finds the same people across your library — entirely on the
device. No account, no cloud, no network code, no analytics.

Built to the design in `plan.txt`, using the same SDK/TFMs, theme system and visual language as
`LoanCalculatorMaui` (`net10.0-android36.0`, `net10.0-ios27.2`, MAUI 10.0.110, SDK 10.0.401).

## What it does

| Area | Behaviour |
|---|---|
| **Photos tab** | Choose a photo with the system picker → faces are detected and drawn as boxes → tap a face (or its row) → type a name or tap an existing one → *Save name*. Faces matching someone you've already named are pre-labelled as *suggested* until you confirm. |
| **People tab** | Grid of people. Open one to rename, review "Is this them?" (✓ confirm / ✕ not this person — rejection is permanent), see all their photos, or remove them. *Merge* combines duplicate people. |
| **Scan tab** | Scans the whole library: detect → align → embed → match to named people → cluster the rest into unnamed groups. Incremental, checkpointed per photo, pausable, resumable, retry-failed. |
| **Settings** | Theme (Dark/Light), scan mode (Balanced / Fast / Saver), match & grouping strictness, rebuild index, **delete all face data**. |
| **Name people** | Guided "who is this?" flow (*x of N*): unnamed people first, then faces that weren't grouped with anyone. A name that already exists merges into that person. Summary at the end. |
| **Merge review** | The People tab checks for people who are probably the same ("Found N possible matches", with x/y progress) and walks you through them one pair at a time. Never merges without a tap; "Different people" is remembered. |
| **Not grouped yet** | Faces seen once (DBSCAN noise, `ClusterMinPoints = 2`) aren't people yet. They're listed here; tapping one opens its photo with that face selected. |

**Look & feel** follows the Loan app's gradient hero cards, but each tab has its own: a photo collage (Photos), an avatar stack with chips (People), a progress ring (Scan), a "private by design" checklist (Settings) and a portrait banner (Person). Shared pieces in `Controls/`: `SectionCard` (accent-strip cards), `ResultBanner`, `Segmented`, `Chip`, `RingGauge`, `AvatarStack`, `PageHeader`. Everything is driven by the `FaceApp*` theme keys (including per-page `FaceAppHero*Start/End` gradients).

## Releasing

Store text, privacy answers, signing notes, the store-image / feature-graphic / promo-video tools and a pre-release check live in [`Resources/`](Resources/README.md). Start with `Resources/Docs/RELEASE-GUIDE.md`. **The bundled InsightFace models are non-commercial: see `Resources/Docs/LICENSING.md` before publishing.**

## Architecture

```
src/FaceVault.Core   net10.0, no UI/platform deps — models, interfaces, SQLite, matcher, clusterer,
                     PersonService (name/merge/reject/confirm), TaggingService, ScanCoordinator
src/FaceVault.App    MAUI app — views/view-models, theme, Skia preprocessing, ONNX embedder,
                     Platforms/iOS (PhotoKit + Vision) and Platforms/Android (MediaStore + ML Kit)
tests/FaceVault.Core.Tests   xUnit — 26 tests: vector math, matcher, DBSCAN, full scan pipeline with
                     fakes (incremental, resume, bad photo, model change, removal), tagging, corrections
```

Detection ≠ recognition (plan §2): `IFaceDetector` (platform) → `IFacePreprocessor` (Skia, 5-point
ArcFace alignment to 112×112) → `IFaceEmbedder` (ONNX Runtime, 512-d) → cosine matching → DBSCAN.
Platform types never leave `Platforms/*`; everything crossing the boundary is normalised
(top-left origin, 0..1, EXIF applied).

Data (SQLite, private app storage, excluded from backup): `Photos`, `Faces` (embedding BLOB +
model version), `Persons`, `PersonFaces` (state: automatic / user-confirmed / user-rejected),
`ScanJobs`, `Settings`, with a versioned migration runner. Original photos are never copied
(except photos you pick via the picker, which are kept in private storage so they can be re-opened).

## Build & run

Develop on macOS **or** Windows. `TargetFrameworks` switches by host: macOS → Android + iOS; Windows → Android +
**native Windows desktop** (`net10.0-windows10.0.19041.0`; iOS needs a Mac). Scripts mirror the Loan app's; run them from `src/FaceVault.App/`.

| Task | macOS | Windows |
|---|---|---|
| Unit tests (no device) | `dotnet test tests/FaceVault.Core.Tests` | same |
| Build | `dotnet build -f net10.0-android36.0` / `-f net10.0-ios27.2` | `dotnet build -f net10.0-android36.0` / `-f net10.0-windows10.0.19041.0` |
| Run on iOS simulator | `./run-ios.sh` (`--device "iPad Pro 13-inch (M5)"`, `--logs`) | n/a |
| Run on Android emulator | `pwsh ./run-android.ps1` (`-Tablet`, `-Avd <name>`) | `pwsh ./run-android.ps1` (or `powershell`) |
| Run as Windows desktop app | n/a | `.\run-windows.ps1` (`-Release`, `-Photos D:\Pics`) |
| Publish Windows app (zip) | n/a | `.\publish-windows-facevault.ps1` (`-Rid win-arm64`) |
| Publish Android AAB | `pwsh ./publish-android-facevault.ps1` | same |
| Publish iOS IPA | `./publish-ios-facevault.sh` | n/a |

`run-android.ps1` finds the SDK (`ANDROID_HOME`) and a JDK 17+ (`JAVA_HOME_OVERRIDE` to force), boots/reuses an
emulator, builds, installs and launches. `Directory.Build.props` pins the JDK 21 path on macOS only.

**Release signing uses environment variables — nothing secret is in the repo.** For Android set
`FACEVAULT_KEYSTORE`, `FACEVAULT_KEY_ALIAS`, `FACEVAULT_KEYSTORE_PASS` (and optionally `FACEVAULT_KEY_PASS`)
before `publish-android-facevault.ps1`. For iOS set the identity/profile in the csproj iOS Release block or via
`IOS_CODESIGN_KEY` / `IOS_PROVISION`. Create your own keystore/profile; the Loan app's are deliberately not reused.

### Copying test photos to an emulator / simulator
`pwsh ./scripts/transfer-photos.ps1` (macOS and Windows) walks you through numbered menus: platform → device → source
folder → options (include sub-folders and keep structure, overwrite existing, images only) → destination. Android files go to
`/sdcard/Pictures` (or DCIM/Download) with a media scan so Gallery and FaceVault see them; iOS files go to the simulator's
Photos app (flat, and Photos can't overwrite) or FaceVault's Documents folder (structure kept). `-DryRun` previews;
parameters such as `-Platform android -Source <dir> -Recursive -NoOverwrite -AllFiles` skip the matching prompts.

### Windows desktop notes
- **Detection**: Windows has no built-in landmark detector, so it uses InsightFace's SCRFD (`Resources/Raw/face_detector.onnx`,
  the `det_500m` model from the same buffalo_sc pack as the embedder, same non-commercial licence) via ONNX Runtime.
  Its post-processing lives in `FaceVault.Core/Detection/ScrfdDecoder.cs` (unit-tested); the model file is excluded from the
  Android/iOS packages.
- **Photo library**: your Pictures folder (recursively) plus any folders in `FACEVAULT_PHOTO_DIRS` (`;`-separated). Photos
  stay where they are. JPEG/PNG/BMP/WebP/GIF only (no HEIC). The "choose a photo" picker also works.
- **Packaging**: unpackaged, self-contained (plain `.exe` folder / zip) — no MSIX certificate needed.
- ⚠️ The Windows target was written on a Mac and **has not been compiled or run on Windows**. The SCRFD detector, decoder and
  image normalizer were exercised on macOS (real photos: 11 and 8 faces found in two group shots); the WinUI host, csproj
  Windows settings and scripts have not been. Expect a first-build fix or two.

### Debug-only simulator hooks (`#if DEBUG`, `App.xaml.cs`)
`FACEVAULT_IMPORT=/a.jpg;/b.jpg` imports and analyses files then opens the last one,
`FACEVAULT_TAGFIRST=a.jpg FACEVAULT_TAGNAME=Name` tags that photo's first face,
`FACEVAULT_AUTOSCAN=1` starts a library scan, `FACEVAULT_TAB=People` opens a tab,
`FACEVAULT_DUMP=/dir` writes the aligned 112×112 crops, `FACEVAULT_ROUTE=naming|merge|unsorted|photo?photoId=…&faceId=…` opens a pushed page. Pass them with `SIMCTL_CHILD_` on iOS.

## ⚠️ Things you must decide / know before shipping

1. **Model licence.** `Resources/Raw/face_embedding.onnx` is InsightFace's `w600k_mbf`
   (MobileFaceNet, ArcFace, trained on WebFace600K). It was used here to prove the pipeline.
   **InsightFace's pretrained models are published for non-commercial research use.**
   Plan §8 is explicit: verify code, weights, training-data and redistribution terms before
   committing. Replace the file (same 112×112 RGB, (x-127.5)/127.5 input) with a model you may
   ship and bump `OnnxFaceEmbedder.ModelVersion` — stored embeddings are version-tagged and will be
   re-processed gradually.
2. **Thresholds are provisional.** Defaults (`RecognitionOptions`: strong 0.55, possible 0.42,
   cluster 0.50) were sanity-checked on a handful of photos (same person ≈ 0.64, different people
   ≤ 0.08) — *not* calibrated. Do the plan §61 evaluation (FAR/FRR/ROC) on a labelled set and on real
   devices. The Settings sliders adjust them at runtime.
3. **Vision landmarks on the iOS Simulator** come back geometrically squashed; the preprocessor
   validates landmarks and otherwise synthesises them from the face box (`SkiaFacePreprocessor.Plausible`).
   This is also the safety net on real devices. Re-check alignment quality on hardware.
4. **No database encryption yet** (plan §45). Data is in the app sandbox, excluded from iCloud/Android
   backup, but not encrypted at rest. SQLCipher + a Keychain/Keystore-held key is the next step.
5. **Release signing** needs your own Android keystore and iOS profile (env-var driven, see Build & run); the publish scripts are untested end to end.
6. **SQLite advisory.** NuGet reports NU1903 (GHSA-2m69-gcr7-jv3q) on `SQLitePCLRaw.lib.e_sqlite3`; 2.1.11 is the newest release and is still flagged. The DB only holds local data, but re-check for a patched release before shipping.
7. **Android ONNX Runtime packaging.** The OnnxRuntime NuGet also ships glibc `linux-arm64` natives that the Android RID fallback picks over the AAR's bionic build (`dlopen failed: libdl.so.2`). `FaceVault.App.csproj` has a `DropGlibcOnnxForAndroid` target that removes them — keep it.
8. **Verification status.** iOS: verified on the simulator through the debug import hook (PhotoKit scan and the system picker not exercised). Android: emulator run confirmed MediaStore listing (554 photos), ML Kit detection, ONNX model load and the scan pipeline; the naming/tagging UI was not driven on Android (the emulator's photo picker came up empty).
9. Background scanning is not attempted — scans run while the app is open and resume after a kill.

## Not done / future (per plan)
ANN vector index (not needed below ~100k faces), perceptual-hash dedupe, face-detail split tool,
thermal/battery throttling hooks (mode selector exists; no OS signal wiring), SQLCipher.

## Deep match and quick confirm

- **Deep match** (button next to "Who is face N?"): ranks the people you've named, then shows **From your list** (faces already grouped with that person, strong matches pre-ticked) and an on-demand **Scan the unmarked faces** search. Ring colour/percent is a display scale, not a probability. Copies of the same picture imported twice are never offered as look-alikes.
- **"N more faces look like X · Review"** appears after you name a face (photo screen and guided naming) and opens Deep match with X preselected.
- **Confirm matches**: lists matches the app made on its own, grouped by person, strong ones ticked; one tap confirms. Reached from the Scan and People pages.
