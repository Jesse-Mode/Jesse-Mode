// Publishes the version in dist/ on GitHub:  node tools/release.js notes.md [--check]
// It makes a commit outside main that holds the installer and its signature, tags it v<version> and pushes only the tag.
// .github/workflows/release.yml then makes the release from it. Nothing on this computer's branch changes.
'use strict';
const fs = require('fs'), os = require('os'), path = require('path'), crypto = require('crypto'), { execFileSync } = require('child_process');
const root = path.join(__dirname, '..'), notes = process.argv[2], check = process.argv.includes('--check');
const stop = (m) => { console.error('\nNot released: ' + m); process.exit(1); };
const index = path.join(os.tmpdir(), 'jesse-release-index-' + process.pid);
const git = (args, env) => execFileSync('git', args, { cwd: root, encoding: 'utf8', stdio: ['ignore', 'pipe', 'inherit'], env: Object.assign({}, process.env, env) }).trim();
if (!notes || !fs.existsSync(notes)) stop('write what is new in a file first: node tools/release.js notes.md');

const v = /AssemblyVersion\("(\d+\.\d+\.\d+)/.exec(fs.readFileSync(path.join(root, 'src', 'Program.cs'), 'utf8'))[1], tag = 'v' + v;
const exe = path.join(root, 'dist', 'JesseMode-Setup.exe'), sig = exe + '.sig';
if (!fs.existsSync(exe) || !fs.existsSync(sig)) stop('build first: .\\build.ps1');
// the installer must be this version, and its signature must be the one every installed copy checks
if (!fs.readFileSync(exe).includes(Buffer.from(v + '.0', 'utf16le'))) stop('the installer in dist is not version ' + v + '. Build again.');
if (git(['status', '--porcelain'])) stop('commit your changes first.');
git(['fetch', 'origin', '--tags', '--quiet']);
if (git(['rev-parse', 'HEAD']) !== git(['rev-parse', 'origin/main'])) stop('push main first.');
if (git(['tag', '-l', tag])) stop(tag + ' exists already. Raise the version in src/Program.cs.');
if (check) { console.log('Ready to release ' + tag + ', sha256 ' + crypto.createHash('sha256').update(fs.readFileSync(exe)).digest('hex')); process.exit(0); }

const env = { GIT_INDEX_FILE: index };
try {
  git(['read-tree', 'HEAD'], env);
  for (const [name, file] of [['JesseMode-Setup.exe', exe], ['JesseMode-Setup.exe.sig', sig], ['notes.md', path.resolve(notes)]])
    git(['update-index', '--add', '--cacheinfo', '100644,' + git(['hash-object', '-w', '--no-filters', file]) + ',release/' + name], env);
  git(['tag', tag, git(['commit-tree', git(['write-tree'], env), '-p', 'HEAD', '-m', 'Release ' + v])]);
} finally { fs.rmSync(index, { force: true }); }
git(['push', 'origin', 'refs/tags/' + tag]);
console.log('Pushed ' + tag + '. The release appears on GitHub in about a minute.');
