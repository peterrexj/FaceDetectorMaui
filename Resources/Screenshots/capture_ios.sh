#!/bin/bash
# Semi-automatic raw captures from the iOS Simulator using the app's Debug hooks (FACEVAULT_TAB / FACEVAULT_ROUTE).
# Needs a DEBUG build already installed on the simulator (../../src/FaceVault.App/run-ios.sh) and photos already scanned
# and named (see ../Docs/CAPTURE-GUIDE.md). Screens that need an id (photo, person, deep match) cannot be reached by hook:
# the script prints a reminder and you take those by hand (Cmd+S in Simulator).
#
#   ./capture_ios.sh                          # iPhone 17 Pro Max -> Captures/ios-iphone-6.9
#   ./capture_ios.sh "iPad Pro 13-inch (M5)"  # iPad -> Captures/ios-ipad-13
set -e
cd "$(dirname "$0")"
SIM="${1:-iPhone 17 Pro Max}"
case "$SIM" in *iPad*) OUT=Captures/ios-ipad-13;; *) OUT=Captures/ios-iphone-6.9;; esac
BUNDLE=com.pj.facevault
ID=$(xcrun simctl list devices available | grep -F "$SIM (" | head -1 | grep -oE '[0-9A-F-]{36}')
[ -z "$ID" ] && { echo "No simulator named '$SIM'"; exit 1; }
xcrun simctl list devices | grep "$ID" | grep -q Booted || { xcrun simctl boot "$ID"; open -a Simulator; sleep 8; }
mkdir -p "$OUT"
shot() {   # <file stem> <tab> [route]
  xcrun simctl terminate "$ID" "$BUNDLE" 2>/dev/null || true
  SIMCTL_CHILD_FACEVAULT_TAB="$2" SIMCTL_CHILD_FACEVAULT_ROUTE="$3" xcrun simctl launch "$ID" "$BUNDLE" >/dev/null
  sleep 7
  xcrun simctl io "$ID" screenshot "$OUT/iOS-default-$1.png" >/dev/null 2>&1
  echo "  captured iOS-default-$1.png"
}
shot 01-photos   Photos
shot 02-people   People
shot 03-scan     Scan
shot 05-naming   People naming
shot 08-quick-confirm People quickconfirm
shot 10-settings Settings
echo
echo "Still to take by hand (they need a specific photo/person; Cmd+S in Simulator, save into $OUT):"
echo "  04-photo-tag  06-person  07-deep-match      (names: see ../Docs/CAPTURE-GUIDE.md)"
