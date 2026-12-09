# Comparing face-recognition models

Why: the InsightFace model in the app is research-only (see `LICENSING.md`). The app can now run a commercially usable model,
**OpenCV SFace** (Apache 2.0), next to the InsightFace one, and the benchmark tool measures both on the same faces.

## What is in the app

| | InsightFace w600k_mbf | OpenCV SFace |
|---|---|---|
| Licence | non-commercial research only | Apache 2.0 (files); training-data provenance still to be checked |
| Used in | Debug builds only (development and benchmark baseline) | Release builds (default), and selectable in Debug |
| Size / dimensions | 13 MB / 512 | 37 MB / 128 |
| Input | RGB, (x − 127.5) / 127.5 | RGB, raw 0..255 (the model's graph does its own scaling) |
| File | `Resources/Raw/face_embedding.onnx` | `Resources/Raw/face_recognition_sface_2021dec.onnx` |
| Thresholds (strong / cluster) | 0.55 / 0.50 | **0.60 / 0.55, provisional** |

- **Release builds leave `face_embedding.onnx` out of the package** and force SFace (`FaceVault.App.csproj`, "LICENCE GATE"). For a
  private release-mode test only: `dotnet build -c Release -p:IncludeInsightFace=true` (never publish that).
- **Debug builds default to InsightFace** so your existing test data is untouched. To try SFace: Settings ▸ Recognition model
  (developer) ▸ pick it ▸ quit and reopen ▸ Scan. Faces are re-processed with the new model; names you gave are kept.
- Thresholds and the match-percentage display are kept per model, because the models score differently.

## Running the benchmark

```bash
# Real test: one folder per person, 10+ photos each, 50+ people for a decision
dotnet run --project tools/FaceVault.Benchmark -c Release -- ~/benchmark-photos --out report.md

# options
#   --models sface,insight    which models (default: all)
#   --max-per-person 40       photos used per person
#   --probe-input             also run SFace with the wrong input scaling, to prove the scaling is right
#   --augment N               wiring check only, for an unlabelled folder (see below)
```

Layout: `benchmark-photos/Anna/1.jpg 2.jpg ...`, `benchmark-photos/Ben/...`. The biggest face in each photo is taken as that person, so
use photos where the labelled person is the main subject. Include different years, light, angles, glasses, beards, and low quality.
Use only photos you may use; do not commit them. The detector in the tool is SCRFD (InsightFace, research-only): it is used for the test only.

What to read in the report: the line "**Same people found at 1 in 10,000 false matches**" and "**Auto-assign ... right / found**".
Pick the model with the higher "found" at that point, then set `StrongMatch` near that score and `ClusterThreshold` near the 1-in-1,000 score in
`EmbeddingModels.cs`, and re-check the grouping lines.

## First result: wiring check only (2026-12-08)

40 unlabelled event photos, every detected face given 4 synthetic variants (mirror, brighter, darker, noise). **This is not an accuracy result:**
the "same person" pairs are copies of one crop, and the same real person appearing in several photos counts as "different", which inflates the tails.

What it did prove:

- Both models run through the same detector, aligner and code, and give sensible output (128 and 512 numbers).
- **SFace's input scaling is right**: with the wrong scaling the same-person score falls to 0.91 and closest-person accuracy to 44%, against ~100% with the right one.
- **SFace scores different people higher than InsightFace** (median 0.125 vs 0.023, 95th percentile 0.288 vs 0.160). A threshold copied from InsightFace would merge
  different people: at 0.42 groups were only 33% pure against 59% for InsightFace at 0.50. The provisional SFace thresholds were raised to 0.60 / 0.55, which matched
  InsightFace's purity on this data. Treat them as a guess until a labelled run.
- Speed on a Mac with 2 threads: SFace 9.8 ms per face, InsightFace 6.9 ms. SFace is 37 MB; OpenCV also publishes a smaller int8 version worth testing.

## Still to do before relying on SFace

1. Run the labelled benchmark above (50+ people, mixed conditions) and compare "found at 1 in 10,000" between the models.
2. Check SFace's training data in its paper and have the licence and data provenance reviewed (see `LICENSING.md`).
3. Re-measure speed on a real phone. Try the int8 SFace to cut the 37 MB.
4. Windows still uses the InsightFace SCRFD detector. Replace it (YuNet, MIT) before offering Windows.
