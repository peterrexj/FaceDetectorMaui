# Signing and credentials

Nothing secret lives in this repository. **Android reuses the Loan Calculator app's keystore** (`catholicsaints.keystore`,
alias `keyalias.alias`); the file stays in the Loan repo and is never copied here. The Apple identity is separate:
create FaceVault's own, and back everything up somewhere that is not this repo.

## Android

Use **Play App Signing** (enabled by default for new apps). You sign uploads with an *upload key*; Google holds the real app
signing key, so a lost upload key can be reset by support, while a lost app signing key without Play App Signing means the
app can never be updated.

**Using the Loan keystore (current setup).** The keystore file stays where it is. This repo only needs to know its path and alias:

1. In `src/FaceVault.App`, copy `signing.local.ps1.example` to `signing.local.ps1` (git-ignored) and set the keystore path
   for that machine. Mac: `/Users/josephpe/Dev/Git/peterrexj/new/LoanCalculatorMaui/Resources/catholicsaints.keystore`.
   Windows: wherever the Loan repo lives, for example `D:\Pro\LoanCalculatorMaui\Resources\catholicsaints.keystore`.
   The alias is `keyalias.alias`.
2. Run `./publish-android-facevault.ps1` (PowerShell, works on Mac with `pwsh` too). It asks for the keystore password and
   the key password (Enter if they are the same). Nothing is written to disk or to the command line. The signed bundle is
   `bin/Release/net10.0-android36.0/publish/com.pj.facevault-Signed.aab`.
3. To skip the prompts, set `FACEVAULT_KEYSTORE_PASS` (and `FACEVAULT_KEY_PASS`) in your shell instead.

`FaceVault.App.csproj` reads `FACEVAULT_KEYSTORE`, `FACEVAULT_KEY_ALIAS`, `FACEVAULT_KEYSTORE_PASS` and `FACEVAULT_KEY_PASS`
(only for Release builds) and passes the passwords as `env:` references.

**Things to know about sharing one key between two apps**
- Google Play allows the same upload key for several apps. With Play App Signing, Google keeps each app's real signing key,
  and this key is only the one that proves an upload comes from you.
- The downside is shared fate: if the keystore or its password leaks, both apps are affected, and resetting an upload key
  is done per app through Play support.
- The Loan repo's project file has this keystore's passwords written in plain text. Treat that as exposed if the Loan repo
  is ever shared or public, and change the passwords (and, if needed, reset the upload key in Play Console) before relying on it.
- Back up the keystore and both passwords in two places outside git.

**Making a separate key for FaceVault later** (optional, cleaner): `keytool -genkeypair -v -keystore ~/keys/facevault-upload.keystore -alias facevault-upload -keyalg RSA -keysize 4096 -validity 10000`,
then point `signing.local.ps1` at it.

## iOS

You need, in your Apple Developer account (paid programme):

1. An **App ID / bundle identifier** `com.pj.facevault` (matches `ApplicationId`).
2. An **Apple Distribution certificate** in your login keychain (Xcode > Settings > Accounts > Manage Certificates).
3. An **App Store provisioning profile** for that App ID.
4. An app record in **App Store Connect** (My Apps > +) with the same bundle id.

Tell the publish script which identity to use, without writing it in a file that is committed:

```bash
export IOS_CODESIGN_KEY="Apple Distribution: Your Name (TEAMID)"
export IOS_PROVISION="FaceVault AppStore"          # the profile name
./src/FaceVault.App/publish-ios-facevault.sh
```

For uploading, use an **App Store Connect API key** (not your Apple ID password): see `Release/upload-ios.sh`. The `.p8`
file is shown once; store it in `~/.appstoreconnect/private_keys/`. (The old Loan scripts pass an Apple ID app-specific
password on the command line; do not copy that pattern.) Transporter (Mac App Store) is a fine no-script alternative.

## Windows

The unpackaged zip needs no certificate; SmartScreen may warn on first run. To remove the warning, or to publish in the
Microsoft Store (needs an MSIX package), you need a code-signing certificate or a Store submission. The Loan repo's
`Build/package-uwp-app.ps1` is the starting point for MSIX, but it has not been adapted or tested here.

## Rules

- `preflight.sh` fails if a keystore, `.p12`, `.p8`, `.mobileprovision` or `.pem` is tracked by git.
- If a secret is ever committed, rotate it (new key/password) before anything else; rewriting history does not undo exposure.
- Keep a record (password manager) of: keystore path, alias, both passwords, Apple team id, API key id and issuer id.
