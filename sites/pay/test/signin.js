// Signing in: only a sign-in made for Jesse Mode, by the real service, opens an account
'use strict';
const crypto = require('crypto');
const { data, calls, net, MS, ok, post, dev, run } = require('./fakes.js');
const auth = (provider, token) => post('/auth', { provider, token });
const pair = () => crypto.generateKeyPairSync('rsa', { modulusLength: 2048 }), good = pair(), bad = pair();
net.msKeys = [Object.assign(good.publicKey.export({ format: 'jwk' }), { kid: 'k1' })];
const enc = (o) => Buffer.from(JSON.stringify(o)).toString('base64url'), tid = '9188040d-6c67-4c5b-b112-36a304b66dad', now = Math.floor(Date.now() / 1000);
const claims = (x) => Object.assign({ aud: MS, iss: 'https://login.microsoftonline.com/' + tid + '/v2.0', tid, sub: 'abc', name: 'Sara', exp: now + 3600, nbf: now - 5 }, x);
function token(c, key, head) { const a = enc(Object.assign({ alg: 'RS256', kid: 'k1' }, head)) + '.' + enc(c); return a + '.' + crypto.sign('RSA-SHA256', Buffer.from(a), (key || good).privateKey).toString('base64url'); }

run(async () => {
  net.google.g1 = { sub: '77', aud: 'ours.apps.googleusercontent.com', email: 'Sara@Example.com', email_verified: 'true' };
  net.google.g2 = { sub: '77', aud: 'someone-else.apps.googleusercontent.com' };
  const r = await auth('google', 'g1');
  ok(r.status === 200 && r.body.session && /^JM-/.test(r.body.proId) && data['users/g_77'].email === 'sara@example.com', 'Google: signed in, with a Pro ID');
  const st = await post('/status', { session: r.body.session, device: dev('a') }), lic = JSON.parse(Buffer.from(st.body.licence.split('.')[0], 'base64url'));
  ok(st.status === 200 && lic.pro === false && lic.d === dev('a') && lic.u === 'g_77', 'a new account is free, and its licence names one computer');
  ok((await auth('google', 'g2')).status === 401, 'Google: a sign-in for another program is refused');

  net.discord.d1 = { application: { id: '100000000000000001' }, user: { id: '222222222222222222', username: 'sara' } };
  net.discord.d2 = { application: { id: '999999999999999999' }, user: { id: '222222222222222222' } };
  ok((await auth('discord', 'd1')).status === 200 && data['users/d_222222222222222222'].name === 'sara', 'Discord: signed in');
  ok((await auth('discord', 'd2')).status === 401, 'Discord: a sign-in for another program is refused');

  ok((await auth('microsoft', token(claims()))).status === 200 && Object.keys(data).some((k) => /^users\/m_[0-9a-f]{32}$/.test(k) && data[k].name === 'Sara'), 'Microsoft: signed in');
  const changed = token(claims()).split('.'); changed[1] = enc(claims({ sub: 'x' }));
  const wrong = {
    'a sign-in for another program': token(claims({ aud: 'ffffffff-2222-3333-4444-555555555555' })), 'a forged signature': token(claims(), bad), 'an expired sign-in': token(claims({ exp: now - 10 })),
    'another issuer': token(claims({ iss: 'https://evil.example/' + tid + '/v2.0' })), 'no signature': enc({ alg: 'none', kid: 'k1' }) + '.' + enc(claims()) + '.', 'a changed account': changed.join('.'),
    'an unknown key': token(claims(), bad, { kid: 'k9' }), 'something else': 'hello', 'nothing': ''
  };
  for (const [what, t] of Object.entries(wrong)) ok((await auth('microsoft', t)).status === 401, 'Microsoft: ' + what + ' is refused');
  ok(calls.filter((c) => c.what === 'ms-keys').length <= 2, "Microsoft's keys are read once, not for every sign-in");
  ok((await auth('myspace', 'x')).status === 401 && (await post('/nothing')).status === 404, 'an unknown service or address is refused');
});
