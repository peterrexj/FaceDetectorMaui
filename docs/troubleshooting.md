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
