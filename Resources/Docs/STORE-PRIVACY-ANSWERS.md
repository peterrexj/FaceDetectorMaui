# Answers for the store privacy forms

Written from what the code does today (no network code of its own, no analytics, no accounts, `allowBackup=false`).
Note: the built Android app lists the INTERNET permission because the Google Play Billing library adds it (the app's own
manifest does not). It is used only by the store purchase. On the Play Data safety form answer "no data collected or shared";
purchases are handled by Google Play. Re-verify each answer against the build you are submitting; if the app changes, the answers change.

## Apple App Store Connect

**App Privacy ▸ Data types:** choose **"Data Not Collected"**.
Apple's definition of "collect" is data transmitted off the device. Photos and face prints stay on the device, so nothing is
collected. If you ever add a crash reporter, analytics or a server, this answer is wrong.

Other fields:

| Field | Answer |
|---|---|
| Privacy policy URL | the hosted `PRIVACY-POLICY.md` |
| Tracking | No (`NSPrivacyTracking` is false in the privacy manifest) |
| Export compliance | `ITSAppUsesNonExemptEncryption = false` is set in Info.plist (the app uses no custom encryption) |
| Age rating | answer the questionnaire honestly: no objectionable content. Photos of people the user owns are not user-generated content shared with others. Expect 4+ |
| Category | Photo & Video (primary); Utilities (secondary) |
| Copyright | the year and your name |

**Photo permission text** (already in Info.plist): "FaceVault reads your photos on this device to find and group the people in
them. Photos and face data never leave your phone." It must keep matching what the app does.

**App Review notes** (paste into App Store Connect ▸ App Review Information; no sign-in is needed):

> FaceVault finds and groups the faces in the user's own photo library, entirely on the device (no network, no account).
> To test: allow photo access when asked, open the Scan tab and tap Scan (a library with a few photos of people works best),
> then open People to see the groups and tap one to name it. All processing is on device; nothing is transmitted.
> Settings ▸ Delete all face data removes everything the app stores.

Apple pays attention to apps that handle faces. Say plainly in the notes that it is on-device and not used to identify
strangers; the screenshots and description do the same.

## Google Play Console

**App content ▸ Data safety:**

| Question | Answer |
|---|---|
| Does your app collect or share any of the required user data types? | **No** |
| Is all of the user data collected by your app encrypted in transit? | not applicable (nothing collected) |
| Do you provide a way for users to request that their data be deleted? | not applicable; the in-app "Delete all face data" and uninstalling remove everything |

Google defines "collect" as transmitted off the device, as Apple does. The ML Kit face detection used on Android runs on
device; confirm in Google's ML Kit documentation that the **bundled** (not the Play-services download) model is the one in
use, or that the download does not send your content, and review the Data safety guidance for SDKs. `Xamarin.Google.MLKit.FaceDetection`
is the package in the csproj.

**App content ▸ Photo and video permissions (important).** The manifest requests `READ_MEDIA_IMAGES` and
`READ_MEDIA_VISUAL_USER_SELECTED`. Google restricts broad photo access to apps whose **core functionality** needs it, and you
fill in a declaration form. Suggested justification (edit to match reality):

> FaceVault's core function is to scan the user's whole photo library on the device to find and group the people in it. A
> system photo picker cannot work for this because the user would have to pick thousands of photos one batch at a time, and the app
> needs to see new photos as they are added. All processing happens on the device; no photo or face data leaves it.
> The app also works when the user grants only selected photos (READ_MEDIA_VISUAL_USER_SELECTED).

Have a short **demo video** ready for the form (screen-record the permission prompt and a scan). Reviewers may reject a
declaration without one. If Google refuses broad access, the fallback is the system photo picker only (the app already has
a "choose a photo" path), which is a much smaller product.

| Other Play forms | Answer |
|---|---|
| Target audience | 18+ (or 13+); not designed for children |
| Ads | No |
| Content rating | questionnaire; no objectionable content |
| App category | Photography (or Tools) |
| Government app / financial / health | No |
| News app | No |
| Privacy policy | the hosted URL |

## If you add anything later

Crash reporting (e.g. Sentry in the Loan app), analytics, ads, sign-in, cloud backup or sync each change the answers above, the
privacy manifest (`PrivacyInfo.xcprivacy`), the Android manifest, the policy text and the store descriptions. Do them together.
