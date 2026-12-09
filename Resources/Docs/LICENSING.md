# Licensing: the one thing that can stop the release

**Status: OPEN. This is a release blocker.** `Release/preflight.sh` fails until you record a decision (see the end).

## The problem

The app ships two ONNX models in `src/FaceVault.App/Resources/Raw/`:

| File | What it is | Where it came from |
|---|---|---|
| `face_embedding.onnx` | InsightFace **w600k_mbf** (MobileFaceNet, ArcFace loss, trained on WebFace600K) | the `buffalo_sc` pack |
| `face_detector.onnx` | InsightFace **SCRFD det_500m**, used on Windows only | the same pack |

InsightFace publishes its pretrained models **for non-commercial research use**, and WebFace600K carries its own
research-use terms. Putting them in a store app is redistribution. Free apps are not exempt: the restriction is on
commercial use and redistribution, not on price, and an app that is published under your developer account, and may later
carry ads or a purchase, is not "research".

`plan.txt` section 8 says the same: check code licence, weights licence, training-data terms and redistribution terms
before shipping. The README repeats it as item 1 under "Things you must decide".

## Options (pick one)

1. **Get a commercial licence** for the models from the owner (InsightFace offers one). Keep the email or agreement.
2. **Swap in a model you may ship.** The pipeline only needs 112 x 112 RGB input, `(x - 127.5) / 127.5` scaling and a
   fixed-length embedding. Look for a face-recognition model with an explicit permissive licence (Apache-2.0 / MIT / BSD)
   **and** training data that allows commercial use. Many permissive *code* licences still have non-commercial *weights*,
   so read the weights licence, not the repo licence. After swapping:
   - bump `OnnxFaceEmbedder.ModelVersion` (stored embeddings are version-tagged and are re-processed gradually);
   - re-check the thresholds in `RecognitionOptions` (strong 0.55 / possible 0.42 / cluster 0.50 were tuned for w600k_mbf);
   - re-run `dotnet test tests/FaceVault.Core.Tests`, then scan a real library and review the groups by eye.
3. **Train or fine-tune your own** on data you have the right to use. Largest effort.
4. **Do not publish** commercially; keep the app for personal use or research.

The Android and iOS detectors (ML Kit, Apple Vision) are platform SDKs with their own terms, which allow shipping in apps:
read Google's ML Kit terms once and keep them in mind when you answer the Play Data safety form.

## Other licences to carry in the app and the store listing

- **Fonts:** Lato is SIL OFL 1.1. Keep the licence text with the font file.
- **NuGet packages** (ONNX Runtime MIT, SkiaSharp MIT, sqlite-net MIT, CommunityToolkit MIT, SQLitePCLRaw Apache-2.0): all
  permit commercial use. Some require the notice to be reproduced. An "Open source licences" screen or a `THIRD-PARTY-NOTICES.md`
  linked from the privacy page covers it. Generate the list with `dotnet list package` and add the model credit.
- **SQLite advisory:** NuGet reports NU1903 (GHSA-2m69-gcr7-jv3q) on `SQLitePCLRaw.lib.e_sqlite3`. Recheck for a patched
  version just before release; the database only holds local data.

## How to clear the blocker

When the models are licensed or replaced, write one line in `Resources/Release/model-licence-cleared.txt`, for example
`2026-12-20 swapped to <model>, <licence>, weights licence checked at <url>`. Commit that file with the change. Until the
file exists the preflight fails on purpose.


## If you release with what you have
A Release build ships **SFace** for matching, and **ML Kit (Android) / Apple Vision (iOS)** for finding faces. The InsightFace
embedding file is left out of Release builds unless you build with `-p:IncludeInsightFace=true`. This is the safe default.

| Risk | How real | Notes |
|---|---|---|
| SFace training data | Low to moderate, unverified | The SFace code and weights are Apache 2.0, so you may ship them. The open question is whether the face datasets it was trained on carry limits that reach the weights. Many commercial apps rely on similar models; I know of no case against users of Apache-licensed weights. Confirm the dataset and ask a lawyer if you want certainty. |
| Shipping InsightFace anyway | **High** | Its models are stated as non-commercial research use. A paid app is commercial use. Risks: a takedown to Apple or Google, a damages claim that grows with downloads, and a forced model switch later (everyone re-scans). Do not do this without their licence. |
| Windows detector (SCRFD) | High only if you ship Windows | It is InsightFace. Replace with YuNet (MIT) first, or do not release Windows. |
| Face-data privacy law | Low while data stays on the device | Faces never leave the phone and there is no account. Keep the privacy policy and store answers accurate; if you ever add cloud sync, backups or analytics, get legal advice first (biometric laws such as GDPR and Illinois BIPA). |
| Accuracy | Product risk, not legal | SFace is close to InsightFace on your iPad run but unmeasured. Wrong merges are the main user-visible risk, so keep the "review matches" wording. |

**To release on this basis:** accept the SFace risk knowingly, then create `Resources/Release/model-licence-cleared.txt` with the
date, the model (OpenCV SFace, Apache 2.0), a line saying InsightFace is not shipped, and your name. Preflight then passes.
Sending the InsightFace email is optional; it only matters if you later want their model.
