// The real server (core.js) with everything outside it replaced by fakes: Firestore, Paddle, Resend, Google, Discord, Microsoft.
// Nothing leaves this computer, and no real key is read.
'use strict';
const Module = require('module'), crypto = require('crypto');
const data = {}, calls = [], mails = [], net = { mailFails: false, discord: {}, google: {}, msKeys: [] };
let auto = 0;
const INC = (n) => ({ __inc: n });
function merge(old, v) { const o = Object.assign({}, old); for (const k of Object.keys(v)) o[k] = v[k] && v[k].__inc !== undefined ? (o[k] || 0) + v[k].__inc : v[k] && typeof v[k] === 'object' && !Array.isArray(v[k]) && !Buffer.isBuffer(v[k]) ? merge(o[k], v[k]) : v[k]; return o; }
const snap = (p) => ({ exists: p in data, id: p.split('/').pop(), ref: doc(p), data: () => data[p] });
function doc(p) {
  return {
    id: p.split('/').pop(), path: p, collection: (c) => col(p + '/' + c), get: async () => snap(p),
    set: async (v, o) => { data[p] = merge(o && o.merge ? data[p] : {}, v); },
    update: async (v) => { if (!(p in data)) throw new Error('no doc ' + p); data[p] = merge(data[p], v); },
    create: async (v) => { if (p in data) throw new Error('already there'); data[p] = merge({}, v); }
  };
}
function query(c, f) {
  const get = async () => { const d = f(Object.keys(data).filter((p) => p.startsWith(c + '/') && p.split('/').length === c.split('/').length + 1).map(snap)); return { docs: d, empty: !d.length, size: d.length, forEach: (x) => d.forEach(x) }; };
  return {
    get, limit: (n) => query(c, (d) => f(d).slice(0, n)), select: () => query(c, f),
    where: (k, op, v) => { if (op !== '==') throw new Error('where ' + op); return query(c, (d) => f(d).filter((x) => x.data()[k] === v)); },
    orderBy: (k, dir) => query(c, (d) => f(d).filter((x) => x.data()[k] !== undefined).sort((a, b) => (dir === 'desc' ? -1 : 1) * (a.data()[k] - b.data()[k])))
  };
}
function col(c) { return Object.assign(query(c, (d) => d), { doc: (id) => doc(c + '/' + id), add: async (v) => { const r = doc(c + '/r' + String(++auto).padStart(4, '0')); await r.set(v); return r; } }); }
const store = {
  collection: col,
  // one after another, as Firestore makes them behave
  runTransaction: (f) => (store.turn = (store.turn || Promise.resolve()).catch(() => {}).then(async () => {
    const todo = [], tx = { get: (r) => r.get(), set: (r, v, o) => { todo.push(() => r.set(v, o)); }, update: (r, v) => { todo.push(() => r.update(v)); }, create: (r, v) => { todo.push(() => r.create(v)); } };
    const out = await f(tx); for (const t of todo) await t(); return out;
  }))
};

const MS = '11111111-2222-3333-4444-555555555555';
const links = {
  support: 'help@example.com', pay: 'https://pay.example.com', firebase: { database: '(default)' },
  signIn: { googleClientId: 'ours.apps.googleusercontent.com', discordId: '100000000000000001', microsoftId: MS },
  paddle: { env: 'sandbox', sandbox: { monthly: 'pri_m', yearly: 'pri_y', lifetime: 'pri_l' }, production: { monthly: '', yearly: '', lifetime: '' } }
};
const load = Module._load;
Module._load = function (r, ...x) {
  if (r === 'firebase-admin/app') return { initializeApp() {}, cert() {} };
  if (r === 'firebase-admin/firestore') return { getFirestore: () => store, FieldValue: { increment: INC } };
  if (r === 'firebase-admin/auth') return { getAuth: () => ({ verifyIdToken: async (t) => { if (t === 'owner') return { uid: 'adm', email: 'owner@example.com' }; if (t === 'reviewer') return { uid: 'rev', email: 'rev@example.com' }; throw new Error('bad'); } }) };
  if (r === './links.json') return links;
  return load.call(this, r, ...x);
};
Object.assign(process.env, { PADDLE_WEBHOOK_SECRET: 't', PADDLE_API_KEY: 't', FIREBASE_SERVICE_ACCOUNT: '{}', RESEND_API_KEY: 're_test', REPLICATE_API_TOKEN: 't', MS_CLIENT_SECRET: 'none', APP_SECRET: 'test-secret-of-32-characters-long!!' });
// a throwaway key: the licence the server answers with has to be signed with something
process.env.LICENCE_KEY = JSON.stringify(crypto.generateKeyPairSync('rsa', { modulusLength: 2048 }).privateKey.export({ format: 'jwk' }));

// Paddle, as far as the server uses it. Another product of the same seller lives here too.
const price = (id, product, amount, interval) => ({ id, product_id: product, description: id, name: id, unit_price: { amount: String(amount), currency_code: 'USD' }, tax_mode: 'account_setting', status: 'active', billing_cycle: interval ? { interval, frequency: 1 } : null });
const paddle = {
  prices: { pri_m: price('pri_m', 'pro_us', 499, 'month'), pri_y: price('pri_y', 'pro_us', 1499, 'year'), pri_l: price('pri_l', 'pro_us', 2499), pri_other: price('pri_other', 'pro_other', 900, 'month') },
  discounts: [], transactions: [], adjustments: [], subs: {}
};
function paddleAnswer(method, u, body) {
  const p = u.pathname, q = u.searchParams;
  if (p === '/ips') return { data: { ipv4_cidrs: ['10.0.0.1/32'] } };
  if (p === '/prices' && method === 'POST') { const id = 'pri_n' + ++auto; paddle.prices[id] = Object.assign({ id, status: 'active' }, body); return { data: paddle.prices[id] }; }
  if (p.startsWith('/prices/')) return { data: paddle.prices[p.slice(8)] };
  if (p === '/discounts' && method === 'GET') return { data: paddle.discounts.filter((d) => (!q.get('status') || d.status === q.get('status')) && (!q.get('code') || d.code === q.get('code'))) };
  if (p === '/discounts') { const d = Object.assign({ id: 'dsc_' + ++auto, status: 'active', times_used: 0 }, body); paddle.discounts.push(d); return { data: d }; }
  if (p.startsWith('/discounts/')) { const d = paddle.discounts.find((x) => x.id === p.slice(11)); Object.assign(d, body); return { data: d }; }
  if (p === '/transactions' && method === 'POST') return { data: { id: 'txn_' + ++auto, checkout: { url: ((body.checkout || {}).url || 'https://other-product.example.com/pay') + '?_ptxn=txn_' + auto } } };
  if (p === '/transactions') { const ids = q.get('id'), since = q.get('billed_at[GTE]'); return { data: paddle.transactions.filter((t) => (!ids || ids.split(',').includes(t.id)) && (!since || Date.parse(t.billed_at) >= Date.parse(since))) }; }
  if (p.startsWith('/subscriptions/') && method === 'GET') return { data: paddle.subs[p.slice(15)] || {} };
  if (p === '/adjustments' && method === 'GET') return { data: paddle.adjustments };
  return { data: {} };
}
const answer = (status, j) => ({ ok: status < 400, status, json: async () => j, text: async () => JSON.stringify(j) });
global.fetch = async (url, o) => {
  const u = new URL(String(url)), method = (o && o.method) || 'GET', auth = String((o && o.headers && o.headers.Authorization) || '').replace('Bearer ', '');
  if (u.host === 'api.resend.com') { mails.push({ headers: o.headers, body: JSON.parse(o.body) }); return net.mailFails ? answer(500, {}) : answer(200, { id: 'm1' }); }
  if (u.host === 'oauth2.googleapis.com') { const j = net.google[u.searchParams.get('access_token')]; return j ? answer(200, j) : answer(400, {}); }
  if (u.host === 'discord.com') { const j = u.pathname === '/api/oauth2/@me' && net.discord[auth]; return j ? answer(200, j) : answer(401, {}); }
  if (u.host === 'login.microsoftonline.com') { calls.push({ what: 'ms-keys' }); return answer(200, { keys: net.msKeys }); }
  if (u.host === 'sandbox-api.paddle.com') {
    const body = o && o.body ? JSON.parse(o.body) : null;
    if (u.pathname !== '/ips') calls.push({ method, path: u.pathname, body });
    if (net.refundPending && u.pathname === '/adjustments' && method === 'POST') return answer(409, { error: { code: 'adjustment_pending_refund_request' } });
    if (net.notApproved && method === 'POST' && u.pathname === '/transactions') return answer(400, { error: { type: 'request_error', code: 'transaction_checkout_url_domain_is_not_approved' } });
    return answer(200, paddleAnswer(method, u, body));
  }
  if (u.host === 'api.replicate.com') { // net.split: what the splitting service does now
    const say = net.split || {}; if (u.pathname === '/v1/files') return answer(200, { urls: { get: 'https://api.replicate.com/v1/files/f' } });
    const kinds = (net.kinds = net.kinds || {}); // job -> 'caption' (the speech-to-text model takes a "language" input; the splitting one does not)
    if (method === 'POST') { const id = 'jobjobjob' + ++auto; if ('language' in (JSON.parse(o.body).input || {})) kinds[id] = 'caption'; return say.refuse ? answer(402, { title: 'Insufficient credit' }) : answer(201, { id }); }
    if (kinds[u.pathname.split('/').pop()] === 'caption') { // net.caption: what the captions service does now
      const c = net.caption || {};
      return answer(200, c.fail ? { status: 'failed' } : c.working ? { status: 'processing' } : { status: 'succeeded', output: { detected_language: 'english', segments: c.segments || [{ start: 0, end: 2.5, text: ' Hello   there ' }, { start: 3, end: 3, text: 'no time' }, { start: 4, end: 6, text: '  ' }] } });
    }
    if (say.inside) return answer(200, { status: 'succeeded', output: { vocals: 'data:audio/mpeg;base64,AQID', no_vocals: 'data:audio/mpeg;base64,BAUG' } });
    return answer(200, say.fail ? { status: 'failed' } : { status: 'succeeded', output: { vocals: 'https://replicate.delivery/v', no_vocals: 'https://replicate.delivery/m' } });
  }
  throw new Error('a request to ' + u.host + ' that no test expects');
};
const core = require('../core.js');
const say = console.log.bind(console);
console.log = console.warn = console.error = () => {}; // what the server writes in its own log

let failed = 0, done = 0, n = 0;
const ok = (cond, what) => { done++; if (!cond) failed++; say((cond ? 'PASS ' : 'FAIL ') + what); };
const post = (path, body, token) => core.handle({ method: 'POST', path, raw: JSON.stringify(body || {}), header: (k) => (k.toLowerCase() === 'authorization' && token ? 'Bearer ' + token : '') });
// a webhook as Paddle sends it: from its address, with its signature
async function webhook(type, d, o) {
  o = o || {};
  const raw = JSON.stringify({ event_id: o.id || 'evt' + ++n, event_type: type, data: d }), ts = Math.floor(Date.now() / 1000) - (o.age || 0);
  const h1 = crypto.createHmac('sha256', o.secret || 't').update(ts + ':').update(raw).digest('hex');
  return core.handle({ method: 'POST', path: '/paddle', raw, header: (k) => (k.toLowerCase() === 'paddle-signature' ? 'ts=' + ts + ';h1=' + h1 : o.ip || '10.0.0.1') });
}
const dev = (c) => String(c).repeat(64).slice(0, 64);
const run = (f) => f().then(() => { say(failed ? failed + ' of ' + done + ' FAILED' : done + ' passed'); process.exit(failed ? 1 : 0); }).catch((e) => { say('FAIL ' + e.stack); process.exit(1); });
module.exports = { core, data, calls, mails, net, paddle, links, MS, ok, post, webhook, dev, run, session: (u) => core._test.makeSession(u) };
