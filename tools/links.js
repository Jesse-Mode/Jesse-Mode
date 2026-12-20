// Reads services.json (the one place for every public address and id), checks it, and writes what each part needs:
//   build/links/      for the program: Links.cs, discord.txt, microsoft.txt, firebase.json, pro.json (build.ps1 builds them in)
//   sites/*/public/   the three websites, ready to publish ({{names}} in the pages are filled in here)
//   sites/pay/links.json  for the server
// Usage: node tools/links.js            says what is still missing, and builds everything anyway
//        node tools/links.js --need pay  stops when something this part needs is missing (used before publishing)
'use strict';
const fs = require('fs'), path = require('path');
const root = path.join(__dirname, '..'), at = (...p) => path.join(root, ...p);

const MARK = '<rect class="logo-bg" x="8" y="8" width="1008" height="1008" rx="240"/><path class="logo-j" d="M498,197 L792,197 C804,197 811,206 808,218 L727,603 C697,741 575,835 420,835 C294,835 223,771 223,668 C223,649 225,630 229,613 C233,601 242,592 255,592 L422,592 C434,592 441,600 439,611 C435,638 439,650 465,650 C488,650 501,636 508,604 L553,390 L457,390 C446,390 439,381 441,369 L473,217 C476,206 486,197 498,197 Z"/>';
const site = /^https:\/\/[a-z0-9.-]+\.[a-z]{2,}$/;
// what each value must look like. A wrong one is an error at once, an empty one is only "not linked yet"
const rules = {
  support: [/^[^\s@<>"]+@[^\s@<>"]+\.[a-z]{2,}$/i, 'an email address'],
  github: [/^[A-Za-z0-9-]+\/[A-Za-z0-9._-]+$/, 'owner/repository'],
  'sites.home': [site, 'https://… without a / at the end'], 'sites.pay': [site, 'https://… without a / at the end'], 'sites.control': [site, 'https://… without a / at the end'],
  'firebase.apiKey': [/^[\w-]{20,60}$/, 'the Web API key'], 'firebase.projectId': [/^[a-z0-9-]{4,40}$/, 'the project id'], 'firebase.database': [/^(\(default\)|[a-z][a-z0-9-]{2,62})$/, '(default) or the database name'],
  'signIn.googleClientId': [/^[\w-]+\.apps\.googleusercontent\.com$/, '….apps.googleusercontent.com'], 'signIn.discordId': [/^\d{17,20}$/, 'the 17 to 20 digit application id'],
  'signIn.microsoftId': [/^[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}$/i, 'the Application (client) ID'],
  'paddle.env': [/^(sandbox|production)$/, 'sandbox or production']
};
for (const e of ['sandbox', 'production']) {
  rules['paddle.' + e + '.clientToken'] = [e === 'sandbox' ? /^test_\w+$/ : /^live_\w+$/, (e === 'sandbox' ? 'test_' : 'live_') + '… (a client-side token)'];
  for (const p of ['monthly', 'yearly', 'lifetime']) rules['paddle.' + e + '.' + p] = [/^pri_\w+$/, 'pri_…'];
}
for (const p of ['monthly', 'yearly', 'lifetime']) rules['shownPrices.' + p] = [/^\d{1,5}(\.\d{2})?$/, 'a number like 4.99'];

const get = (o, k) => k.split('.').reduce((x, p) => (x == null ? x : x[p]), o);
function read(file) {
  const s = JSON.parse(fs.readFileSync(file, 'utf8').replace(/^\uFEFF/, ''));
  for (const k of Object.keys(rules)) { const p = k.split('.'), last = p.pop(), o = p.reduce((x, q) => (x[q] = x[q] || {}), s); o[last] = String(o[last] == null ? '' : o[last]).trim(); }
  return s;
}
function check(s) {
  const wrong = [], missing = [];
  for (const [k, [re, want]] of Object.entries(rules)) { const v = get(s, k); if (!v) missing.push(k); else if (!re.test(v)) wrong.push(k + ': «' + v + '» should be ' + want); }
  return { wrong, missing };
}
// what must be filled in before each part can be published
function needs(part, s) {
  const pay = ['clientToken', 'monthly', 'yearly', 'lifetime'].map((k) => 'paddle.' + s.paddle.env + '.' + k), fb = ['firebase.apiKey', 'firebase.projectId'];
  return { home: ['support', 'github', 'sites.home', 'sites.pay'], pay: ['support', 'github', 'sites.home', 'sites.pay', 'signIn.googleClientId', 'signIn.discordId', 'signIn.microsoftId', 'firebase.projectId', ...pay],
    control: ['sites.home', 'sites.pay', ...fb], app: ['support', 'github', 'sites.home', 'sites.pay', 'signIn.googleClientId', 'signIn.discordId', 'signIn.microsoftId', ...fb] }[part];
}

function names(s, version) {
  const repo = s.github ? 'https://github.com/' + s.github : '', env = s.paddle[s.paddle.env] || {};
  return {
    maker: s.maker || 'Jesse Mode', support: s.support, home: s.sites.home, pay: s.sites.pay, control: s.sites.control, repo: repo || '#', releases: repo ? repo + '/releases/latest' : '#',
    download: repo ? repo + '/releases/latest/download/JesseMode-Setup.exe' : '#download', version, mark: MARK,
    monthly: s.shownPrices.monthly, yearly: s.shownPrices.yearly, lifetime: s.shownPrices.lifetime,
    api: s.sites.pay ? s.sites.pay + '/api' : '', paddleEnv: s.paddle.env, paddleToken: env.clientToken || '',
    fbKey: s.firebase.apiKey, fbProject: s.firebase.projectId, fbDatabase: s.firebase.database || '(default)'
  };
}
const html = (v) => String(v).replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/"/g, '&quot;');
// {{name}} in a page becomes its value. An unknown name is a mistake, not an empty text.
function fill(text, n, file) {
  return text.replace(/\{\{(\w+)\}\}/g, (_, k) => { if (!(k in n)) throw new Error(file + ': unknown {{' + k + '}}'); return k === 'mark' ? n[k] : /\.js$/.test(file) ? JSON.stringify(n[k]).slice(1, -1) : html(n[k]); });
}
function pages(from, to, n) {
  for (const f of fs.readdirSync(from, { withFileTypes: true })) {
    const a = path.join(from, f.name), b = path.join(to, f.name);
    if (f.isDirectory()) { pages(a, b, n); continue; }
    fs.mkdirSync(to, { recursive: true });
    if (/\.(html|js|css|txt|xml)$/.test(f.name)) fs.writeFileSync(b, fill(fs.readFileSync(a, 'utf8'), n, f.name)); else fs.copyFileSync(a, b);
  }
}
const cs = (v) => '"' + String(v).replace(/\\/g, '\\\\').replace(/"/g, '\\"') + '"';
function programFiles(s) {
  const out = at('build', 'links'); fs.rmSync(out, { recursive: true, force: true }); fs.mkdirSync(out, { recursive: true });
  fs.writeFileSync(path.join(out, 'Links.cs'), '// Written by tools/links.js from services.json: do not edit\nnamespace JesseMode\n{\n    static class Links\n    {\n        public static readonly string Site = ' + cs(s.sites.home) + ', Repo = ' + cs(s.github) + ', Mail = ' + cs(s.support) + ';\n    }\n}\n');
  const put = (f, v) => v && fs.writeFileSync(path.join(out, f), v);
  put('discord.txt', s.signIn.discordId); put('microsoft.txt', s.signIn.microsoftId);
  put('firebase.json', s.firebase.apiKey && s.firebase.projectId && JSON.stringify({ apiKey: s.firebase.apiKey, projectId: s.firebase.projectId, database: s.firebase.database || '(default)' }));
  put('pro.json', s.sites.pay && JSON.stringify({ api: s.sites.pay + '/api' }));
}
function websites(s, version) {
  const n = names(s, version), home = at('sites', 'home', 'pages');
  for (const x of ['home', 'pay', 'control']) { const out = at('sites', x, 'public'); fs.rmSync(out, { recursive: true, force: true }); pages(at('sites', x, 'pages'), out, n); }
  // the same look, logo and legal pages on all three: kept once, in sites/home/pages
  for (const [x, l] of [['pay', ['style.css', 'logo.png', 'prices.js', 'privacy.html', 'terms.html', 'refund.html']], ['control', ['style.css', 'logo.png']]])
    for (const f of l) { const b = at('sites', x, 'public', f); if (/\.(html|js)$/.test(f)) fs.writeFileSync(b, fill(fs.readFileSync(path.join(home, f), 'utf8'), n, f)); else fs.copyFileSync(path.join(home, f), b); }
  const ids = (e) => { const { monthly, yearly, lifetime } = s.paddle[e]; return { monthly, yearly, lifetime }; };
  fs.writeFileSync(at('sites', 'pay', 'links.json'), JSON.stringify({ support: s.support, pay: s.sites.pay, firebase: { database: s.firebase.database || '(default)' }, signIn: s.signIn, paddle: { env: s.paddle.env, sandbox: ids('sandbox'), production: ids('production') } }, null, 2) + '\n');
}

function main() {
  const file = at('services.json'), s = read(file);
  // the Google client file of the program already holds the client id: no need to copy it by hand
  const g = at('keys', 'google.json');
  if (fs.existsSync(g)) {
    let id = ''; try { id = JSON.parse(fs.readFileSync(g, 'utf8').replace(/^\uFEFF/, '')).installed.client_id; } catch (e) { console.error('keys/google.json is not the JSON of a «Desktop app» client'); process.exit(1); }
    if (id !== s.signIn.googleClientId) { s.signIn.googleClientId = id; const raw = JSON.parse(fs.readFileSync(file, 'utf8').replace(/^\uFEFF/, '')); raw.signIn = Object.assign({}, raw.signIn, { googleClientId: id }); fs.writeFileSync(file, JSON.stringify(raw, null, 2) + '\n'); console.log('googleClientId taken from keys/google.json'); }
  }
  const { wrong, missing } = check(s);
  if (wrong.length) { console.error('services.json:\n  ' + wrong.join('\n  ')); process.exit(1); }
  const i = process.argv.indexOf('--need'), part = i > 0 ? process.argv[i + 1] : null;
  if (part) { const list = needs(part, s); if (!list) { console.error('--need home | pay | control | app'); process.exit(1); } const m = list.filter((k) => missing.includes(k)); if (m.length) { console.error('services.json: fill these in first (' + part + '):\n  ' + m.join('\n  ')); process.exit(1); } }
  const version = /AssemblyVersion\("(\d+)\.(\d+)\.(\d+)/.exec(fs.readFileSync(at('src', 'Program.cs'), 'utf8')), v = +version[3] ? version.slice(1, 4).join('.') : +version[2] ? version[1] + '.' + version[2] : version[1] + '.00';
  programFiles(s); websites(s, v);
  const other = s.paddle.env === 'sandbox' ? 'production' : 'sandbox', left = missing.filter((k) => !k.startsWith('paddle.' + other + '.'));
  console.log('links written' + (left.length ? '. Not linked yet: ' + left.join(', ') : ''));
}
if (require.main === module) main();
module.exports = { check, needs, names, fill, rules };
