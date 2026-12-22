# Jesse Mode on the Microsoft Store

## Steps (your part)

1. **Create a developer account (free for individuals):** https://storedeveloper.microsoft.com → "Get started" as an *Individual*. Sign in with your Microsoft account and verify your identity (ID + selfie). Approval usually takes a few hours to a few days.
2. **Make a new product:** in Partner Center → Apps and games → **New product → MSIX or PWA app**, and reserve the name **Jesse Mode**. If another product of yours holds that name already, delete it there first (Product management → Manage app names).
3. **Get the identity:** in the product → **Product management → Product identity**, copy three values:
   - `Package/Identity/Name`
   - `Package/Identity/Publisher` (looks like `CN=ABCD1234-....`)
   - `Package/Properties/PublisherDisplayName`

   Write them in `services.json` under `microsoftStore` (name, publisher, publisherName), then run `build.ps1` and `store.ps1`.
4. **Start the submission** and fill in the sections below, then upload `dist\JesseMode.msix` under **Packages**.
5. **Restricted capability:** the app needs `runFullTrust`, like any classic Windows program. In **Submission options → Restricted capabilities**, paste the explanation below.
6. Submit. Certification usually takes 1–3 business days.

## Pricing and availability
- Price: **Free**
- Pro is sold outside the Store through Paddle (allowed for non-game apps under Store policy 10.8.2). In the age-rating questionnaire answer **Yes** to "digital purchases", and say so in the notes for certification.
- Markets: all
- Visibility: public

## Properties
- Category: **Music** (sub-category: none). The alternative is **Utilities & tools**.
- Privacy policy URL: the main site + `/privacy.html`
- Website: the main site
- Support contact: the support email of `services.json`
- Product declarations:
  - **"This app allows users to make purchases, but does not use the Microsoft Store commerce system": CHECK IT** (Pro is sold through Paddle; without it the app is refused under 10.8.2)
  - Accessibility: leave unchecked
  - Uses microphone: yes
- System requirements: Microphone (required), Windows 10 1809 or later, x64

## Age rating questionnaire (IARC)
- Category: **All other app types**
- Violence, fear, sexuality, gambling, drugs, language: **No** to all
- Users can interact or share content with other users: **Yes (the sound library)**. The app does not host chat. It only feeds your voice into apps such as Discord.
- Shares user location: **No**
- Allows purchases of digital goods: **Yes** (the optional Pro plan)
- Collects personal info: **No** to sharing with third parties. Optional Google sign-in stores settings in the user's own Drive app folder.

Expected rating: 3+ / Everyone.

## Restricted capability explanation (runFullTrust, allowElevation, unvirtualizedResources)
> Jesse Mode is a classic Win32 desktop app (WPF). It needs full trust to process microphone audio in real time through WASAPI and route it to a virtual audio device for voice changing. It also uses full trust to control the volume of other apps through the Windows audio session API, register global hotkeys that work inside games, and record the screen with Windows.Graphics.Capture. It does not install drivers or services. allowElevation is used only when the user turns on Jesse Mode's own microphone in Settings: Windows then shows a UAC prompt once to register the app's audio processing object (an APO, a DLL that ships with the app) on the user's microphone, and again to remove it when the user turns the feature off. The app never elevates on its own or at start-up, and everything else runs without administrator rights. unvirtualizedResources is used only to switch off registry write virtualization, so that the Windows notification sound the user chooses in the app is written to the real registry (HKCU), where Windows reads it. The old value is backed up and can be restored.

## Store listing

The texts to paste are in `listing-ar.txt` (Arabic) and `listing-en.txt` (English), one part for every box of the form.

**Screenshots:** PNG files of the app, at least 1366×768.
**Store logo:** Partner Center can use the package logo; if it asks for a 300×300 image, use `assets/logo.png`.
