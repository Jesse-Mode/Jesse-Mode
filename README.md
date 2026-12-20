# Jesse Mode

A Windows app: live voice changer, reaction soundboard, per-app mixer, microphone cleaner and screen recorder. With it: the main site, the payment site and its server, and one private control site.

| Folder | What is in it |
|---|---|
| `src` | the program and its installer (C#, WPF, .NET Framework) |
| `apo` | the audio effect that carries the changed voice to the user's microphone (C++) |
| `assets` | logo, pictures, sounds and the translation files |
| `sites/home` | the main site, the look and the legal pages shared by the other two |
| `sites/pay` | the prices page, the checkout page and the server (one Netlify function) |
| `sites/control` | the private site: customers, prices, codes, reports, announcement, sound library |
| `firebase` | the database rules |
| `store` | Microsoft Store texts and pictures |
| `tools` | `links.js`, `make-keys.js`, `publish.js` and the picture makers |
| `keys` | secrets. Never uploaded: see `keys/README.md` |
| `services.json` | every public address and id, in one place |

## Commands

```
powershell -ExecutionPolicy Bypass -File build.ps1   # build\JesseMode.exe, build\Tests.exe, dist\JesseMode-Setup.exe (+ .sig)
build\Tests.exe                                      # the program's tests (about a minute)
cd sites\pay && npm ci && npm test                   # the server's tests, with everything outside it faked
node tools\links.js                                  # what is still missing in services.json
node tools\publish.js home | pay | control           # checks, then publishes a site
```

Linking the services step by step (Arabic): [دليل-الربط.md](دليل-الربط.md)
