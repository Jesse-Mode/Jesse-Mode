// Puts the server's secrets on Netlify from the files in keys, without them passing through a shell
// (Windows PowerShell breaks the quotes inside JSON). Run from this folder: node set-secrets.js
// Optional: node set-secrets.js NAME   sets only that one. PADDLE_API_KEY and PADDLE_WEBHOOK_SECRET are typed by hand.
'use strict';
const fs = require('fs'), path = require('path'), { spawnSync } = require('child_process');
const keys = path.join(__dirname, '..', '..', 'keys');
const cli = path.join(process.env.APPDATA, 'npm', 'node_modules', 'netlify-cli', 'bin', 'run.js');

const read = (f) => { const p = path.join(keys, f); return fs.existsSync(p) ? fs.readFileSync(p, 'utf8').trim() : null; };
const json = (s) => (s ? JSON.stringify(JSON.parse(s)) : null); // one line, and it must be valid JSON
const secrets = {
  LICENCE_KEY: () => json(read('pro-private.jwk.json')),
  APP_SECRET: () => read('pro-app-secret.txt'),
  FIREBASE_SERVICE_ACCOUNT: () => json(read('firebase-service-account.json')),
  MS_CLIENT_SECRET: () => process.env.MS_CLIENT_SECRET || 'none'
};

function set(name, value, secret) {
  const args = [cli, 'env:set', name, value];
  if (secret) args.push('--secret', '--context', 'production', 'deploy-preview', 'branch-deploy');
  const r = spawnSync(process.execPath, args, { cwd: __dirname, encoding: 'utf8' });
  return r.status === 0;
}

// First prove that a value with quotes arrives whole (a plain, readable test variable, deleted afterwards)
const probe = '{"a":"b c","d":[1,2]}';
if (!set('JESSE_QUOTE_TEST', probe, false)) { console.error('netlify env:set failed (is this folder linked? run: netlify link)'); process.exit(1); }
const back = spawnSync(process.execPath, [cli, 'env:get', 'JESSE_QUOTE_TEST'], { cwd: __dirname, encoding: 'utf8' }).stdout.trim();
spawnSync(process.execPath, [cli, 'env:unset', 'JESSE_QUOTE_TEST'], { cwd: __dirname, encoding: 'utf8' });
if (back !== probe) { console.error('values do not arrive whole, stopping'); process.exit(1); }
console.log('quote test: ok');

const only = process.argv[2];
for (const [name, get] of Object.entries(secrets)) {
  if (only && only !== name) continue;
  let v; try { v = get(); } catch (e) { console.log(name + ': the file is not valid JSON, skipped'); continue; }
  if (!v) { console.log(name + ': file not found in keys, skipped'); continue; }
  console.log(name + ': ' + (set(name, v, true) ? 'set' : 'FAILED'));
}
