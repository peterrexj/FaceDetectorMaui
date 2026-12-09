# Signing and credentials

Nothing secret lives in this repository, and nothing from the Loan app is reused (its keystore, certificate and Apple
identity belong to that app). Create FaceVault's own, and back them up somewhere that is not this repo.

## Android

Use **Play App Signing** (enabled by default for new apps). You sign uploads with an *upload key*; Google holds the real app
signing key, so a lost upload key can be reset by support, while a lost app signing key without Play App Signing means the
app can never be updated.

Create the upload keystore once (it asks for passwords; use a password manager):

```bash
keytool -genkeypair -v -keystore ~/keys/facevault-upload.keystore -alias facevault-upload \
        -keyalg RSA -keysize 4096 -validity 10000
```

Back up the file and both passwords in two places. Then on the machine that publishes:

```bash
export FACEVAULT_KEYSTORE=~/keys/facevault-upload.keystore
export FACEVAULT_KEY_ALIAS=facevault-upload
export FACEVAULT_KEYSTORE_PASS='...'      # FACEVAULT_KEY_PASS defaults to the same value
```

`FaceVault.App.csproj` reads these (only for Release builds), and `src/FaceVault.App/publish-android-facevault.ps1` checks
they are set. Passwords are passed as `env:` references, so they never appear on a command line or in a log.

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
