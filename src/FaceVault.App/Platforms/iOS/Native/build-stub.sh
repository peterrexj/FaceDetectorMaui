#!/bin/zsh
# Rebuilds ortext_stub.xcframework (device + simulator). Only needed if the stub changes.
set -e
cd "$(dirname "$0")"
rm -rf build ortext_stub.xcframework; mkdir -p build/dev build/sim
xcrun --sdk iphoneos clang -c -arch arm64 -target arm64-apple-ios15.0 ortext_stub.c -o build/dev/s.o
xcrun --sdk iphonesimulator clang -c -arch arm64 -target arm64-apple-ios15.0-simulator ortext_stub.c -o build/sim/s.o
xcrun libtool -static -o build/dev/libortext_stub.a build/dev/s.o
xcrun libtool -static -o build/sim/libortext_stub.a build/sim/s.o
xcodebuild -create-xcframework -library build/dev/libortext_stub.a -library build/sim/libortext_stub.a -output ortext_stub.xcframework
rm -rf build
