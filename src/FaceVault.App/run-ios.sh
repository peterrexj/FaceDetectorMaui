#!/bin/zsh
# Usage: ./run-ios.sh [--device "iPhone 17 Pro"] [--logs]
cd "$(dirname "$0")"
SIM="iPhone 17 Pro"; LOGS=0
for i in $(seq 1 $#); do
  [ "${@[$i]}" = "--device" ] && SIM="${@[$((i+1))]}"
  [ "${@[$i]}" = "--logs" ] && LOGS=1
done
APP="bin/Debug/net10.0-ios26.5/iossimulator-arm64/FaceVault.App.app"; BUNDLE="com.pj.facevault"
ID=$(xcrun simctl list devices available | awk -v name="$SIM" '
  /^-- iOS / { split($3, v, "."); cur = v[1]*1000+v[2]; next }
  index($0, name " (") { if (cur >= best) { best = cur; line = $0 } }
  END { if (line != "") { match(line, /[0-9A-F-]{36}/); print substr(line, RSTART, RLENGTH) } }')
[ -z "$ID" ] && { echo "No simulator named '$SIM'"; exit 1; }
xcrun simctl list devices | grep "$ID" | grep -q Booted || { xcrun simctl boot "$ID"; open -a Simulator; }
dotnet build FaceVault.App.csproj -f net10.0-ios26.5 -c Debug || exit 1
xcrun simctl install "$ID" "$APP" || exit 1
xcrun simctl terminate "$ID" "$BUNDLE" 2>/dev/null
if [ $LOGS = 1 ]; then xcrun simctl launch --console-pty "$ID" "$BUNDLE"; else xcrun simctl launch "$ID" "$BUNDLE"; fi
