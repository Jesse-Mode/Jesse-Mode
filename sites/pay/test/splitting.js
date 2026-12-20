// One Sound: 10 sounds of at most 5 minutes for every Pro account, again after 30 days
'use strict';
const { data, net, ok, post, dev, run, session } = require('./fakes.js');
const DAY = 86400000, frame = Buffer.alloc(192); frame.set([0xff, 0xfb, 0x54, 0]); // MP3, 64 kbps, 48 kHz: 24 ms
const sound = (sec) => Buffer.concat(Array(Math.round(sec / 0.024)).fill(frame)).toString('base64');
const pro = (u) => { data['users/' + u] = { plan: 'lifetime', status: 'active' }; };
let m = 0; const now = Date.now; // every request a minute later: the brake against floods is not what is tested here
const ask = (path, u, x) => { m++; Date.now = () => now() + m * 60000; return post(path, Object.assign({ session: session(u), device: dev('a') }, x)); };
const start = (u, sec, next) => ask('/split/start', u, { audio: sound(sec), next });
const used = (u) => (data['splitUse/' + u] || {}).n || 0;

run(async () => {
  for (const u of ['u', 'v', 'w', 'x']) pro(u);
  ok((await start('nobody', 5)).body.error === 'pro', 'only Pro can split');
  const one = await start('u', 60); ok(one.status === 200 && one.body.left === 9 && one.body.of === 10 && one.body.days === 30, 'the first sound: 9 of 10 left');
  ok((await ask('/split/status', 'u', { job: one.body.job })).body.state === 'done', 'and its two parts come back');
  net.split = { inside: true }; const st = await ask('/split/status', 'u', { job: one.body.job }), part = await ask('/split/file', 'u', { job: one.body.job, part: 'music' }); net.split = {};
  ok(st.body.state === 'done' && st.body.voice === '' && part.body.data === 'BAUG', 'also when the service puts them inside its answer');
  // a sound of 5 minutes in pieces
  const a = await start('u', 102), b = await start('u', 102, a.body.job), c = await start('u', 100, a.body.job);
  ok(b.status === 200 && c.status === 200 && used('u') === 2 && c.body.left === 8, 'a sound of 5 minutes in 3 pieces counts as one');
  ok((await start('u', 20, a.body.job)).body.error === 'split_size', 'but no piece more than 5 minutes');
  ok((await start('v', 20, a.body.job)).body.error === 'split_job' && (await start('u', 20, b.body.job)).body.error === 'split_job' && (await start('u', 20, 'made-up')).body.error === 'split_job', 'and no piece of a sound of another account, of a piece, or of nothing');
  ok((await start('u', 320)).body.error === 'split_size' && used('u') === 2, 'a sound longer than 5 minutes is refused and does not count');
  ok((await ask('/split/start', 'u', { audio: Buffer.alloc(5000, 1).toString('base64') })).body.error === 'split_format', 'nor does something that is not an MP3');
  // the service refuses, or gives up: it does not count
  net.split = { refuse: true }; const no = await start('u', 30); ok(no.body.error === 'split_billing' && used('u') === 2, 'no credit at the service: it does not count');
  net.split = { fail: true }; const f = await start('u', 30); const s1 = await ask('/split/status', 'u', { job: f.body.job }); await ask('/split/status', 'u', { job: f.body.job });
  ok(s1.body.state === 'failed' && used('u') === 2, 'a sound the service could not split is given back, once');
  net.split = {}; const g = await start('w', 100), h = await start('w', 100, g.body.job); net.split = { fail: true }; await ask('/split/status', 'w', { job: h.body.job }); await ask('/split/status', 'w', { job: g.body.job });
  ok(used('w') === 1, 'a later piece that breaks does not make the earlier ones free');
  // the limit, and 30 days
  net.split = {}; for (let i = 0; i < 8; i++) await start('u', 10);
  const full = await start('u', 10), from = data['splitUse/u'].from;
  ok(used('u') === 10 && full.status === 429 && full.body.error === 'split_limit' && full.body.until === from + 30 * DAY && full.body.of === 10, 'the 11th is refused, and the answer says when it starts again');
  ok((await start('v', 10)).status === 200, 'another account has its own 10');
  const two = await Promise.all(Array.from({ length: 5 }, () => start('x', 10))); ok(two.every((r) => r.status === 200) && used('x') === 5, 'sounds at the same time all count');
  data['splitUse/u'].from -= 29 * DAY; ok((await start('u', 10)).status === 429, 'after 29 days: not yet');
  data['splitUse/u'].from -= 1 * DAY; const again = await start('u', 10); ok(again.status === 200 && again.body.left === 9, 'after 30 days: 10 again');
});
