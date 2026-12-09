# Email to InsightFace: commercial licence request

**Send to:** `recognition-oss-pack@insightface.ai` (the address their README gives for licensing the open-sourced recognition models such as the `buffalo` packs)
**Cc:** `contact@insightface.ai`
**Why this wording:** it states the use, gives defaults for every term they usually ask about, and asks for everything in one numbered reply, so one answer should close the loop. Fill the [brackets] and send.

---

**Subject:** Commercial licence request: buffalo_sc (w600k_mbf + det_500m) for an offline mobile app, quote and terms please

Hello InsightFace team,

I'm [your full name], [sole trader / company name and country]. I'm preparing to publish a paid mobile app and would like to license your pretrained models for commercial use. Everything below is meant to let you quote and reply once, so please answer the numbered questions at the end.

**What I want to license**

- `w600k_mbf` face recognition model (MobileFaceNet, trained on WebFace600K), from the `buffalo_sc` pack
- `det_500m` SCRFD face detector from the same pack (used only on Windows)
- If a newer or better model is licensable on the same terms, I'm open to it. Please say what you recommend.

**How it would be used**

- App name: FaceVault ([store name if different]). It finds faces in the user's own photo library, groups the same person together, and lets the user name them.
- Platforms: iOS (App Store), Android (Google Play), and later Windows desktop.
- **All processing is on the device.** The models run through ONNX Runtime inside the app; no photos, faces or embeddings are ever uploaded and the app has no server.
- The model files are bundled inside the app package that users download. They are not downloaded separately or exposed through an API.
- I may convert or quantise the models (for example to a smaller ONNX or int8 version) to reduce app size. I will not modify the weights otherwise.
- Business model: free download with a one-time in-app purchase to unlock the full version. No ads, no subscription, no data sale.
- Release: planned within [3 / 6] months. Expected installs in year one: [e.g. under 10,000]. Worldwide distribution.

**What I need from the licence**

- Commercial use in the app above, perpetual, covering the current and future versions of this app and its updates
- The right to redistribute the model files inside the app package to end users
- The right to convert or quantise the model format
- Worldwide territory, iOS, Android and Windows
- Written confirmation that this covers the model weights **and** the training data used to produce them (WebFace600K), or a clear statement of what is not covered
- A written agreement or licence text I can keep for app-store and legal review

**Please reply with these answers (a short numbered list is perfect):**

1. Can you license `w600k_mbf` and `det_500m` for this use? If not, which of your models can be licensed for it?
2. The price, and what it covers: one-off, annual, per app, per install, or revenue share? Please state the currency and whether tax is included.
3. If it is per install or revenue share, how is it measured and reported, and is there a minimum or cap?
4. Is the licence perpetual for versions released during the paid term? What happens when a term ends: can already-shipped versions stay in use?
5. Does it include model updates or newer models, and does it cover my other apps (I may release a second app that uses the same face matching)?
6. Do you warrant that you have the rights to the training data and the weights, and does the agreement include any indemnity if a third party objects?
7. Is attribution required (for example an in-app credits screen), and what exact wording?
8. Are there restrictions on the use case (for example on identifying people or on law-enforcement use)? Mine only matches faces within one user's own photos. Please list any restrictions in the agreement.
9. May I convert or quantise the models, and may I keep a copy for testing, benchmarking and compliance records?
10. How do I pay and sign: invoice, online checkout, or a signed agreement? Please send the agreement or terms.
11. Anything else you would normally ask me, so I can include it in my reply to you straight away?

If you would rather offer a different product (for example your InspireFace SDK), please tell me what it costs, how it differs, and whether it also runs fully offline on iOS and Android.

For reference, your repository README says the code is MIT, the pretrained models and training data are for non-commercial research only, and to contact this address for licensing of the open-sourced recognition models.

Thank you. A reply with the answers above is all I need to decide.

Kind regards,
[Full name]
[Company / trading name, if any]
[Country]
[Email]  ·  [Phone, optional]
