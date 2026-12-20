// services.json and what is made from it
'use strict';
const { check, needs, fill, names } = require('../../../tools/links.js'), fs = require('fs'), path = require('path');
let bad = 0, n = 0; const ok = (c, w) => { n++; if (!c) bad++; console.log((c ? 'PASS ' : 'FAIL ') + w); };
const shop = () => ({ clientToken: '', monthly: '', yearly: '', lifetime: '' });
const blank = () => ({ maker: 'M', support: 'a@b.com', github: '', sites: { home: '', pay: '', control: '' }, firebase: { apiKey: '', projectId: '', database: '(default)' }, signIn: { googleClientId: '', discordId: '', microsoftId: '' }, paddle: { env: 'sandbox', sandbox: shop(), production: shop() }, shownPrices: { monthly: '4.99', yearly: '14.99', lifetime: '24.99' } });

ok(!check(blank()).wrong.length && check(blank()).missing.includes('github'), 'an empty value is only missing, not wrong');
const s = blank(); s.sites.pay = 'https://x.netlify.app/'; s.github = 'https://github.com/a/b'; s.paddle.sandbox.clientToken = 'live_abc'; s.paddle.sandbox.monthly = 'pro_1'; s.signIn.microsoftId = 'abc';
ok(check(s).wrong.length === 5, 'wrong values are caught: an address ending with /, a link for the project, a live token in the test shop, a product for a price');
ok(needs('pay', s).includes('paddle.sandbox.yearly') && !needs('pay', s).some((k) => k.includes('production')), 'publishing asks for what this shop needs');
ok(fill('<a title="{{maker}}">', { maker: '"<b>' }, 'x.html') === '<a title="&quot;&lt;b>">', 'a value cannot break out of the page');
let threw = false; try { fill('{{nope}}', {}, 'x.html'); } catch (e) { threw = true; } ok(threw, 'an unknown name in a page stops the build');
ok(names(blank(), '1.00').download === '#download', 'no broken download link before GitHub is linked');

const sites = path.join(__dirname, '..', '..'), left = [], text = (f) => fs.readFileSync(f, 'utf8');
const walk = (d, f) => { for (const x of fs.readdirSync(d, { withFileTypes: true })) { const p = path.join(d, x.name); if (x.isDirectory()) walk(p, f); else if (/\.(html|js|css)$/.test(x.name)) f(p); } };
for (const x of ['home', 'pay', 'control']) walk(path.join(sites, x, 'public'), (p) => { if (/\{\{\w+\}\}|jeff|jessestudio(?!app@)/i.test(text(p))) left.push(path.relative(sites, p)); });
ok(!left.length, 'no unfilled name and no older brand in the published pages ' + left.join(' '));
// every link and picture inside a page leads to a file that is there
const dead = [];
for (const x of ['home', 'pay', 'control']) { const pub = path.join(sites, x, 'public'); walk(pub, (p) => { if (!p.endsWith('.html')) return; for (const m of text(p).matchAll(/\s(?:href|src)="([^"#?]+)/g)) { const u = m[1]; if (/^(https?:|mailto:|data:)/.test(u)) continue; const f = u.startsWith('/') ? path.join(pub, u) : path.join(path.dirname(p), u); if (!fs.existsSync(u.endsWith('/') ? path.join(f, 'index.html') : f)) dead.push(path.relative(sites, p) + ' -> ' + u); } }); }
ok(!dead.length, 'every link inside the sites leads somewhere ' + dead.join(', '));
// a secret the server asks for under a name nobody was told about would only fail once it is live
const code = text(path.join(sites, 'pay', 'core.js')), told = text(path.join(sites, 'pay', 'README.md')), lines = code.split('\n').filter((l) => /defineSecret\(/.test(l) && !/^function/.test(l));
const untold = lines.flatMap((l) => l.match(/\b[A-Z][A-Z0-9]*(?:_[A-Z0-9]+)+\b/g) || []).filter((x) => !told.includes('`' + x + '`'));
ok(lines.length > 5 && !untold.length, 'every secret the server reads is named in the guide ' + untold.join(' '));
console.log(bad ? bad + ' FAILED' : n + ' passed'); process.exit(bad ? 1 : 0);
