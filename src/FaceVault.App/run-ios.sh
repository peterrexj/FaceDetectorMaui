#!/bin/zsh
# Usage: ./run-ios.sh [--device "iPhone 17 Pro"] [--logs]
# Without --device, you pick from the available iPhone/iPad simulators (numbered list; Enter = the booted one, else iPhone 17 Pro).
cd "$(dirname "$0")"
SIM=""; LOGS=0
for i in $(seq 1 $#); do
  [ "${@[$i]}" = "--device" ] && SIM="${@[$((i+1))]}"
  [ "${@[$i]}" = "--logs" ] && LOGS=1
done
APP="bin/Debug/net10.0-ios27.2/iossimulator-arm64/FaceVault.App.app"; BUNDLE="com.pj.facevault"
if [ -n "$SIM" ]; then
ID=$(xcrun simctl list devices available | awk -v name="$SIM" '
  /^-- iOS / { split($3, v, "."); cur = v[1]*1000+v[2]; next }
  index($0, name " (") { if (cur >= best) { best = cur; line = $0 } }
  END { if (line != "") { match(line, /[0-9A-F-]{36}/); print substr(line, RSTART, RLENGTH) } }')
[ -z "$ID" ] && { echo "No simulator named '$SIM'"; exit 1; }
else
  # "id|name|state|runtime" for every available iPhone/iPad simulator
  LIST=("${(@f)$(xcrun simctl list devices available | awk '
    /^-- iOS / { rt = $3; next } /^-- / { rt = ""; next }
    rt != "" && /(iPhone|iPad)/ { match($0, /[0-9A-F-]{36}/); id = substr($0, RSTART, RLENGTH)
      name = substr($0, 1, RSTART - 3); sub(/^ +/, "", name)
      st = ($0 ~ /Booted/) ? "Booted" : "Shutdown"; print id "|" name "|" st "|iOS " rt }')}")
  LIST=(${LIST:#})
  [ ${#LIST} -eq 0 ] && { echo "No iPhone/iPad simulators found"; exit 1; }
  DEF=1
  for i in {1..${#LIST}}; do [[ "${LIST[$i]}" == *"|iPhone 17 Pro|"* ]] && { DEF=$i; break; }; done
  for i in {1..${#LIST}}; do [[ "${LIST[$i]}" == *"|Booted|"* ]] && { DEF=$i; break; }; done
  if [ ${#LIST} -eq 1 ] || [ ! -t 0 ]; then
    CHOICE=$DEF
  else
    echo "Which simulator?"
    for i in {1..${#LIST}}; do
      IFS='|' read -r _id _name _st _rt <<< "${LIST[$i]}"
      printf "  %d. %s (%s)%s\n" $i "$_name" "$_rt" "$([ "$_st" = Booted ] && echo ' - running')"
    done
    printf "Choose [1-%d, Enter = %d]: " ${#LIST} $DEF
    read -r CHOICE
    [ -z "$CHOICE" ] && CHOICE=$DEF
    { [[ "$CHOICE" =~ '^[0-9]+$' ]] && [ "$CHOICE" -ge 1 ] && [ "$CHOICE" -le ${#LIST} ]; } || { echo "Invalid choice"; exit 1; }
  fi
  ID="${LIST[$CHOICE]%%|*}"
fi
xcrun simctl list devices | grep "$ID" | grep -q Booted || { xcrun simctl boot "$ID"; open -a Simulator; }
dotnet build FaceVault.App.csproj -f net10.0-ios27.2 -c Debug || exit 1
xcrun simctl install "$ID" "$APP" || exit 1
xcrun simctl terminate "$ID" "$BUNDLE" 2>/dev/null
if [ $LOGS = 1 ]; then xcrun simctl launch --console-pty "$ID" "$BUNDLE"; else xcrun simctl launch "$ID" "$BUNDLE"; fi
