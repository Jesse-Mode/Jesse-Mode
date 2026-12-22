// All the server tests:  npm test   (tools/publish.js runs them before every publish)
'use strict';
const { spawn } = require('child_process'), path = require('path');
const files = ['payments', 'splitting', 'support', 'library', 'signin', 'control', 'links']; let bad = 0, left = files.length;
for (const f of files) {
  let out = ''; const p = spawn(process.execPath, [path.join(__dirname, f + '.js')]);
  for (const s of [p.stdout, p.stderr]) s.on('data', (d) => { out += d; });
  p.on('close', (c) => { if (c) bad++; console.log('== ' + f + (c ? ': FAILED' : '') + '\n' + out.trim()); if (!--left) { console.log(bad ? bad + ' FILES FAILED' : 'ALL OK'); process.exit(bad ? 1 : 0); } });
}
