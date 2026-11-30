#!/bin/bash
# Builds a release IPA (macOS only). Signing identity/profile are set in FaceVault.App.csproj (iOS Release)
# or passed via env: IOS_CODESIGN_KEY, IOS_PROVISION. Upload the IPA with Transporter / `xcrun altool`.
set -e
cd "$(dirname "$0")"
PROJECT="FaceVault.App.csproj"
IOS_TF=$(grep -oE 'net[0-9]+\.[0-9]+-ios[0-9.]+' "$PROJECT" | head -1)
[ -z "$IOS_TF" ] && { echo "ERROR: no iOS TargetFramework in $PROJECT" >&2; exit 1; }
echo "==> Target framework: $IOS_TF"
[[ "$(uname)" != "Darwin" ]] && { echo "ERROR: iOS publishing requires macOS." >&2; exit 1; }
xcode-select -p &>/dev/null || { echo "ERROR: run xcode-select --install" >&2; exit 1; }
EXTRA=()
[ -n "$IOS_CODESIGN_KEY" ] && EXTRA+=("-p:CodesignKey=$IOS_CODESIGN_KEY")
[ -n "$IOS_PROVISION" ] && EXTRA+=("-p:CodesignProvision=$IOS_PROVISION")
echo "==> Publishing release IPA..."
dotnet publish "$PROJECT" -f "$IOS_TF" -c Release "${EXTRA[@]}"
IPA=$(find "bin/Release/$IOS_TF" -name "*.ipa" 2>/dev/null | head -1)
[ -z "$IPA" ] && { echo "ERROR: IPA not found" >&2; exit 1; }
echo; echo "==> Done. Upload this file to App Store Connect:"; echo "    $IPA"
