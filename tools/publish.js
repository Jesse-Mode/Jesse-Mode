// Publishes one of the three websites on Netlify:  node tools/publish.js home | pay | control
// It refuses to publish with something missing in services.json, with a failing server test,
// or on a Netlify site other than the one written in services.json (the old program's sites may be in another account).
//   --check   does every check and publishes nothing
'use strict';
const fs = require('fs'), path = require('path'), { spawnSync } = require('child_process');
const root = path.join(__dirname, '..'), part = process.argv[2], dir = path.join(root, 'sites', String(part)), check = process.argv.includes('--check');
if (!['home', 'pay', 'control'].includes(part)) { console.error('node tools/publish.js home | pay | control'); process.exit(1); }
const stop = (m) => { console.error('\nNot published: ' + m); process.exit(1); };
const node = (args, cwd, quiet) => spawnSync(process.execPath, args, { cwd, encoding: 'utf8', stdio: quiet ? 'pipe' : 'inherit' });

if (node([path.join(__dirname, 'links.js'), '--need', part], root).status) stop('services.json is not complete.');
if (part === 'pay') {
  if (!fs.existsSync(path.join(dir, 'node_modules'))) stop('run  npm ci  in sites/pay first.');
  if (node(['test/run.js'], dir).status) stop('a server test failed.');
}

const cli = path.join(process.env.APPDATA || '', 'npm', 'node_modules', 'netlify-cli', 'bin', 'run.js');
if (!fs.existsSync(cli)) stop('the Netlify CLI is missing: npm install -g netlify-cli');
const state = path.join(dir, '.netlify', 'state.json');
let id = ''; try { id = JSON.parse(fs.readFileSync(state, 'utf8')).siteId || ''; } catch (e) { }
if (!id) stop('this folder is not linked to a Netlify site yet. In sites/' + part + ' run:  netlify link');
const r = node([cli, 'api', 'getSite', '--data', JSON.stringify({ site_id: id })], dir, true);
let site = null; try { site = JSON.parse(r.stdout); } catch (e) { }
if (!site || !site.id) stop('Netlify did not answer for this site. Are you signed in to the new account?  netlify login');
const want = JSON.parse(fs.readFileSync(path.join(root, 'services.json'), 'utf8').replace(/^\uFEFF/, '')).sites[part], host = new URL(want).host;
const mine = [site.ssl_url, site.url, 'https://' + site.default_domain, 'https://' + site.custom_domain, 'https://' + site.name + '.netlify.app'].concat((site.domain_aliases || []).map((d) => 'https://' + d));
if (!mine.some((u) => { try { return new URL(u).host === host; } catch (e) { return false; } })) stop('the linked Netlify site is ' + (site.ssl_url || site.name) + ', but services.json says ' + want);

if (check) { console.log('\nReady to publish: ' + want); process.exit(0); }
process.exit(node([cli, 'deploy', '--prod', '--site', id], dir).status || 0);
