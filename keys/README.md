# keys

Secrets. Git ignores everything here except this file and the two public keys. Keep a copy somewhere safe outside this computer.

| File | What it is | If it is lost |
|---|---|---|
| `update-private.xml` | signs every installer | installed copies accept no update any more |
| `pro-private.jwk.json` | signs Pro licences (on the server as `LICENCE_KEY`) | Pro stops until everybody has a new version |
| `pro-app-secret.txt` | signs the sessions of the server (`APP_SECRET`) | everybody signs in again |
| `google.json` | the "Desktop app" client of Google | download it again |
| `firebase-service-account.json` | the server's access to the database | make a new one |
| `update-public.xml`, `pro-public.xml` | the public halves, built into the program | made from the private ones |

`node tools/make-keys.js` makes only the first three that are missing, with their public halves. It never replaces one.
