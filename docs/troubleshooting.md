# Troubleshooting

Known build/runtime issues and their fixes. Add to this file as new ones turn up.

## iOS build fails: `library 'ortext_stub.xcframework/ios-arm64-simulator/libortext_stub.a' not found`

**Symptom**

```
error: ld: library 'Platforms/iOS/Native/ortext_stub.xcframework/ios-arm64-simulator/libortext_stub.a' not found
clang++: error: linker command failed with exit code 1 (use -v to see invocation)
```

The error appears at the **link** step, after all C#/XAML has already compiled successfully — so
it's never caused by a code change, only by the native stub files being missing.

**Cause**

`FaceVault.App.csproj` references `Platforms/iOS/Native/ortext_stub.xcframework` as a
`NativeReference`. The `.xcframework` folder structure (with its `Info.plist`) is checked in, but
the actual static libraries inside it (`ios-arm64/libortext_stub.a`,
`ios-arm64-simulator/libortext_stub.a`) are build output and aren't committed — they can be
missing after a fresh clone, a clean, or if the folder was touched without regenerating them.

**Fix**

Regenerate the stub from source (`ortext_stub.c`) with the script that already ships for this:

```bash
cd src/FaceVault.App/Platforms/iOS/Native
chmod +x build-stub.sh
./build-stub.sh
```

This only touches files inside that one folder (no network access, nothing destructive outside
it) and uses `xcrun`/`clang`/`libtool`/`xcodebuild`, so it needs Xcode command-line tools on
macOS. Then rebuild:

```bash
cd src/FaceVault.App
dotnet build -f net10.0-ios27.2 -p:RuntimeIdentifier=iossimulator-arm64
# or: ./run-ios.sh
```

**How to tell this apart from a real build error:** if the failure is at the `clang++`/`ld` link
step and names a missing `.a`/`.xcframework` file, it's this. If it's a `CS####` compiler error or
an XAML parse error earlier in the log, it's an actual code problem — this fix won't help.

---

## (add the next issue here)

## Android build fails with "Type com.google.android.datatransport.BuildConfig is defined multiple times" (JAVA0000, R8/D8)
Two copies of Google's `transport-api` Java library ended up in the build (one inside
`Xamarin.Google.Android.DataTransport.TransportApi.dll`, one as a loose `transport-api.aar`). Both Google ML Kit (face
detection) and Play Billing (the purchase) depend on this library, at different versions.
It is a build-state problem on that machine, not a Windows problem: it showed up on a Windows PC that was building the
Android target. A clean build on the Mac with the same project file succeeds.

Fix, in order, from `src/FaceVault.App`:
1. `git pull`, so the project file and package versions match the repo.
2. Delete the `bin` and `obj` folders in `src/FaceVault.App` and `src/FaceVault.Core`.
3. `dotnet nuget locals all --clear`, then `dotnet restore --force`.
4. Run `.\run-android.ps1` again.

If it still fails, reset the MAUI workload as described in [maui-workload.md](maui-workload.md) (old or mismatched workloads are a
common cause of this kind of error), then run the steps above again. If it still fails, run `dotnet build -f net10.0-android36.0 -v n > build.log` and look for every place `transport-api` or
`TransportApi` is mentioned; the second source of the library is the one to remove or pin.


## Play Console says the app "isn't 16 KB compatible"
From November 2025, Google Play requires apps targeting Android 15+ to work on devices with 16 KB memory pages. Every native
library (`.so`) in the app must have 16 KB ELF alignment. Cause here: the old ML Kit face-detection package
(`Xamarin.Google.MLKit.FaceDetection` 116.0.0) ships `libface_detector_v2_jni.so` with 4 KB alignment.

Fixed by using `Xamarin.Google.MLKit.FaceDetection` **116.1.7.10** (ML Kit face-detection 16.1.7), whose library is 16 KB aligned.
Two traps, both in `FaceVault.App.csproj`:
- The old line asked for version `16.1.7.5`, which does not exist (the binding versions start with `116.`), so NuGet quietly
  picked the lowest version it could find, the old 116.0.0. Use the full `116.x` number.
- The newer package pulls newer AndroidX libraries, so the `-Ktx` companions are pinned to match; otherwise the Java merge fails with
  "Type androidx.fragment.app.FragmentKt is defined multiple times".

To check a build yourself, run `python3 Resources/Release/check_16kb.py <file.aab or .apk>` (needs no Android tools).
