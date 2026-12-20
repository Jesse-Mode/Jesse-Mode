# The payment site and its server

`pages/` is the site (prices and checkout). `core.js` is the server, served at `/api/*` by `netlify/functions/api.mjs`. Addresses and ids come from `services.json` through `links.json`, which `tools/links.js` writes.

## Secrets (Netlify environment variables)

| Name | From | Set by |
|---|---|---|
| `LICENCE_KEY` | `keys/pro-private.jwk.json` | `node set-secrets.js` |
| `APP_SECRET` | `keys/pro-app-secret.txt` | `node set-secrets.js` |
| `FIREBASE_SERVICE_ACCOUNT` | `keys/firebase-service-account.json` | `node set-secrets.js` |
| `MS_CLIENT_SECRET` | `none` unless Store refunds are used | `node set-secrets.js` |
| `PADDLE_API_KEY`, `PADDLE_WEBHOOK_SECRET` | Paddle | by hand |
| `RESEND_API_KEY` | Resend | by hand |
| `REPLICATE_API_TOKEN` | Replicate | by hand |

Paddle sends its news to `/api/paddle`: every `subscription.*` and `adjustment.*`, and `transaction.completed`.

The Paddle account is shared with other products. Every payment made here carries `custom_data.app = "jessemode"`, and news, money and discount codes of other products are left alone.

Tests: `npm test`. Nothing leaves the computer and no key is read.
