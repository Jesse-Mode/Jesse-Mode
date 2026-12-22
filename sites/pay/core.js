// Jesse Mode Pro server. It runs as one Netlify function (netlify/functions/api.mjs) at /api/*,
// and keeps its data in the project's Firestore, through a service account.
//
// What it guards, so nobody can change it from the program:
//  - who signed in: only a sign-in made for Jesse Mode itself counts, not one made for another program
//  - who is Pro: only Paddle (its signed webhooks, or its own answer when the server asks) and the Microsoft Store change it, never the program
//  - the Paddle account is shared: what belongs to another product of the same seller never touches Jesse Mode
//  - the licence the program gets is signed with a private key that only this server has, and names one device
//  - cancelling with a refund: only within 7 days of paying (or of starting the trial)
//  - a trial whose first payment fails is cancelled at once
//
// Routes (POST, JSON):  /auth  /status  /plans  /checkout  /cancel  /redeem  /store/ticket  /store/link
//                       /split/start  /split/status  /split/file (One Sound: voice and music apart, Pro only)
//                       /caption/start /caption/status (Clip to post: the words said in a clip, written with their times, Pro only)
//                       /library/send (a sound sent to the community library for review)  /report (a problem report)
//                       /prices (public: what the plans cost now)
//                       /paddle (Paddle webhooks)   /admin/* (the control site, sites/control)
'use strict';
const { initializeApp, cert } = require('firebase-admin/app');
const { getFirestore, FieldValue } = require('firebase-admin/firestore');
const { getAuth } = require('firebase-admin/auth');
const crypto = require('crypto');
const cfg = require('./config');

// The secrets are Netlify environment variables (Site configuration > Environment variables), see README.md
function defineSecret(name) {
  return { value() { const v = String(process.env[name] || '').trim(); if (!v) { console.error('missing secret', name); throw new Fail('server', 500); } return v; } };
}
const FIREBASE_SERVICE_ACCOUNT = defineSecret('FIREBASE_SERVICE_ACCOUNT'); // the JSON file from Firebase > Project settings > Service accounts
// the key and the webhook secret of the Paddle in paddle.env (services.json): change them together
const PADDLE_API_KEY = defineSecret('PADDLE_API_KEY');
const PADDLE_WEBHOOK_SECRET = defineSecret('PADDLE_WEBHOOK_SECRET');
const LICENCE_KEY = defineSecret('LICENCE_KEY');   // keys/pro-private.jwk.json (made by tools/make-keys.js)
const APP_SECRET = defineSecret('APP_SECRET');     // keys/pro-app-secret.txt: signs sessions and makes User IDs
const MS_CLIENT_SECRET = defineSecret('MS_CLIENT_SECRET'); // Microsoft Store refunds; set it to "none" if unused
const REPLICATE_API_TOKEN = defineSecret('REPLICATE_API_TOKEN'); // replicate.com > Account > API tokens: splits voice from music (One Sound)

// Firestore opens on the first request (the service account is read then, not when the file loads)
let dbInstance = null;
function firebase() {
  if (!dbInstance) { initializeApp({ credential: cert(JSON.parse(FIREBASE_SERVICE_ACCOUNT.value())) }); dbInstance = getFirestore(cfg.database); }
  return dbInstance;
}
const db = new Proxy({}, { get(_, k) { const f = firebase(), v = f[k]; return typeof v === 'function' ? v.bind(f) : v; } });

const DAY = 86400000;
const PADDLE = cfg.paddleEnv === 'production' ? 'https://api.paddle.com' : 'https://sandbox-api.paddle.com';

class Fail extends Error { constructor(code, status, more) { super(code); this.code = code; this.status = status || 400; this.more = more; } } // more: what the program shows with it

// ---------- small helpers ----------
const b64u = (b) => Buffer.from(b).toString('base64').replace(/=+$/, '').replace(/\+/g, '-').replace(/\//g, '_');
const unb64u = (s) => Buffer.from(String(s).replace(/-/g, '+').replace(/_/g, '/'), 'base64');
const hmac = (label, text) => crypto.createHmac('sha256', APP_SECRET.value()).update(label + ':' + text).digest();
const same = (a, b) => a.length === b.length && crypto.timingSafeEqual(a, b);
const ms = (iso) => (iso ? Date.parse(iso) || 0 : 0);
const validDevice = (d) => typeof d === 'string' && /^[0-9a-f]{64}$/.test(d);

// A session the program keeps after signing in (180 days; renewed while it is used)
function makeSession(uid) {
  const body = b64u(JSON.stringify({ u: uid, iat: Date.now(), exp: Date.now() + 180 * DAY }));
  return 's1.' + body + '.' + b64u(hmac('session', body));
}
function readSession(s) {
  const p = String(s || '').split('.');
  if (p.length !== 3 || p[0] !== 's1' || !same(unb64u(p[2]), hmac('session', p[1]))) throw new Fail('signin', 401);
  const x = JSON.parse(unb64u(p[1]).toString());
  if (!x.u || x.exp < Date.now()) throw new Fail('signin', 401);
  return x;
}

// The subscriber's own ID: made from the account with a secret key, so it cannot be guessed or made up.
// JM-XXXX-XXXX-XXXX, the last letter checks the others.
const ABC = '0123456789ABCDEFGHJKMNPQRSTVWXYZ';
function proIdOf(uid, n) {
  const h = hmac('proid', uid + (n ? '#' + n : '')); let v = '';
  for (let i = 0; i < 11; i++) v += ABC[h[i] & 31];
  let sum = 0; for (let i = 0; i < 11; i++) sum += ABC.indexOf(v[i]) * (i + 1);
  v += ABC[sum % 32];
  return 'JM-' + v.slice(0, 4) + '-' + v.slice(4, 8) + '-' + v.slice(8, 12);
}
async function ensureProId(uid, u) {
  if (u.proId) return u.proId;
  for (let n = 0; n < 5; n++) {
    const id = proIdOf(uid, n);
    try { await db.collection('proIds').doc(id).create({ uid }); await db.collection('users').doc(uid).set({ proId: id }, { merge: true }); return id; }
    catch (e) { const o = await db.collection('proIds').doc(id).get(); if (o.exists && o.data().uid === uid) { await db.collection('users').doc(uid).set({ proId: id }, { merge: true }); return id; } }
  }
  throw new Fail('server', 500);
}

// ---------- who is Pro ----------
function isPro(u, now) {
  if (!u) return false;
  if (u.plan === 'lifetime') return u.status === 'active';
  // Paddle charges on the end date and its news can come a little later: a renewing subscription is not cut off in between
  const wait = u.source === 'paddle' && u.status === 'active' && u.renews !== false ? DAY : 0;
  return (u.status === 'active' || u.status === 'trialing') && (u.periodEnd || 0) + wait > now;
}
function refundUntil(u) {
  // nothing was charged (a trial, or a 100% code): the same days, counted from the start, to cancel at once
  const free = u.status === 'trialing' || (u.source === 'paddle' && !(u.lastPaidAt > 0));
  const from = Math.max(u.lastPaidAt || 0, free ? (u.startedAt || 0) : 0);
  return from ? from + cfg.refundDays * DAY : 0;
}
// Known to have cost nothing (a 100% code): the app then promises no money back
const nothingPaid = (u) => u.source === 'paddle' && !(u.lastPaidAt > 0) && (u.plan === 'lifetime' || u.nothingPaid === true);
// The licence: what the program may do, signed, for one device, valid a few days without the internet
function licence(uid, u, device) {
  const now = Date.now(), pro = isPro(u, now);
  let exp = now + cfg.offlineDays * DAY;
  if (pro && u.plan !== 'lifetime') exp = Math.min(exp, (u.periodEnd || now) + 2 * DAY);
  const body = {
    v: 1, u: uid, id: u.proId || '', pro, p: pro ? u.plan : 'free', s: u.status || 'free', src: u.source || '',
    end: u.periodEnd || 0, rn: u.renews !== false, ref: pro ? refundUntil(u) : 0, tr: u.status === 'trialing' ? (u.periodEnd || 0) : 0,
    np: pro && nothingPaid(u), d: device, iat: now, exp
  };
  const data = Buffer.from(JSON.stringify(body));
  const key = crypto.createPrivateKey({ key: JSON.parse(LICENCE_KEY.value()), format: 'jwk' });
  return b64u(data) + '.' + b64u(crypto.sign('sha256', data, key));
}

// ---------- sign-in: the program proves who the user is with Google, Discord or Microsoft ----------
async function verifyIdentity(provider, token) {
  token = String(token || ''); if (!token || token.length > 8000) throw new Fail('signin', 401);
  if (provider === 'google') {
    const r = await fetch('https://oauth2.googleapis.com/tokeninfo?access_token=' + encodeURIComponent(token));
    const j = await r.json();
    if (!r.ok || !j.sub || !cfg.googleClientId || (j.aud !== cfg.googleClientId && j.azp !== cfg.googleClientId)) throw new Fail('signin', 401);
    return { uid: 'g_' + j.sub, email: j.email_verified === 'true' || j.email_verified === true ? (j.email || '') : '', provider };
  }
  if (provider === 'discord') {
    // this address also says which application the sign-in was made for
    const r = await fetch('https://discord.com/api/oauth2/@me', { headers: { Authorization: 'Bearer ' + token } });
    const j = await r.json().catch(() => ({})), u = j.user || {};
    if (!r.ok || !cfg.discordId || !j.application || j.application.id !== cfg.discordId || !/^\d{17,20}$/.test(u.id || '')) throw new Fail('signin', 401);
    return { uid: 'd_' + u.id, email: '', name: u.global_name || u.username || '', provider };
  }
  if (provider === 'microsoft') {
    const j = await microsoftToken(token);
    return { uid: 'm_' + crypto.createHash('sha256').update(j.iss + '|' + j.sub).digest('hex').slice(0, 32), email: '', name: String(j.name || '').slice(0, 100), provider };
  }
  throw new Fail('signin', 401);
}

// Microsoft's own signed statement of who signed in (the id_token): its signature, the application it was made for, who issued it and its dates
let msKeys = null, msAt = 0;
async function microsoftKey(kid) {
  for (let turn = 0; turn < 2; turn++) {
    const k = msKeys && msKeys.find((x) => x.kid === kid && x.kty === 'RSA'); if (k) return crypto.createPublicKey({ key: { kty: 'RSA', n: k.n, e: k.e }, format: 'jwk' });
    if (msKeys && Date.now() - msAt < 60000) break; // just read: an unknown key is not asked about again and again
    const r = await fetch('https://login.microsoftonline.com/common/discovery/v2.0/keys'), j = await r.json().catch(() => ({}));
    if (!r.ok || !Array.isArray(j.keys)) throw new Fail('signin_later', 503);
    msKeys = j.keys; msAt = Date.now();
  }
  throw new Fail('signin', 401);
}
async function microsoftToken(token) {
  const p = token.split('.'); let h, b; try { h = JSON.parse(unb64u(p[0]).toString()); b = JSON.parse(unb64u(p[1]).toString()); } catch (e) { throw new Fail('signin', 401); }
  if (p.length !== 3 || !h || h.alg !== 'RS256' || typeof h.kid !== 'string' || !b) throw new Fail('signin', 401);
  const key = await microsoftKey(h.kid), now = Date.now() / 1000;
  const good = crypto.verify('RSA-SHA256', Buffer.from(p[0] + '.' + p[1]), key, unb64u(p[2]));
  const from = /^[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}$/.test(b.tid || '') && b.iss === 'https://login.microsoftonline.com/' + b.tid + '/v2.0';
  if (!good || !cfg.microsoftId || String(b.aud || '').toLowerCase() !== cfg.microsoftId || !from || !b.sub || !(b.exp > now) || (b.nbf || 0) > now + 300) throw new Fail('signin', 401);
  return b;
}

// ---------- Paddle ----------
const paddleHeaders = () => ({ Authorization: 'Bearer ' + PADDLE_API_KEY.value(), 'Content-Type': 'application/json', 'Paddle-Version': '1' });
async function paddleRaw(method, url, body) {
  const r = await fetch(url, { method, headers: paddleHeaders(), body: body ? JSON.stringify(body) : undefined });
  const j = await r.json().catch(() => ({}));
  if (!r.ok) { console.error('paddle', method, url, r.status, JSON.stringify(j.error || j)); if (j.error && j.error.code === 'discount_code_conflict') throw new Fail('code_taken', 409);
    if (j.error && j.error.code === 'adjustment_pending_refund_request') throw new Fail('refund_pending', 409);
    if (j.error && j.error.code === 'transaction_checkout_url_domain_is_not_approved') throw new Fail('pay_soon', 503); // Paddle has not approved the payment page yet (Paddle > Checkout > Website approval)
    throw new Fail('payment', 502); }
  return j;
}
async function paddle(method, path, body) { return (await paddleRaw(method, PADDLE + path, body)).data; }
// A whole list, page after page (at most `pages` pages)
async function paddleList(path, pages) {
  let url = PADDLE + path, out = [];
  for (let i = 0; url && i < pages; i++) {
    const j = await paddleRaw('GET', url); out = out.concat(j.data || []);
    const pg = j.meta && j.meta.pagination; url = pg && pg.has_more ? pg.next : null;
  }
  return out;
}

// The price ids in use. services.json has the first ones; the dashboard can replace them (settings/pro in Firestore).
// A changed price is a new Paddle price: subscribers already on the old one keep paying the old amount.
let setCache = null, setAt = 0;
async function settings() {
  if (setCache && Date.now() - setAt < 60000) return setCache;
  const d = (await db.collection('settings').doc('pro').get()).data() || {};
  // prices changed from the dashboard belong to the Paddle they were made in (sandbox or live): never mix them
  const own = (d.pricesEnv || 'sandbox') === cfg.paddleEnv ? d.prices || {} : {};
  setCache = { prices: Object.assign({}, cfg.prices, own), known: d.known || {} }; setAt = Date.now(); return setCache;
}
async function planOfPrice(id) {
  if (!id) return null; const s = await settings();
  for (const [k, v] of Object.entries(s.prices)) if (v && v === id) return k.replace('Trial', '');
  for (const [k, v] of Object.entries(cfg.prices)) if (v && v === id) return k.replace('Trial', '');
  return s.known[id] || null;                                                          // a price that was replaced
}
// Is this payment or subscription ours? Only by its price: the mark on a checkout can be put there by the buyer, so it proves nothing.
// (Without this, anyone could open a checkout of another product of the shared Paddle account with our mark and get Pro for its price.)
const marked = (d) => !!(d && d.custom_data && d.custom_data.app === cfg.app);
const priceIds = (d) => ((d && d.items) || []).map((x) => (x && x.price && x.price.id) || (x && x.price_id)).filter(Boolean);
async function ours(d) { for (const id of priceIds(d)) if (await planOfPrice(id)) return true; return false; }
// every price id that is, or was, one of our plans
async function allPrices() { const s = await settings(); return new Set(Object.values(s.prices).concat(Object.values(cfg.prices), Object.keys(s.known)).filter(Boolean)); }

let priceCache = null, priceAt = 0;
async function prices() {
  if (priceCache && Date.now() - priceAt < 3600000) return priceCache;
  const ids = (await settings()).prices, out = {};
  for (const plan of ['monthly', 'yearly', 'lifetime']) {
    if (!ids[plan]) continue; // not sold yet
    const p = await paddle('GET', '/prices/' + ids[plan]);
    out[plan] = { amount: Number(p.unit_price.amount), currency: p.unit_price.currency_code, product: p.product_id };
  }
  priceCache = out; priceAt = Date.now(); return out;
}
// A discount code typed in the program: it must be active, not run out and not past its date
async function discountFor(code, price) {
  if (!code) return null;
  code = String(code).trim().toUpperCase(); if (!/^[A-Z0-9_-]{3,32}$/.test(code)) throw new Fail('bad_code', 404);
  const list = await paddle('GET', '/discounts?status=active&code=' + encodeURIComponent(code));
  const d = (list || []).find((x) => String(x.code || '').toUpperCase() === code && x.enabled_for_checkout);
  if (!d) throw new Fail('bad_code', 404);
  // a code of another product of the same seller is not ours to accept; one of ours may be for some plans only
  const to = d.restrict_to || [], known = await allPrices(), product = (Object.values(await prices())[0] || {}).product;
  if (!marked(d) && !to.some((x) => known.has(x) || x === product)) throw new Fail('bad_code', 404);
  if (to.length && !to.includes(price) && !to.includes(product)) throw new Fail('code_plan', 409);
  if ((d.expires_at && ms(d.expires_at) < Date.now()) || (d.usage_limit && d.times_used >= d.usage_limit)) throw new Fail('code_used', 410);
  return d;
}
async function trialFree(uid, device) {
  if (!(cfg.trialDays > 0)) return false;
  const [a, b] = await Promise.all([db.collection('trials').doc(uid).get(), validDevice(device) ? db.collection('trialDevices').doc(device).get() : null]);
  return !a.exists && !(b && b.exists);
}

// Stops a Paddle subscription now and, if asked, gives back the last payment in full
// Paddle approves most refunds at once and looks at the others itself; its answer comes as adjustment news (onAdjustment)
async function endPaddle(uid, u, refund, why) {
  if (refund && u.lastTxn) {
    try { await paddle('POST', '/adjustments', { action: 'refund', type: 'full', transaction_id: u.lastTxn, reason: why }); }
    catch (e) { if (!(e instanceof Fail) || e.code !== 'refund_pending') throw e; } // asked for already: pressed twice, or the first answer was lost
  }
  if (u.subId && u.plan !== 'lifetime') await stopOld(uid, u.subId);
}

// ---------- Microsoft Store (optional) ----------
async function entra(resource) {
  if (!cfg.store.tenant || MS_CLIENT_SECRET.value() === 'none') throw new Fail('store_off', 409);
  const r = await fetch('https://login.microsoftonline.com/' + cfg.store.tenant + '/oauth2/token', {
    method: 'POST', headers: { 'Content-Type': 'application/x-www-form-urlencoded' },
    body: new URLSearchParams({ grant_type: 'client_credentials', client_id: cfg.store.clientId, client_secret: MS_CLIENT_SECRET.value(), resource })
  });
  const j = await r.json(); if (!r.ok) { console.error('entra', JSON.stringify(j)); throw new Fail('store', 502); } return j.access_token;
}
async function storeRecurrences(u) {
  if (!u.storeKey) return [];
  const tok = await entra('https://onestore.microsoft.com');
  const r = await fetch('https://purchase.mp.microsoft.com/v8.0/b2b/recurrences/query', { method: 'POST', headers: { Authorization: 'Bearer ' + tok, 'Content-Type': 'application/json' }, body: JSON.stringify({ b2bKey: u.storeKey }) });
  const j = await r.json(); if (!r.ok) { console.error('store query', JSON.stringify(j)); throw new Fail('store', 502); }
  return (j.items || []).filter((x) => cfg.store.products[x.productId]);
}
// The Store subscription as the server sees it, folded into the user (only when it is not paid through Paddle)
async function withStore(uid, u) {
  if (!u.storeKey || u.source === 'paddle' && isPro(u, Date.now())) return u;
  let items; try { items = await storeRecurrences(u); } catch (e) { return u; }
  const a = items.find((x) => x.recurrenceState === 'Active');
  if (!a) { if (u.source === 'store' && u.status !== 'refunded') { u.status = 'canceled'; await db.collection('users').doc(uid).set({ status: 'canceled' }, { merge: true }); } return u; }
  const plan = cfg.store.products[a.productId], start = ms(a.startTime), end = ms(a.expirationTime);
  let paid = start; const step = plan === 'yearly' ? 12 : 1;               // the last renewal: start + whole periods
  for (let d = new Date(start); d.getTime() <= Date.now(); d.setUTCMonth(d.getUTCMonth() + step)) paid = d.getTime();
  const s = { plan, status: 'active', source: 'store', storeId: a.id, periodEnd: end, renews: a.autoRenew !== false, lastPaidAt: paid, startedAt: start };
  await db.collection('users').doc(uid).set(s, { merge: true }); return Object.assign(u, s);
}
async function endStore(u) {
  const items = await storeRecurrences(u), a = items.find((x) => x.recurrenceState === 'Active'); if (!a) return;
  const tok = await entra('https://onestore.microsoft.com');
  const r = await fetch('https://purchase.mp.microsoft.com/v8.0/b2b/recurrences/' + a.id + '/change', { method: 'POST', headers: { Authorization: 'Bearer ' + tok, 'Content-Type': 'application/json' }, body: JSON.stringify({ b2bKey: u.storeKey, changeType: 'Refund' }) });
  if (!r.ok) { console.error('store refund', r.status, await r.text()); throw new Fail('store', 502); }
}

// ---------- requests from the program ----------
const shownPrices = async () => { const p = await prices(), o = {}; for (const k of Object.keys(p)) o[k] = { amount: p[k].amount, currency: p[k].currency }; return o; };
const hits = new Map(); // a simple brake against floods, per account
const DEMUCS = 'ff5ad47d2685b27c0f820ee134c4394140804f08fa755cb20c846459faa4b337'; // ryan5453/demucs (htdemucs), set cfg.splitVersion to change it
async function splitPro(b) {
  const s = readSession(b.session); if (!validDevice(b.device)) throw new Fail('device');
  let u = await user(s.u); u = u ? await withStore(s.u, u) : u;
  if (!isPro(u, Date.now())) throw new Fail('pro', 403);
  return s.u;
}
async function splitJob(b, uid) {
  const job = String(b.job || ''); if (!/^[a-z0-9]{8,64}$/.test(job)) throw new Fail('split_job');
  const d = await db.collection('splitJobs').doc(job).get();
  if (!d.exists || d.data().uid !== uid) throw new Fail('split_job', 404);
  return job;
}
// How long an MP3 plays, counted from its frames (what its header says of itself is not trusted). 0: not an MP3.
const MP3_RATE = [0, 32, 40, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320], MP3_RATE2 = [0, 8, 16, 24, 32, 40, 48, 56, 64, 80, 96, 112, 128, 144, 160];
function mp3Seconds(b) {
  let i = 0, t = 0;
  if (b.length > 10 && b.toString('latin1', 0, 3) === 'ID3') i = 10 + ((b[6] & 127) << 21 | (b[7] & 127) << 14 | (b[8] & 127) << 7 | (b[9] & 127));
  while (i + 4 <= b.length) {
    const v = (b[i + 1] >> 3) & 3, r = b[i + 2] >> 4, s = (b[i + 2] >> 2) & 3;
    if (b[i] !== 0xff || (b[i + 1] & 0xe0) !== 0xe0 || v === 1 || ((b[i + 1] >> 1) & 3) !== 1 || !r || r === 15 || s === 3) { i++; continue; }
    const hz = [44100, 48000, 32000][s] >> (v === 3 ? 0 : v === 2 ? 1 : 2), one = v === 3;
    t += (one ? 1152 : 576) / hz; i += Math.floor((one ? 144 : 72) * (one ? MP3_RATE : MP3_RATE2)[r] * 1000 / hz) + ((b[i + 2] >> 1) & 1);
  }
  return t;
}
// Counts one sound before it is split, so two at once can't both slip under the limit; a further piece of the same sound is free.
// Gives how many are left.
async function splitCount(uid, next, sec, limit) {
  const ref = db.collection('splitUse').doc(uid), now = Date.now(), days = cfg.splitDays * DAY;
  if (next && !/^[a-z0-9]{8,64}$/.test(next)) throw new Fail('split_job');
  return db.runTransaction(async (tx) => {
    const d = (await tx.get(ref)).data() || {}, on = d.from && now - d.from < days, n = on ? d.n || 0 : 0;
    if (next) {
      const first = db.collection('splitJobs').doc(next), x = (await tx.get(first)).data();
      if (!x || x.uid !== uid || x.root || x.back || !x.sec || now - x.at > 36e5) throw new Fail('split_job', 404);
      if (x.sec + sec > cfg.splitSeconds + 10 || x.pieces >= 4) throw new Fail('split_size', 413); // 10: the pieces overlap a little
      tx.set(first, { sec: x.sec + sec, pieces: x.pieces + 1 }, { merge: true }); return Math.max(0, limit - n);
    }
    if (sec > cfg.splitSeconds + 5) throw new Fail('split_size', 413);
    if (n >= limit) throw new Fail('split_limit', 429, { of: limit, days: cfg.splitDays, until: d.from + days });
    tx.set(ref, { from: on ? d.from : now, n: n + 1, last: now }); return limit - n - 1;
  });
}
// A sound that could not be split does not count. job: its first piece, if that one was taken. failed: the service took it and then gave
// up; then only the first piece gives the use back, so a later broken piece can't turn the earlier ones into free ones.
async function splitBack(uid, job, failed) {
  const ref = db.collection('splitUse').doc(uid);
  try {
    await db.runTransaction(async (tx) => {
      const d = (await tx.get(ref)).data() || {};
      if (job) {
        const first = db.collection('splitJobs').doc(job), x = (await tx.get(first)).data();
        if (!x || x.uid !== uid || x.back || (failed && (x.root || x.pieces > 1)) || x.at < (d.from || 0)) return;
        tx.set(first, { back: true }, { merge: true });
      }
      if (d.n > 0) tx.set(ref, { n: d.n - 1, from: d.n > 1 ? d.from : 0 }, { merge: true });
    });
  } catch (e) { console.error('split back', e && e.message); }
}
async function replicate(method, path, body) {
  const r = await fetch('https://api.replicate.com' + path, { method, headers: { Authorization: 'Bearer ' + REPLICATE_API_TOKEN.value(), 'Content-Type': 'application/json' }, body: body ? JSON.stringify(body) : undefined });
  const j = await r.json().catch(() => ({}));
  if (!r.ok) { console.error('replicate', method, path, r.status, JSON.stringify(j).slice(0, 300)); throw new Fail(r.status === 402 ? 'split_billing' : 'split_failed', 502); }
  return j;
}
// Replicate keeps the sound for the run (bigger than a data: link should be)
async function replicateUpload(mp3) {
  const f = new FormData(); f.append('content', new Blob([mp3], { type: 'audio/mpeg' }), 'sound.mp3');
  const r = await fetch('https://api.replicate.com/v1/files', { method: 'POST', headers: { Authorization: 'Bearer ' + REPLICATE_API_TOKEN.value() }, body: f });
  const j = await r.json().catch(() => ({}));
  if (!r.ok || !j.urls || !j.urls.get) throw new Error('files ' + r.status);
  return j.urls.get;
}
function brake(uid, n) { const k = uid + ':' + Math.floor(Date.now() / 60000), c = (hits.get(k) || 0) + 1; hits.set(k, c); if (hits.size > 5000) hits.clear(); if (c > n) throw new Fail('busy', 429); }

// Counts one use against several limits of the day at once: all of them, or none. False: one of them is full.
// limits: [[who, most], ...]; the counts are the documents "<who>_<day>" of the collection.
async function countDay(coll, limits) {
  const day = new Date().toISOString().slice(0, 10), refs = limits.map(([who]) => db.collection(coll).doc(who + '_' + day));
  return db.runTransaction(async (tx) => {
    const snaps = await Promise.all(refs.map((r) => tx.get(r)));
    if (snaps.some((s, i) => ((s.data() || {}).n || 0) >= limits[i][1])) return false;
    refs.forEach((r, i) => tx.set(r, { n: ((snaps[i].data() || {}).n || 0) + 1, day }));
    return true;
  });
}
// The internet address of the one asking, as a short code (never kept as it is); '' when it is not known
function ipOf(req) { const ip = String((req && req.get && req.get('x-nf-client-connection-ip')) || '').trim(); return ip ? crypto.createHash('sha256').update(ip).digest('hex').slice(0, 24) : ''; }
// A file sent as base64 text: its bytes, or null when it is not base64, empty, or bigger than max
function bytes(text, max) {
  text = String(text || ''); if (!text || text.length > Math.ceil(max * 4 / 3) + 8 || !/^[A-Za-z0-9+/=]+$/.test(text)) return null;
  const b = Buffer.from(text, 'base64'); return b.length && b.length <= max ? b : null;
}
// What a sound file is, from its first bytes (the program checks the same: Community.Kind). A video's mp4 is not a sound.
function soundKind(b) {
  if (b.length < 12) return null; const at = (i, s) => b.toString('latin1', i, i + s.length) === s;
  if (at(0, 'RIFF') && at(8, 'WAVE')) return 'wav';
  if (at(0, 'fLaC')) return 'flac';
  if (at(4, 'ftyp') && (at(8, 'M4A ') || at(8, 'M4B '))) return 'm4a';
  if (at(0, 'ID3') || (b[0] === 0xff && (b[1] & 0xe0) === 0xe0)) return 'mp3';
  return null;
}
const picOk = (b) => b.length > 8 && ((b[0] === 0x89 && b.toString('latin1', 1, 4) === 'PNG') || (b[0] === 0xff && b[1] === 0xd8 && b[2] === 0xff));
// How many sounds the account may split in cfg.splitDays: Pro Max (the one-time plan) has more than Pro
async function splitLimit(uid) { const u = await user(uid); return u && u.plan === 'lifetime' ? cfg.splitsMax : cfg.splits; }
// Captions: the model, and the jobs that belong to one account
const WHISPER = '8099696689d249cf8b122d833c36ac3f75505c666a395ca40ef26f68e7d3d16e'; // openai/whisper, set cfg.captionVersion to change it
async function captionJob(b, uid) {
  const job = String(b.job || ''); if (!/^[a-z0-9]{8,64}$/.test(job)) throw new Fail('split_job');
  const d = await db.collection('captionJobs').doc(job).get();
  if (!d.exists || d.data().uid !== uid) throw new Fail('split_job', 404);
  return job;
}
// A clip whose captions could not be written does not count
async function captionBack(uid) { try { await db.collection('captionUse').doc(uid + '_' + new Date().toISOString().slice(0, 10)).set({ n: FieldValue.increment(-1) }, { merge: true }); } catch (e) { console.error('caption back', e && e.message); } }

// Paying and gift codes need a Google (g_) or Microsoft (m_) account, so that Pro can always be got back; Discord, or no account, cannot subscribe
function payingAccount(uid) { if (!/^[gm]_./.test(String(uid || ''))) throw new Fail('need_account', 403); }
async function user(uid) { const d = await db.collection('users').doc(uid).get(); return d.exists ? d.data() : null; }

// The version of the policies the customer ticked in the app (its date); '' from an older version of the app, which did not ask
const agreedTo = (b) => (/^\d{4}-\d{2}-\d{2}$/.test(String(b.agreed || '')) ? b.agreed : '');
// A customer cancelled and said why: kept, and emailed to the developer. Never gets in the way of the cancellation itself.
async function tellCancel(uid, u, reason, refunded, agreed) {
  const r = { at: Date.now(), uid, proId: u.proId || '', plan: u.plan || '', source: u.source || '', refunded: refunded === 'yes', agreed: agreed || '', reason };
  try { await db.collection('cancels').add(r); } catch (e) { console.error('cancel note', e && e.message); }
  await mail({ subject: 'طلب إلغاء اشتراك', text: 'السبب: ' + reason + '\n\nUser ID: ' + (r.proId || '-') + '\nPlan: ' + r.plan + ' (' + r.source + ')\nRefunded: ' + refunded + '\nAgreed to the refund policy: ' + (r.agreed || '-') + '\nAccount: ' + uid + '\nTime: ' + new Date(r.at).toISOString() });
}

// Emails the developer through Resend. false when it could not (no key, Resend down)
async function mail(m) {
  const key = String(process.env.RESEND_API_KEY || '').trim(); if (!key) { console.error('no RESEND_API_KEY: not emailed'); return false; }
  try {
    const x = await fetch('https://api.resend.com/emails', { method: 'POST', headers: { Authorization: 'Bearer ' + key, 'Content-Type': 'application/json' }, body: JSON.stringify(Object.assign({ from: 'Jesse Mode <onboarding@resend.dev>', to: [cfg.reportTo] }, m)) });
    if (!x.ok) { console.error('resend', x.status, await x.text()); return false; }
    return true;
  } catch (e) { console.error('resend', e && e.message); return false; }
}

// A report is kept even when its email fails
async function mailReport(r) {
  const text = r.text + '\n\n---\nEmail: ' + (r.email || '-') + '\nVersion: ' + r.version + '\nWindows: ' + r.os + '\nDevice: ' + r.device + '\nTime: ' + new Date(r.at).toISOString();
  const m = { subject: 'Jesse Mode report ' + r.version + ': ' + r.text.slice(0, 60).replace(/\s+/g, ' '), text };
  if (/^[^\s@]+@[^\s@]+\.[^\s@]+$/.test(r.email)) m.reply_to = r.email;
  return mail(m);
}

const routes = {
  // What the plans cost now, for the websites (read from Paddle at most once an hour)
  async '/prices'() { return { prices: await shownPrices() }; },

  // A problem report from the app: kept in Firestore and emailed to the developer. A failed email never loses the report.
  async '/report'(b, req) {
    if (!validDevice(b.device)) throw new Fail('device');
    const text = String(b.text || '').trim().slice(0, 2000); if (!text) throw new Fail('text');
    brake('report:' + b.device, 12); // a burst guard; the daily limits are next
    const ip = ipOf(req), limits = [[b.device, cfg.reportsPerDay], ['all', cfg.reportsAllDay]]; if (ip) limits.push(['ip' + ip, cfg.reportsPerIpDay]);
    if (!(await countDay('reportUse', limits))) throw new Fail('limit', 429);
    const r = { at: Date.now(), device: b.device, text, email: String(b.email || '').trim().slice(0, 200), version: String(b.version || '').slice(0, 40), os: String(b.os || '').slice(0, 120), mailed: false, done: false };
    const ref = await db.collection('reports').add(r);
    if (await mailReport(r)) await ref.update({ mailed: true });
    return { ok: true };
  },

  // What the app shows at every start (set in the dashboard): the announcement, and whether the Pro window opens by itself
  async '/announce'() {
    const [d, s] = (await Promise.all(['announce', 'startup'].map((n) => db.collection('config').doc(n).get()))).map((x) => x.data());
    const offer = !s || s.offer !== false;
    return d && d.on ? { on: true, img: d.img || '', text: d.text || '', id: d.id || '', offer } : { on: false, offer };
  },

  async '/auth'(b) {
    const who = await verifyIdentity(b.provider, b.token);
    brake(who.uid, 20);
    const ref = db.collection('users').doc(who.uid), old = (await ref.get()).data() || {};
    const set = { provider: who.provider, seenAt: Date.now() };
    if (!old.createdAt) set.createdAt = Date.now();
    if (who.email) set.email = who.email.toLowerCase(); if (who.name) set.name = who.name;
    await ref.set(set, { merge: true });
    const proId = await ensureProId(who.uid, old);
    return { session: makeSession(who.uid), proId };
  },

  async '/status'(b) {
    const s = readSession(b.session); brake(s.u, 30);
    if (!validDevice(b.device)) throw new Fail('device');
    let u = (await user(s.u)) || {}; u.proId = await ensureProId(s.u, u); u = await withStore(s.u, u);
    if (await askPending(s.u, u)) { const pid = u.proId; u = (await user(s.u)) || {}; u.proId = pid; }
    const out = { licence: licence(s.u, u, b.device), trial: await trialFree(s.u, b.device) };
    if (Date.now() - s.iat > 30 * DAY) out.session = makeSession(s.u);
    return out;
  },

  // ---- One Sound: splitting one sound into its voice and its music (Demucs on Replicate) ----
  // The program sends the sound (MP3, at most about 2 minutes), gets a job, asks about it every few seconds, then downloads the two
  // parts. A longer sound comes in pieces: each one after the first names the first one's job (next), and all of them count as one sound.
  // Only for Pro, cfg.splits sounds of at most cfg.splitSeconds in cfg.splitDays days per account (each run costs money).
  async '/split/start'(b) {
    const uid = await splitPro(b); brake('split:' + uid, 6);
    const audio = String(b.audio || '');
    if (!audio || audio.length > 4600000 || !/^[A-Za-z0-9+/=]+$/.test(audio)) throw new Fail('split_size', 413);
    const mp3 = Buffer.from(audio, 'base64'), sec = mp3Seconds(mp3); if (!sec) throw new Fail('split_format');
    const limit = await splitLimit(uid), next = String(b.next || ''), left = await splitCount(uid, next, sec, limit);
    try {
      let url;
      try { url = await replicateUpload(mp3); } catch (e) { console.error('replicate upload', e.message); url = 'data:audio/mpeg;base64,' + audio; }
      const p = await replicate('POST', '/v1/predictions', { version: cfg.splitVersion || DEMUCS, input: { audio: url, isolate_stem: 'vocals', format: 'mp3' } });
      if (!p || !/^[a-z0-9]+$/.test(String(p.id || ''))) throw new Fail('split_failed', 502);
      await db.collection('splitJobs').doc(p.id).set(next ? { uid, at: Date.now(), root: next } : { uid, at: Date.now(), sec, pieces: 1 });
      return { job: p.id, left, of: limit, days: cfg.splitDays };
    } catch (e) { await splitBack(uid, next); throw e; } // the service did not take it: it does not count
  },
  async '/split/status'(b) {
    const uid = await splitPro(b), job = await splitJob(b, uid);
    const p = await replicate('GET', '/v1/predictions/' + job);
    const st = String(p.status || '');
    if (st === 'succeeded') {
      const o = p.output || {};
      if (!o.vocals || !o.no_vocals) { console.error('split without its parts', job, Object.keys(o).join()); throw new Fail('split_failed', 502); }
      // a small part can come as the file itself (data:): the program asks for that one through /split/file, so this answer stays small
      const link = (x) => (/^https:/.test(String(x)) ? String(x) : ''); return { state: 'done', voice: link(o.vocals), music: link(o.no_vocals) };
    }
    if (st === 'failed' || st === 'canceled') { console.error('split failed', job, p.error); await splitBack(uid, job, true); return { state: 'failed' }; }
    return { state: 'working' };
  },
  // If the program can't download a part by itself, it comes through here (only the owner's job, only Replicate's files)
  async '/split/file'(b) {
    const uid = await splitPro(b), job = await splitJob(b, uid); brake('splitfile:' + uid, 10);
    const p = await replicate('GET', '/v1/predictions/' + job), o = (p && p.output) || {};
    const url = b.part === 'voice' ? o.vocals : b.part === 'music' ? o.no_vocals : null;
    const inside = /^data:[^,]*;base64,([A-Za-z0-9+/=]+)$/.exec(String(url || '')); // the file itself
    if (inside) { if (inside[1].length > 5600000) throw new Fail('split_size', 413); return { data: inside[1] }; }
    if (!url || !/^https:\/\/([a-z0-9-]+\.)*replicate\.(delivery|com)\//.test(String(url))) { console.error('split part from', String(url || 'nowhere').slice(0, 40)); throw new Fail('split_failed', 404); }
    const r = await fetch(url, { headers: { Authorization: 'Bearer ' + REPLICATE_API_TOKEN.value() } });
    if (!r.ok) throw new Fail('split_failed', 502);
    const buf = Buffer.from(await r.arrayBuffer()); if (buf.length > 4200000) throw new Fail('split_size', 413);
    return { data: buf.toString('base64') };
  },

  // ---- Clip to post: the words said in a clip, in the language they are spoken in (Whisper on Replicate) ----
  // The program sends the clip's sound (MP3, up to about 3 minutes), asks every few seconds, and gets the phrases with their times;
  // it draws them on the video itself. Only for Pro (the clip itself is Pro), cfg.captionsPerDay a day for each account.
  async '/caption/start'(b) {
    const uid = await splitPro(b); brake('caption:' + uid, 6);
    const audio = String(b.audio || '');
    if (!audio || audio.length > 4600000 || !/^[A-Za-z0-9+/=]+$/.test(audio)) throw new Fail('split_size', 413);
    const mp3 = Buffer.from(audio, 'base64'), sec = mp3Seconds(mp3); if (!sec) throw new Fail('split_format');
    if (sec > cfg.captionSeconds) throw new Fail('split_size', 413);
    if (!(await countDay('captionUse', [[uid, cfg.captionsPerDay]]))) throw new Fail('caption_limit', 429);
    try {
      let url;
      try { url = await replicateUpload(mp3); } catch (e) { console.error('replicate upload', e.message); url = 'data:audio/mpeg;base64,' + audio; }
      const p = await replicate('POST', '/v1/predictions', { version: cfg.captionVersion || WHISPER, input: { audio: url, language: 'auto', translate: false, transcription: 'plain text' } });
      if (!p || !/^[a-z0-9]+$/.test(String(p.id || ''))) throw new Fail('split_failed', 502);
      await db.collection('captionJobs').doc(p.id).set({ uid, at: Date.now() });
      return { job: p.id };
    } catch (e) { await captionBack(uid); throw e; } // the service did not take it: it does not count
  },
  async '/caption/status'(b) {
    const uid = await splitPro(b), job = await captionJob(b, uid);
    const p = await replicate('GET', '/v1/predictions/' + job), st = String(p.status || '');
    if (st === 'succeeded') {
      const o = p.output || {}, list = Array.isArray(o.segments) ? o.segments : [], r2 = (x) => Math.round(Math.max(0, Number(x) || 0) * 100) / 100;
      const segments = list.slice(0, 600).map((x) => ({ s: r2(x && x.start), e: r2(x && x.end), t: String((x && x.text) || '').replace(/\s+/g, ' ').trim().slice(0, 300) })).filter((x) => x.t && x.e > x.s);
      return { state: 'done', lang: String(o.detected_language || '').slice(0, 12), segments };
    }
    if (st === 'failed' || st === 'canceled') {
      console.error('caption failed', job, p.error);
      const j = db.collection('captionJobs').doc(job); if (!((await j.get()).data() || {}).back) { await j.set({ back: true }, { merge: true }); await captionBack(uid); }
      return { state: 'failed' };
    }
    return { state: 'working' };
  },

  // ---- the community library: a sound sent for review. It stays hidden until a reviewer approves it (firebase/firestore.rules). ----
  // It comes through here, not straight to the database, so that nobody can fill the database with sounds: cfg.libraryPerDay for each
  // computer, cfg.libraryPerIpDay for each internet address and cfg.libraryAllDay in all, a day.
  async '/library/send'(b, req) {
    if (!validDevice(b.device)) throw new Fail('device');
    const name = String(b.name || '').replace(/\s+/g, ' ').trim().slice(0, 40); if (!name) throw new Fail('text');
    const sound = bytes(b.audio, 750000); if (!sound) throw new Fail('size', 413);
    const ext = soundKind(sound); if (!ext) throw new Fail('format');
    let pic = bytes(b.pic, 100000); if (pic && !picOk(pic)) pic = null;
    brake('library:' + b.device, 6);
    const ip = ipOf(req), limits = [[b.device, cfg.libraryPerDay], ['all', cfg.libraryAllDay]]; if (ip) limits.push(['ip' + ip, cfg.libraryPerIpDay]);
    if (!(await countDay('libraryUse', limits))) throw new Fail('limit', 429);
    const id = crypto.randomBytes(16).toString('hex'), uid = 'd_' + b.device.slice(0, 24);
    await db.collection('audio').doc(id).set({ data: sound, uid });                 // the card last: a reviewer never sees a card without its sound
    if (pic) await db.collection('pics').doc(id).set({ data: pic, uid });
    await db.collection('sounds').doc(id).set(Object.assign({ name, status: 'pending', uid, size: sound.length, ext }, pic ? { pic: true } : {}));
    return { ok: true };
  },

  async '/plans'(b) {
    const s = readSession(b.session); brake(s.u, 30);
    return { prices: await shownPrices(), trial: await trialFree(s.u, b.device), trialDays: cfg.trialDays, refundDays: cfg.refundDays };
  },

  // A checkout made here, with the price and the account fixed by the server; the website only shows it
  async '/checkout'(b) {
    const s = readSession(b.session); brake(s.u, 10); payingAccount(s.u);
    if (!['monthly', 'yearly', 'lifetime'].includes(b.plan) || !validDevice(b.device)) throw new Fail('plan');
    if (await findPaid(s.u)) console.log('a payment was found before a new checkout'); // paid already, and the news never came: not twice
    const u = (await user(s.u)) || {};
    if (isPro(u, Date.now()) && (u.source !== 'gift' || u.plan === 'lifetime') && (u.plan === 'lifetime' || b.plan !== 'lifetime')) throw new Fail('already_pro', 409);
    const trial = b.plan !== 'lifetime' && await trialFree(s.u, b.device);
    const price = (await settings()).prices[trial ? b.plan + 'Trial' : b.plan]; if (!price) throw new Fail('plan');
    const t = { items: [{ price_id: price, quantity: 1 }], custom_data: { app: cfg.app, uid: s.u, device: b.device },
      checkout: { url: cfg.checkoutPage } }; // ours by name: the account's default payment link may belong to another product
    const disc = await discountFor(b.code, price); if (disc) t.discount_id = disc.id;
    if (u.customerId) t.customer_id = u.customerId;
    const txn = await paddle('POST', '/transactions', t);
    await db.collection('users').doc(s.u).set({ agreedPay: { v: agreedTo(b), at: Date.now(), plan: b.plan, txn: txn.id }, pending: { ids: ((u.pending && u.pending.ids) || []).concat(txn.id).slice(-5), at: Date.now() } }, { merge: true });
    let url = (txn.checkout && txn.checkout.url) || cfg.checkoutPage + '?_ptxn=' + txn.id;
    if (u.customerId && /^ctm_[a-z0-9]+$/.test(u.customerId)) url += (url.includes('?') ? '&' : '?') + 'ctm=' + u.customerId; // Paddle Retain knows who is paying
    return { url, trial };
  },

  // mode "refund": stop now and give the money back (within 7 days). mode "end": stop renewing, stay Pro until the end. mode "resume": renew again.
  async '/cancel'(b) {
    const s = readSession(b.session); brake(s.u, 10);
    let u = await user(s.u); if (!u || !isPro(u, Date.now())) throw new Fail('not_pro', 409);
    const reason = String(b.reason || '').replace(/\s+/g, ' ').trim().slice(0, 500); let refunded = false;
    if (b.mode === 'resume') {
      if (u.source !== 'paddle' || u.plan === 'lifetime' || !u.subId) throw new Fail('not_renewing', 409);
      await paddle('PATCH', '/subscriptions/' + u.subId, { scheduled_change: null }); // removes the planned cancel: Paddle charges again at the next date
      await db.collection('users').doc(s.u).set({ renews: true }, { merge: true });
    } else if (b.mode === 'end') {
      if (u.source !== 'paddle' || u.plan === 'lifetime') throw new Fail('not_renewing', 409);
      await paddle('POST', '/subscriptions/' + u.subId + '/cancel', { effective_from: 'next_billing_period' });
      await db.collection('users').doc(s.u).set({ renews: false }, { merge: true });
      if (reason) await tellCancel(s.u, u, reason, 'no, Pro stays until ' + new Date(u.periodEnd || 0).toISOString().slice(0, 10), agreedTo(b));
    } else {
      if (Date.now() > refundUntil(u)) throw new Fail('window_passed', 403);
      if (u.source === 'paddle' && u.subId && !(u.lastPaidAt > 0) && u.status !== 'trialing') { // the news of the payment may be late: never end a paid plan without its refund
        if (await settle(s.u, await paddle('GET', '/transactions?status=completed&include=adjustments&subscription_id=' + u.subId))) u = await user(s.u);
      }
      const paid = refunded = (u.lastPaidAt || 0) > 0 && u.status !== 'trialing';
      if (u.source === 'store') await endStore(u); else if (u.source === 'paddle') await endPaddle(s.u, u, paid, 'Cancelled by the customer within ' + cfg.refundDays + ' days');
      await db.collection('users').doc(s.u).set({ status: paid ? 'refunded' : 'canceled', canceledAt: Date.now(), renews: false, lastPaidAt: 0 }, { merge: true }); // given back: never refunded twice
      if (reason) await tellCancel(s.u, u, reason, paid ? 'yes' : 'no, nothing was charged', agreedTo(b));
    }
    u = await user(s.u);
    return { licence: licence(s.u, u, validDevice(b.device) ? b.device : ''), refunded };
  },

  // Microsoft Store: a ticket for the program to make the user's Store purchase key, then the key itself
  async '/store/ticket'(b) { const s = readSession(b.session); brake(s.u, 10); return { ticket: await entra('https://onestore.microsoft.com/b2b/keys/create/purchase') }; },
  async '/store/link'(b) {
    const s = readSession(b.session); brake(s.u, 10);
    if (typeof b.key !== 'string' || b.key.length < 100 || b.key.length > 8000) throw new Fail('key');
    await db.collection('users').doc(s.u).set({ storeKey: b.key, storeKeyAt: Date.now() }, { merge: true }); return { ok: true };
  },

  // A gift code from the dashboard: Pro for some days (or for life), with no payment. Each account uses a code once.
  async '/redeem'(b) {
    const s = readSession(b.session); brake(s.u, 5); payingAccount(s.u);
    const code = String(b.code || '').trim().toUpperCase(); if (!/^[A-Z0-9-]{4,40}$/.test(code)) throw new Fail('bad_code', 404);
    const gref = db.collection('gifts').doc(code), uref = db.collection('users').doc(s.u), used = gref.collection('used').doc(s.u);
    await db.runTransaction(async (t) => {
      const now = Date.now(), [g, ud, x] = await Promise.all([t.get(gref), t.get(uref), t.get(used)]);
      if (!g.exists || !g.data().active) throw new Fail('bad_code', 404);
      const G = g.data(), U = ud.data() || {};
      if ((G.expiresAt && G.expiresAt < now) || (G.uses || 0) >= G.maxUses) throw new Fail('code_used', 410);
      if (x.exists) throw new Fail('code_mine', 409);
      const pro = isPro(U, now);
      if (pro && (U.source !== 'gift' || U.plan === 'lifetime')) throw new Fail('already_pro', 409);
      const set = G.days ? { plan: 'gift', periodEnd: Math.max(now, pro ? U.periodEnd || 0 : 0) + G.days * DAY } : { plan: 'lifetime', periodEnd: 0 };
      Object.assign(set, { status: 'active', source: 'gift', renews: false, giftCode: code, startedAt: now, lastPaidAt: 0 }); // a gift is never refunded
      t.set(uref, set, { merge: true }); t.update(gref, { uses: FieldValue.increment(1) }); t.set(used, { at: now });
    });
    const u = await user(s.u); u.proId = await ensureProId(s.u, u);
    return { licence: licence(s.u, u, validDevice(b.device) ? b.device : '') };
  }
};

// ---------- Paddle webhooks ----------
function paddleSigned(req) {
  const h = String(req.get('Paddle-Signature') || ''), ts = (h.match(/ts=(\d+)/) || [])[1], h1 = (h.match(/h1=([0-9a-f]+)/) || [])[1];
  if (!ts || !h1 || Math.abs(Date.now() / 1000 - Number(ts)) > 300) return false;
  const want = crypto.createHmac('sha256', PADDLE_WEBHOOK_SECRET.value()).update(ts + ':').update(req.rawBody).digest();
  return same(Buffer.from(h1, 'hex'), want);
}
async function uidFor(d) {
  const cd = d.custom_data || {}; if (cd.uid) return cd.uid;
  const sub = d.subscription_id || (String(d.id || '').startsWith('sub_') ? d.id : null);
  if (sub) { const q = await db.collection('users').where('subId', '==', sub).limit(1).get(); if (!q.empty) return q.docs[0].id; }
  return null;
}
// Stops a subscription that was replaced (by lifetime, or by a new one), so the customer is not charged twice.
// A failure is written in the dashboard's log: it must then be cancelled by hand in Paddle.
async function stopOld(uid, subId) {
  try { await paddle('POST', '/subscriptions/' + subId + '/cancel', { effective_from: 'immediately' }); }
  catch (e) { console.error('stop old subscription', subId, e && e.message); await audit({ email: 'server' }, 'cancel_failed', { uid, subId }); }
}
async function onSubscription(d) {
  if (!(await ours(d))) { console.log('subscription of another product', d.id); return; }
  const uid = await uidFor(d); if (!uid) { console.warn('subscription without user', d.id); return; }
  const ref = db.collection('users').doc(uid), u = (await ref.get()).data() || {};
  if (u.plan === 'lifetime' && u.status === 'active') return;                       // lifetime wins over any subscription
  if (u.subId === d.id && ms(d.updated_at) && ms(d.updated_at) < (u.subUpdatedAt || 0)) return; // an older event that came late
  if (u.subId && u.subId !== d.id) {
    if (d.status !== 'active' && d.status !== 'trialing') return;                    // an old one ending or failing does not touch its replacement
    if (u.status === 'past_due') await stopOld(uid, u.subId);                        // bought again while the old one was still retrying the card
  }
  const plan = (await planOfPrice(d.items && d.items[0] && d.items[0].price && d.items[0].price.id)) || (u.source === 'paddle' && u.plan) || 'monthly';
  const device = (d.custom_data || {}).device;

  // the trial: once per account and per computer. A second one is stopped at once.
  if (d.status === 'trialing') {
    const ok = await db.runTransaction(async (t) => {
      const a = db.collection('trials').doc(uid), b = validDevice(device) ? db.collection('trialDevices').doc(device) : null;
      const [x, y] = await Promise.all([t.get(a), b ? t.get(b) : null]);
      if ((x.exists && x.data().subId !== d.id) || (y && y.exists && y.data().subId !== d.id)) return false;
      t.set(a, { subId: d.id, at: Date.now(), device: device || '' }); if (b) t.set(b, { uid, subId: d.id, at: Date.now() }); return true;
    });
    if (!ok) { await paddle('POST', '/subscriptions/' + d.id + '/cancel', { effective_from: 'immediately' }); await ref.set({ abuse: FieldValue.increment(1) }, { merge: true }); return; }
  }
  let status = d.status;
  // past_due: the renewal payment did not go through yet. Paddle tries the card again for some days; Pro waits (isPro is false)
  // and comes back by itself when a retry succeeds, or the subscription is canceled by Paddle when all retries fail.
  if (status === 'paused') status = 'canceled';
  const cp = d.current_billing_period || {}, sc = d.scheduled_change;
  await ref.set({
    plan, status, source: 'paddle', subId: d.id, customerId: d.customer_id || u.customerId || null,
    periodEnd: ms(cp.ends_at) || ms(d.next_billed_at) || u.periodEnd || 0, startedAt: ms(d.started_at) || u.startedAt || Date.now(),
    renews: !(sc && sc.action === 'cancel') && status !== 'canceled', subUpdatedAt: ms(d.updated_at) || Date.now()
  }, { merge: true });
}
async function onTransaction(d) {
  if (!(await ours(d))) { console.log('transaction of another product', d.id); return; }
  const total = Number((d.details && d.details.totals && d.details.totals.grand_total) || 0);
  const uid = await uidFor(d); if (!uid) { console.warn('transaction without user', d.id); return; }
  const ref = db.collection('users').doc(uid), u = (await ref.get()).data() || {}, seen = db.collection('paidTxns').doc(d.id);
  if ((await seen.get()).exists) return; // the same payment can come twice: as news from Paddle, and as its answer to our question. Cancelled since: it stays cancelled
  const set = { customerId: d.customer_id || null, nothingPaid: !(total > 0) };
  if (total > 0) { set.lastPaidAt = ms(d.billed_at) || Date.now(); set.lastTxn = d.id; set.paidTotal = FieldValue.increment(total); set.currency = d.currency_code; }
  const price = d.items && d.items[0] && d.items[0].price && d.items[0].price.id;
  // A completed lifetime purchase turns Pro on, also when a 100% discount code made the total 0: no subscription event ever follows it.
  if (price && (await planOfPrice(price)) === 'lifetime') {
    Object.assign(set, { plan: 'lifetime', status: 'active', source: 'paddle', startedAt: Date.now(), periodEnd: 0, renews: false });
    if (!(total > 0)) { set.lastPaidAt = 0; set.lastTxn = d.id; } // nothing was paid: nothing to refund
  }
  if (d.subscription_id && u.subId !== d.subscription_id) await onSubscription(await paddle('GET', '/subscriptions/' + d.subscription_id)); // its own news may be late, or lost
  await ref.set(set, { merge: true }); await seen.set({ uid, at: Date.now() });
  // lifetime replaces a running subscription: that one stops charging
  if (set.plan === 'lifetime' && u.subId && ['active', 'trialing', 'past_due'].includes(u.status) && u.plan !== 'lifetime') await stopOld(uid, u.subId);
}
// ---------- asking Paddle ourselves ----------
// The news can be late, or stopped (a wrong secret, a missing destination in Paddle). So while a buyer waits, the server asks Paddle
// about the checkouts it made for that account. Only a completed payment that carries our mark and this account counts, once.
const givenBack = (d) => (d.adjustments || []).some((a) => a && a.action !== 'credit' && !['rejected', 'reversed'].includes(a.status));
async function settle(uid, list) {
  let any = false;
  for (const d of list) {
    if (!d || d.status !== 'completed' || !marked(d) || d.custom_data.uid !== uid || givenBack(d)) continue;
    if ((await db.collection('paidTxns').doc(d.id).get()).exists) continue;
    await onTransaction(d); any = true;
  }
  return any;
}
const asked = new Map();
async function askPending(uid, u) {
  const p = u.pending || {}, ids = (p.ids || []).filter((x) => /^txn_[a-z0-9]+$/i.test(x)), now = Date.now(), age = now - (p.at || 0);
  if (!ids.length || age > DAY) return false;
  if (now - (asked.get(uid) || 0) < (age < 10 * 60000 ? 3000 : 60000)) return false; // Paddle limits how often it may be asked
  if (asked.size > 5000) asked.clear(); asked.set(uid, now);
  try {
    if (!(await settle(uid, await paddle('GET', '/transactions?status=completed&include=adjustments&id=' + ids.join(','))))) return false;
    await db.collection('users').doc(uid).set({ pending: { ids: [], at: 0 } }, { merge: true }); return true;
  } catch (e) { console.error('ask paddle', e && (e.code || e.message)); return false; } // the status is answered all the same
}
async function findPaid(uid) {
  try { return await settle(uid, await paddleList('/transactions?status=completed&include=adjustments&per_page=30&order_by=created_at[DESC]&created_at[GTE]=' + encodeURIComponent(new Date(Date.now() - 3 * DAY).toISOString()), 5)); }
  catch (e) { console.error('find paid', e && (e.code || e.message)); return false; }
}
async function onAdjustment(d) {
  if (d.action !== 'refund' || !['approved', 'rejected'].includes(d.status)) return;
  const q = await db.collection('users').where('lastTxn', '==', d.transaction_id).limit(1).get(); if (q.empty) return;
  if (d.status === 'rejected') { // the customer was told the money comes back: the developer has to look at it
    const u = q.docs[0].data();
    await audit({ email: 'Paddle' }, 'refund_rejected', { uid: q.docs[0].id, txn: d.transaction_id });
    await mail({ subject: 'Paddle رفض رد مبلغ', text: 'User ID: ' + (u.proId || '-') + '\nPlan: ' + (u.plan || '-') + '\nTransaction: ' + d.transaction_id + '\nAccount: ' + q.docs[0].id + '\n\nPaddle > Transactions' });
    return;
  }
  await q.docs[0].ref.set({ status: 'refunded', renews: false }, { merge: true });
}

// ---------- the control site (sites/control): you sign in with Google; admins/{uid} must exist and have pro: true ----------
// (library reviewers are in admins too, without pro: they can't see money or subscribers)
async function admin(req) {
  const t = String(req.get('Authorization') || '').replace(/^Bearer /, '');
  firebase(); let who; try { who = await getAuth().verifyIdToken(t); } catch (e) { throw new Fail('signin', 401); }
  const a = await db.collection('admins').doc(who.uid).get();
  if (!a.exists || a.data().pro !== true) throw new Fail('not_admin', 403);
  return who;
}
// Every change made from the dashboard needs the PIN too. There is none at first: the owner chooses it before the first change.
// Kept only as a scrypt hash in config/adminPin; 5 wrong tries lock changes for 15 minutes.
const PIN_ACTIONS = new Set(['/admin/report/done', '/admin/announce/save', '/admin/startup/save', '/admin/cancel', '/admin/price', '/admin/discount', '/admin/discount/off', '/admin/gift', '/admin/gift/off', '/admin/pin']);
const pinHash = (pin, salt) => crypto.scryptSync(String(pin), salt, 32).toString('hex');
async function checkPin(pin, path) {
  const ref = db.collection('config').doc('adminPin'), d = (await ref.get()).data() || {}, now = Date.now();
  if (d.lockedUntil && d.lockedUntil > now) throw new Fail('pin_locked', 429);
  if (!d.hash || !d.salt) { if (path === '/admin/pin') return; throw new Fail('pin_first', 403); } // no PIN yet: the only change allowed is to choose one
  pin = String(pin || '');
  let ok = false;
  if (/^[0-9]{4,8}$/.test(pin)) {
    const a = Buffer.from(pinHash(pin, d.salt), 'hex'), b = Buffer.from(d.hash, 'hex'); ok = a.length === b.length && crypto.timingSafeEqual(a, b);
  }
  if (!ok) {
    const fails = (d.fails || 0) + 1, lock = fails >= 5;
    await ref.set({ fails: lock ? 0 : fails, lockedUntil: lock ? now + 15 * 60000 : 0 }, { merge: true });
    throw new Fail(lock ? 'pin_locked' : 'pin', lock ? 429 : 403);
  }
  if (d.fails || d.lockedUntil) await ref.set({ fails: 0, lockedUntil: 0 }, { merge: true });
}
// Every change made from the dashboard is written down
const audit = (who, what, data) => db.collection('adminLog').add({ at: Date.now(), by: who.email || who.uid, what, data: data || {} }).catch((e) => console.error('audit', e));
const PLANS = ['monthly', 'yearly', 'lifetime'];
// the price of a plan, and its trial price when there is one
const priceKeys = (plan, ids) => [plan, plan + 'Trial'].filter((k) => ids[k]);
const iso = (t) => new Date(t).toISOString();
const add = (o, cur, k, v) => { o[cur] = o[cur] || { gross: 0, tax: 0, fee: 0, earnings: 0, refunds: 0, count: 0 }; o[cur][k] += Number(v || 0); };
let overCache = {};

const adminRoutes = {
  // Whether the owner has chosen a PIN yet
  async '/admin/me'() { return { pin: !!((await db.collection('config').doc('adminPin').get()).data() || {}).hash }; },

  // Money (from Paddle) and subscribers (from Firestore) over the last `days` days
  async '/admin/overview'(b) {
    const days = [7, 30, 90, 365].includes(Number(b.days)) ? Number(b.days) : 30, key = String(days);
    if (overCache[key] && Date.now() - overCache[key].at < 120000) return overCache[key].data;
    const now = Date.now(), since = now - days * DAY, money = {}, daily = {};
    const txns = await paddleList('/transactions?status=completed&per_page=30&order_by=billed_at[DESC]&billed_at[GTE]=' + encodeURIComponent(iso(since)), 60);
    const mine = new Set(), known = await allPrices(), isMine = (x) => priceIds(x).some((id) => known.has(id)); // the account has other products too
    for (const x of txns) {
      if (!isMine(x)) continue; mine.add(x.id);
      const tt = (x.details && x.details.totals) || {}, cur = tt.currency_code || x.currency_code;
      if (Number(tt.grand_total || 0) <= 0) continue;                                // trials start with a 0 transaction
      add(money, cur, 'gross', tt.grand_total); add(money, cur, 'tax', tt.tax); add(money, cur, 'fee', tt.fee); add(money, cur, 'earnings', tt.earnings); add(money, cur, 'count', 1);
      const day = String(x.billed_at || x.created_at).slice(0, 10); daily[day] = daily[day] || {}; daily[day][cur] = (daily[day][cur] || 0) + Number(tt.grand_total || 0);
    }
    const refunds = (await paddleList('/adjustments?action=refund&per_page=50', 10)).filter((r) => r.status === 'approved' && ms(r.created_at) >= since);
    // a refund does not say its product: the payment it belongs to does (it may be older than these days)
    const seen = new Set(txns.map((x) => x.id)), older = [...new Set(refunds.map((r) => r.transaction_id))].filter((id) => id && !seen.has(id));
    for (let i = 0; i < older.length; i += 30) for (const x of await paddleList('/transactions?per_page=30&id=' + older.slice(i, i + 30).join(','), 1)) if (isMine(x)) mine.add(x.id);
    for (const r of refunds) if (mine.has(r.transaction_id)) add(money, r.currency_code, 'refunds', r.totals && r.totals.total);
    const users = await db.collection('users').select('plan', 'status', 'periodEnd', 'source', 'renews', 'createdAt', 'startedAt', 'canceledAt').get();
    const c = { accounts: users.size, pro: 0, monthly: 0, yearly: 0, lifetime: 0, gift: 0, trialing: 0, renewing: 0, newPro: 0, newAccounts: 0, canceled: 0, store: 0 };
    users.forEach((d) => {
      const u = d.data();
      if ((u.createdAt || 0) >= since) c.newAccounts++;
      if ((u.canceledAt || 0) >= since) c.canceled++;
      if (!isPro(u, now)) return;
      c.pro++; if (c[u.plan] !== undefined) c[u.plan]++;
      if (u.status === 'trialing') c.trialing++;
      if (u.renews !== false && u.plan !== 'lifetime' && u.source !== 'gift') c.renewing++;
      if (u.source === 'store') c.store++;
      if ((u.startedAt || 0) >= since && u.source !== 'gift') c.newPro++;
    });
    const data = { days, money, daily, counts: c, txnPages: txns.length >= 60 * 30 };
    overCache[key] = { at: Date.now(), data }; return data;
  },

  // Subscribers: the newest 200, or a search by User ID, email or account id
  async '/admin/users'(b) {
    const q = String(b.q || b.proId || '').trim();
    const one = async (uid) => { const u = await user(uid); return { users: u ? [Object.assign({ uid }, strip(u))] : [] }; };
    if (/^JM-/i.test(q)) { const p = await db.collection('proIds').doc(q.toUpperCase()).get(); return p.exists ? one(p.data().uid) : { users: [] }; }
    if (/^[gdm]_\w+$/.test(q)) return one(q);
    if (q.includes('@')) { const r = await db.collection('users').where('email', '==', q.toLowerCase()).limit(20).get(); return { users: r.docs.map((x) => Object.assign({ uid: x.id }, strip(x.data()))) }; }
    const r = await db.collection('users').orderBy('seenAt', 'desc').limit(Math.min(500, Number(b.limit) || 200)).get();
    return { users: r.docs.map((x) => Object.assign({ uid: x.id }, strip(x.data()))) };
  },
  // cancel a subscriber, with or without a refund of the last payment, and put them back on the free plan
  async '/admin/cancel'(b, who) {
    const uid = String(b.uid || ''), u = await user(uid); if (!u) throw new Fail('no_user', 404);
    const refund = !!b.refund && u.source !== 'gift' && (u.lastPaidAt || 0) > 0 && u.status !== 'refunded';
    if (u.source === 'store') { if (refund) await endStore(u); } else if (u.source === 'paddle') await endPaddle(uid, u, refund, 'Cancelled by Jesse Mode');
    await db.collection('users').doc(uid).set({ status: refund ? 'refunded' : 'canceled', renews: false, canceledAt: Date.now(), canceledBy: 'admin' }, { merge: true });
    await audit(who, 'cancel', { uid, refund }); overCache = {};
    return { ok: true, refunded: refund };
  },

  // The plans and their prices as Paddle has them now
  async '/admin/prices'() {
    const ids = (await settings()).prices, out = {};
    for (const k of Object.keys(ids)) {
      if (!ids[k]) continue;
      const p = await paddle('GET', '/prices/' + ids[k]);
      out[k] = { id: p.id, amount: Number(p.unit_price.amount), currency: p.unit_price.currency_code, interval: p.billing_cycle ? p.billing_cycle.interval : null, trial: p.trial_period ? p.trial_period.frequency + ' ' + p.trial_period.interval : null, status: p.status };
    }
    return { prices: out };
  },
  // A new price for a plan (the trial price too). New subscribers pay it; those already subscribed keep their price.
  async '/admin/price'(b, who) {
    if (!PLANS.includes(b.plan)) throw new Fail('plan');
    const amount = String(b.amount || ''); if (!/^\d{1,9}$/.test(amount) || Number(amount) < 70) throw new Fail('amount'); // minor units; Paddle's least is about $0.70
    const ids = (await settings()).prices, made = {}, known = {};
    if (!ids[b.plan]) throw new Fail('plan');
    for (const k of priceKeys(b.plan, ids)) {
      const o = await paddle('GET', '/prices/' + ids[k]);
      const p = { product_id: o.product_id, description: o.description, unit_price: { amount, currency_code: o.unit_price.currency_code }, tax_mode: o.tax_mode, custom_data: Object.assign({}, o.custom_data || {}, { app: cfg.app, plan: k }) };
      if (o.name) p.name = o.name; if (o.billing_cycle) p.billing_cycle = o.billing_cycle; if (o.trial_period) p.trial_period = o.trial_period; if (o.quantity) p.quantity = o.quantity;
      made[k] = (await paddle('POST', '/prices', p)).id; known[ids[k]] = b.plan;
    }
    await db.collection('settings').doc('pro').set({ prices: made, pricesEnv: cfg.paddleEnv, known, changedAt: Date.now() }, { merge: true });
    setCache = null; priceCache = null; overCache = {}; await audit(who, 'price', { plan: b.plan, amount, made });
    // a discount code kept for this plan names the old price: it gets the new one too, or it would stop working
    let codes = 0;
    try {
      for (const d of await paddleList('/discounts?status=active&per_page=50', 6)) {
        const to = d.restrict_to || [], more = Object.keys(made).filter((k) => to.includes(ids[k]) && !to.includes(made[k])).map((k) => made[k]);
        if (more.length) { await paddle('PATCH', '/discounts/' + d.id, { restrict_to: to.concat(more) }); codes++; }
      }
    } catch (e) { console.error('codes after a price change', e && e.message); return { ok: true, prices: made, codes, codesFailed: true }; }
    return { ok: true, prices: made, codes };
  },

  // Discount codes (Paddle discounts, typed in the program before paying)
  async '/admin/discounts'() {
    const list = await paddleList('/discounts?per_page=50&order_by=id[DESC]', 6);
    const known = await allPrices(), product = (Object.values(await prices())[0] || {}).product, our = (d) => marked(d) || (d.restrict_to || []).some((x) => known.has(x) || x === product);
    const s = await settings(), planOf = (x) => { const k = Object.keys(s.prices).find((p) => s.prices[p] === x); return k ? k.replace('Trial', '') : s.known[x] || null; };
    return { discounts: list.filter((d) => d.code && our(d)).map((d) => ({ id: d.id, code: d.code, type: d.type, amount: d.amount, currency: d.currency_code, status: d.status, used: d.times_used || 0, limit: d.usage_limit, expires: ms(d.expires_at), recur: d.recur, months: d.maximum_recurring_intervals, plans: [...new Set((d.restrict_to || []).map(planOf).filter(Boolean))], note: d.description })) };
  },
  async '/admin/discount'(b, who) {
    const code = String(b.code || '').trim().toUpperCase(); if (!/^[A-Z0-9_-]{3,32}$/.test(code)) throw new Fail('bad_code');
    const flat = b.type === 'flat', amount = String(b.amount || '');
    if (flat ? !/^\d{1,9}$/.test(amount) || Number(amount) < 1 : !/^\d{1,3}(\.\d{1,2})?$/.test(amount) || Number(amount) <= 0 || Number(amount) > 100) throw new Fail('amount');
    const d = { amount, type: flat ? 'flat' : 'percentage', code, description: String(b.note || code).slice(0, 200), enabled_for_checkout: true, recur: !!b.recur, custom_data: { app: cfg.app } };
    const now = Object.values(await prices())[0]; if (!now) throw new Fail('plan');
    if (flat) d.currency_code = now.currency;
    if (b.recur && Number(b.months) > 0) d.maximum_recurring_intervals = Math.min(120, Math.floor(Number(b.months)));
    if (Number(b.limit) > 0) d.usage_limit = Math.floor(Number(b.limit));
    if (Number(b.expires) > Date.now()) d.expires_at = iso(Number(b.expires));
    const plans = (Array.isArray(b.plans) ? b.plans : []).filter((p) => PLANS.includes(p));
    // every code is tied to our product (or to some of its plans), so it never works for another product of the account
    const ids = (await settings()).prices;
    d.restrict_to = plans.length && plans.length < PLANS.length ? [].concat(...plans.map((p) => priceKeys(p, ids).map((k) => ids[k]))) : [now.product];
    const made = await paddle('POST', '/discounts', d); await audit(who, 'discount', { code, id: made.id });
    return { ok: true, id: made.id };
  },
  async '/admin/discount/off'(b, who) {
    if (!/^dsc_\w+$/.test(String(b.id || ''))) throw new Fail('id');
    if (!(await adminRoutes['/admin/discounts']()).discounts.some((d) => d.id === b.id)) throw new Fail('id', 404); // only our codes can be stopped here
    await paddle('PATCH', '/discounts/' + b.id, { status: 'archived' }); await audit(who, 'discount_off', { id: b.id });
    return { ok: true };
  },

  // Gift codes: Pro for some days (or for life) with no payment, typed in the program
  async '/admin/gifts'() {
    const r = await db.collection('gifts').orderBy('createdAt', 'desc').limit(500).get();
    return { gifts: r.docs.map((x) => Object.assign({ code: x.id }, x.data())) };
  },
  async '/admin/gift'(b, who) {
    const days = Math.floor(Number(b.days) || 0), uses = Math.floor(Number(b.uses) || 1), count = Math.floor(Number(b.count) || 1);
    if (days < 0 || days > 3650 || uses < 1 || uses > 100000 || count < 1 || count > 200) throw new Fail('gift');
    const custom = String(b.code || '').trim().toUpperCase();
    if (custom && (count !== 1 || !/^[A-Z0-9-]{4,40}$/.test(custom))) throw new Fail('bad_code');
    const base = { days, maxUses: uses, uses: 0, expiresAt: Number(b.expires) > Date.now() ? Number(b.expires) : 0, note: String(b.note || '').slice(0, 200), active: true, createdAt: Date.now(), by: who.email || who.uid };
    const codes = [];
    for (let i = 0, tries = 0; i < count && tries < count * 3; tries++) {
      let code = custom;
      if (!code) { const r = crypto.randomBytes(10); code = 'GIFT-'; for (let k = 0; k < 10; k++) code += ABC[r[k] & 31] + (k === 4 ? '-' : ''); }
      try { await db.collection('gifts').doc(code).create(base); codes.push(code); i++; } catch (e) { if (custom) throw new Fail('code_taken', 409); }
    }
    await audit(who, 'gift', { days, uses, count: codes.length });
    return { ok: true, codes };
  },
  async '/admin/gift/off'(b, who) {
    const code = String(b.code || '').toUpperCase(); const g = db.collection('gifts').doc(code);
    if (!(await g.get()).exists) throw new Fail('bad_code', 404);
    await g.set({ active: false }, { merge: true }); await audit(who, 'gift_off', { code });
    return { ok: true };
  },

  // The PIN: choosing the first one, or changing it
  async '/admin/pin'(b, who) {
    const p = String(b.newPin || '');
    if (!/^[0-9]{4,8}$/.test(p) || /^(\d)\1+$/.test(p) || '0123456789'.includes(p)) throw new Fail('pin_new'); // 1111 and 1234 are the first ones anyone tries
    const salt = crypto.randomBytes(16).toString('hex');
    await db.collection('config').doc('adminPin').set({ hash: pinHash(p, salt), salt, fails: 0, lockedUntil: 0, changedAt: Date.now() }, { merge: true });
    await audit(who, 'pin', {}); return { ok: true };
  },
  // What was changed from the dashboard, newest first
  async '/admin/log'() {
    const r = await db.collection('adminLog').orderBy('at', 'desc').limit(100).get();
    return { log: r.docs.map((x) => x.data()) };
  },
  async '/admin/reports'() {
    const r = await db.collection('reports').orderBy('at', 'desc').limit(100).get();
    return { mail: !!String(process.env.RESEND_API_KEY || '').trim(), reports: r.docs.map((x) => { const d = Object.assign({ id: x.id }, x.data()); delete d.log; return d; }) }; // reports of 1.0.1 and older had the app's log
  },
  async '/admin/report/done'(b, who) {
    const id = String(b.id || ''); if (!/^[A-Za-z0-9]{1,40}$/.test(id)) throw new Fail('id');
    await db.collection('reports').doc(id).update({ done: true }); await audit(who, 'report_done', { id });
    return { ok: true };
  },
  async '/admin/announce'() {
    const [d, s] = (await Promise.all(['announce', 'startup'].map((n) => db.collection('config').doc(n).get()))).map((x) => x.data());
    return Object.assign({ on: false }, d, { offer: !s || s.offer !== false });
  },
  async '/admin/startup/save'(b, who) {
    if (typeof b.offer !== 'boolean') throw new Fail('bad_request');
    await db.collection('config').doc('startup').set({ offer: b.offer, at: Date.now() }); await audit(who, 'startup', { offer: b.offer });
    return { ok: true, offer: b.offer };
  },
  async '/admin/announce/save'(b, who) {
    const img = String(b.img || ''), text = String(b.text || '').slice(0, 500);
    if (img.length > 900000) throw new Fail('too_big', 413);
    if (img && !/^data:image\/(jpeg|png);base64,[A-Za-z0-9+/=]+$/.test(img)) throw new Fail('img');
    const id = String(Date.now());
    await db.collection('config').doc('announce').set({ on: !!b.on, img, text, id }); await audit(who, 'announce', { on: !!b.on, text, img: img.length });
    return { ok: true, id };
  }
};
const strip = (u) => { const c = Object.assign({}, u); delete c.storeKey; c.pro = isPro(u, Date.now()); return c; };

// ---------- the one function ----------
// One request in, one answer out: { status, body }. `path` is the route (/status, /paddle, /admin/users ...),
// `header(name)` reads a request header, `raw` is the body exactly as it came (Paddle signs those bytes).
// Webhooks are taken only from Paddle's own addresses, read from Paddle (GET /ips) and kept for an hour: the list can change
let ipList = null, ipAt = 0;
async function paddleIps() {
  if (ipList && Date.now() - ipAt < 3600000) return ipList;
  try { const r = await fetch(PADDLE + '/ips'), j = await r.json(), l = (j && j.data && j.data.ipv4_cidrs) || []; if (l.length) { ipList = l; ipAt = Date.now(); } }
  catch (e) { console.error('paddle ips', e && e.message); }
  return ipList || [];
}
function ipNum(ip) { const p = String(ip).split('.'); if (p.length !== 4 || p.some(x => !/^[0-9]{1,3}$/.test(x) || +x > 255)) return -1; return p.reduce((a, x) => a * 256 + +x, 0); }
function inCidr(ip, cidr) { const [base, bits] = String(cidr).split('/'), a = ipNum(ip), b = ipNum(base), span = 2 ** (32 - Number(bits || 32)); return a >= 0 && b >= 0 && Math.floor(a / span) === Math.floor(b / span); }
async function fromPaddle(header) {
  const ip = String(header('x-nf-client-connection-ip') || '').trim().replace(/^::ffff:/, '');
  const list = await paddleIps(); if (!list.length) throw new Fail('ips', 503); // cannot check now: Paddle sends it again later
  return list.some(c => inCidr(ip, c));
}

async function handle({ method, path, header, raw }) {
  try {
    if (method !== 'POST') throw new Fail('method', 405);
    path = String(path || '').replace(/\/+$/, '');
    let body = {}; try { body = raw ? JSON.parse(raw) : {}; } catch (e) { throw new Fail('json'); }
    if (!body || typeof body !== 'object') body = {};
    const req = { get: header, rawBody: Buffer.from(raw || '', 'utf8'), body };
    if (path === '/paddle') {
      if (!(await fromPaddle(header))) { console.warn('paddle news refused: not from an address of Paddle'); throw new Fail('source', 403); }
      if (!paddleSigned(req)) { console.warn('paddle news refused: wrong signature. PADDLE_WEBHOOK_SECRET must be the secret key of this destination'); throw new Fail('signature', 401); }
      const e = body, ev = db.collection('events').doc(String(e.event_id));
      if ((await ev.get()).exists) return { status: 200, body: { ok: true, again: true } }; // Paddle sent it twice: done already
      const t = String(e.event_type || '');
      if (t.startsWith('subscription.')) await onSubscription(e.data);
      else if (t === 'transaction.completed') await onTransaction(e.data);
      else if (t.startsWith('adjustment.')) await onAdjustment(e.data);
      await ev.set({ type: t, at: Date.now() });                                    // only once it worked: a failure makes Paddle send it again
      return { status: 200, body: { ok: true } };
    }
    if (adminRoutes[path]) {
      const who = await admin(req);
      if (PIN_ACTIONS.has(path)) await checkPin(body.pin, path); delete body.pin; // the PIN never reaches a route, or the log
      return { status: 200, body: await adminRoutes[path](body, who) }; }
    if (!routes[path]) throw new Fail('route', 404);
    return { status: 200, body: await routes[path](body, req) };
  } catch (e) {
    if (e instanceof Fail) return { status: e.status, body: { error: e.code, ...e.more } };
    console.error(e); return { status: 500, body: { error: 'server' } };
  }
}

exports.handle = handle;
// for tests
exports._test = { forget: () => asked.clear(), makeSession, proIdOf, isPro, refundUntil, planOfPrice, inCidr, verifyIdentity };
