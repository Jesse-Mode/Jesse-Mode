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

## Store listing (Arabic — ar)

**Product name:** Jesse Mode

**Description:**
Jesse Mode برنامج يجمع ما يحتاجه اللاعب وصانع المحتوى في مكان واحد:

• مغيّر صوت مباشر: روبوت، وحش، شبح، سنجاب وعشرات غيرها، وعدّل أي صوت بالأشرطة واحفظه باسمك. يعمل في Discord والألعاب.
• رياكشنات بضغطة: مكتبة أصوات جاهزة، وأضف ملفاتك بالسحب. يسمعها أصحابك وتسمعها أنت، ولكل صوت اختصار.
• مكسر لكل برنامج: قنوات Game وChat وMedia وAux، واسحب أي برنامج إلى قناته وتحكم بمستواه وسماعته وChatMix.
• مايك نقي: إلغاء ضوضاء بالذكاء الاصطناعي، وأنماط جاهزة للوضوح (متوازن، بث إذاعي، وضوح، صوت عميق، أقل خنّة)، ومعادل وبوابة وضاغط، وقياس حي لنقاء صوتك قبل التنقية وبعدها.
• المقتطفات والتسجيل: سجّل الشاشة، واحفظ آخر دقيقتين من اللعب بضغطة، وصوّر الشاشة.
• اختصارات تعمل حتى داخل الألعاب والبرنامج مصغّر.

بلا إعلانات.

المجاني وحدوده
البرنامج مجاني بلا حد زمني. حدود النسخة المجانية:
• تسجيل الشاشة والمقتطفات حتى 720p و60 إطارًا في الثانية.
• 4 رياكشنات في العجلة.
• 5 رياكشنات من المكتبة (ملفاتك الخاصة بلا حد).
• «صوت واحد» (تحرير الأصوات ودمجها) مجاني مع حفظ المشروع. تنزيل الصوت وتحويل الفيديو إلى صوت وفصل الكلام عن الموسيقى (10 مرات كل 30 يومًا، حتى 5 دقائق لكل صوت) تحتاج Pro.
• «آخر كلمة»، و«مقطع للنشر»، وتعديل الفيديو: غير متاحة إلا مع Pro.

باقة Pro (شراء اختياري)
Pro يزيل الحدود السابقة كلها. ‎$3.25 شهريًا، أو ‎$9.25 سنويًا، أو ‎$19.25 مرة واحدة مدى الحياة. قد يختلف السعر حسب بلدك ويظهر قبل الدفع. الشراء يتم خارج متجر Microsoft عبر Paddle ويحتاج إلى حساب Google. الاشتراك الشهري والسنوي يتجددان تلقائيًا حتى تلغيهما من الإعدادات، ويمكنك استرداد المبلغ كاملًا خلال 7 أيام من الدفع.

لا توجد تجربة مجانية لـ Pro
لا توجد فترة تجريبية محدودة بوقت: يبدأ الدفع عند الشراء، والنسخة المجانية لا تنتهي. إذا ألغيت Pro أو انتهى، يرجع البرنامج إلى الحدود المجانية المذكورة أعلاه، وتبقى تسجيلاتك وأصواتك المحفوظة على جهازك.

**What's new in this version:** الإصدار الأول.

**Features (one per line, max 20):**
مغيّر صوت مباشر للألعاب وDiscord
رياكشنات وساوند بورد باختصارات
عجلة رياكشنات فوق اللعبة
تعديل المقاطع وتجهيزها لتيك توك وريلز
علامة تصويب قابلة للتعديل
مكسر يتحكم بصوت كل برنامج
إلغاء ضوضاء المايك بالذكاء الاصطناعي
تسجيل الشاشة وحفظ آخر دقيقتين
وضع داكن وفاتح، و16 لغة للواجهة

**Keywords:** مغير صوت, voice changer, soundboard, ساوند بورد, mixer, إلغاء الضوضاء, تسجيل الشاشة

## Store listing (English — en-us)

**Description:**
Jesse Mode puts everything a gamer or streamer needs for sound in one app:

• Live voice changer: robot, monster, ghost, chipmunk and dozens more. Tune any voice with sliders and save it under your own name. It works in Discord and games.
• One-click reactions: a ready-made sound library, plus drag in your own files. Your friends hear them and so do you, and every sound can have a hotkey.
• Per-app mixer: Game, Chat, Media and Aux channels. Drag any app to its channel and set its volume, output device and ChatMix.
• Crystal-clear mic: AI noise cancellation, ready-made clarity presets (Balanced, Broadcast, Clarity, Deep Voice, Less Nasal), EQ, gate and compressor, with a live measurement of how clear your voice is before and after cleaning.
• Moments and recording: record the screen, save the last two minutes of play with one key, and take screenshots.
• Hotkeys that work inside games and while the app is minimized.

No ads.

FREE VERSION AND ITS LIMITS
Jesse Mode is free to use with no time limit. The free version is limited to:
• Screen recording and Moments up to 720p and 60 FPS.
• 4 reactions on the wheel.
• 5 reactions from the library (your own files are unlimited).
• One Sound (edit and merge sounds) is free, and projects are saved. Downloading the sound, turning video into audio, and splitting voice from music (10 times every 30 days, up to 5 minutes each) need Pro.
• Last word, publishing clips and video editing are not available without Pro.

JESSE MODE PRO (OPTIONAL PURCHASE)
Pro removes all the limits above. $3.25 per month, $9.25 per year, or $19.25 once for lifetime. The price may differ by country and is shown before you pay. Pro is bought outside the Microsoft Store, through Paddle, and needs a Google account. Monthly and yearly plans renew automatically until you cancel in Settings. You can get a full refund within 7 days of paying.

NO FREE TRIAL
There is no time-limited trial of Pro: you are charged when you buy it, and the free version never expires. If you cancel Pro or it ends, the app returns to the free limits listed above. Your saved recordings and sounds stay on your computer.

**What's new in this version:** First version.

**Features:**
Live voice changer for games and Discord
Reaction soundboard with hotkeys
Reactions wheel over your game
Trim clips and make them ready for TikTok and Reels
Adjustable crosshair
Per-app volume mixer with ChatMix
AI microphone noise cancellation
Screen recording and instant replay
Light and dark mode, 16 interface languages

**Keywords:** voice changer, soundboard, mixer, noise cancellation, screen recorder

**Screenshots:** upload the PNG files in `store/screens/` (at least 1366×768).
**Store logo:** Partner Center can use the package logo; if it asks for a 300×300 image, use `assets/logo.png`.
