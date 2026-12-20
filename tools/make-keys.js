// Makes the keys of this program in keys/, each one only if it is not there yet. Never replaces one.
//   update-private.xml  signs every installer   | update-public.xml  is built into the program, which runs only updates signed with the first
//   pro-private.jwk.json signs Pro licences      | pro-public.xml     is built into the program, which accepts only licences signed with the first
//   pro-app-secret.txt  signs the sign-in sessions on the server
// The private ones stay in keys/ (git ignores them) and, for the last two kinds, on Netlify. Nothing here is printed.
'use strict';
const fs = require('fs'), path = require('path'), crypto = require('crypto');
const dir = path.join(__dirname, '..', 'keys'), at = (f) => path.join(dir, f), has = (f) => fs.existsSync(at(f));
fs.mkdirSync(dir, { recursive: true });
const put = (f, s) => { fs.writeFileSync(at(f), s, { flag: 'wx' }); console.log('made keys/' + f); };
const pair = () => crypto.generateKeyPairSync('rsa', { modulusLength: 3072 }).privateKey.export({ format: 'jwk' });
// the XML that .NET reads: every part at its full length
function xml(j, secret) {
  const n = Buffer.from(j.n, 'base64url').length, b = (v, len) => { const x = Buffer.from(v, 'base64url'); return Buffer.concat([Buffer.alloc(Math.max(0, (len || x.length) - x.length)), x]).toString('base64'); };
  const tag = (k, v, len) => '<' + k + '>' + b(v, len) + '</' + k + '>';
  return '<RSAKeyValue>' + tag('Modulus', j.n) + tag('Exponent', j.e) + (secret ? tag('P', j.p, n / 2) + tag('Q', j.q, n / 2) + tag('DP', j.dp, n / 2) + tag('DQ', j.dq, n / 2) + tag('InverseQ', j.qi, n / 2) + tag('D', j.d, n) : '') + '</RSAKeyValue>';
}
// A public key without its private half cannot sign anything: say so instead of making a pair that does not match
function both(secret, open, make) {
  if (has(secret) && has(open)) return;
  if (has(secret) !== has(open)) { console.error('keys/' + (has(secret) ? open : secret) + ' is missing. Put back your copy of it: a new one would not match ' + (has(secret) ? secret : open) + '.'); process.exit(1); }
  make();
}
both('update-private.xml', 'update-public.xml', () => { const j = pair(); put('update-private.xml', xml(j, true)); put('update-public.xml', xml(j)); });
both('pro-private.jwk.json', 'pro-public.xml', () => { const j = pair(); put('pro-private.jwk.json', JSON.stringify(j)); put('pro-public.xml', xml(j)); });
if (!has('pro-app-secret.txt')) put('pro-app-secret.txt', crypto.randomBytes(48).toString('base64url'));
