// One Sound: 15 sounds of at most 5 minutes for every Pro account (60 for Pro Max), again after 30 days. Clip to post: captions.
'use strict';
const { data, net, ok, post, dev, run, session } = require('./fakes.js');
const DAY = 86400000, frame = Buffer.alloc(192); frame.set([0xff, 0xfb, 0x54, 0]); // MP3, 64 kbps, 48 kHz: 24 ms
const sound = (sec) => Buffer.concat(Array(Math.round(sec / 0.024)).fill(frame)).toString('base64');
const pro = (u, plan) => { data['users/' + u] = plan === 'lifetime' ? { plan, status: 'active' } : { plan: 'monthly', status: 'active', periodEnd: Date.now() + 400 * DAY }; };
const cused = (u) => (data['captionUse/' + u + '_' + new Date().toISOString().slice(0, 10)] || {}).n || 0;
let m = 0; const now = Date.now; // every request a minute later: the brake against floods is not what is tested here
const ask = (path, u, x) => { m++; Date.now = () => now() + m * 60000; return post(path, Object.assign({ session: session(u), device: dev('a') }, x)); };
const start = (u, sec, next) => ask('/split/start', u, { audio: sound(sec), next });
const used = (u) => (data['splitUse/' + u] || {}).n || 0;

run(async () => {
  for (const u of ['u', 'v', 'w', 'x', 'z']) pro(u);
  ok((await start('nobody', 5)).body.error === 'pro', 'only Pro can split');
  const one = await start('u', 60); ok(one.status === 200 && one.body.left === 14 && one.body.of === 15 && one.body.days === 30, 'the first sound: 14 of 15 left');
  ok((await ask('/split/status', 'u', { job: one.body.job })).body.state === 'done', 'and its two parts come back');
  net.split = { inside: true }; const st = await ask('/split/status', 'u', { job: one.body.job }), part = await ask('/split/file', 'u', { job: one.body.job, part: 'music' }); net.split = {};
  ok(st.body.state === 'done' && st.body.voice === '' && part.body.data === 'BAUG', 'also when the service puts them inside its answer');
  // a sound of 5 minutes in pieces
  const a = await start('u', 102), b = await start('u', 102, a.body.job), c = await start('u', 100, a.body.job);
  ok(b.status === 200 && c.status === 200 && used('u') === 2 && c.body.left === 13, 'a sound of 5 minutes in 3 pieces counts as one');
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
  net.split = {}; for (let i = 0; i < 13; i++) await start('u', 10);
  const full = await start('u', 10), from = data['splitUse/u'].from;
  ok(used('u') === 15 && full.status === 429 && full.body.error === 'split_limit' && full.body.until === from + 30 * DAY && full.body.of === 15, 'the 16th is refused, and the answer says when it starts again');
  ok((await start('v', 10)).status === 200, 'another account has its own 15');
  const two = await Promise.all(Array.from({ length: 5 }, () => start('x', 10))); ok(two.every((r) => r.status === 200) && used('x') === 5, 'sounds at the same time all count');
  data['splitUse/u'].from -= 29 * DAY; ok((await start('u', 10)).status === 429, 'after 29 days: not yet');
  data['splitUse/u'].from -= 1 * DAY; const again = await start('u', 10); ok(again.status === 200 && again.body.left === 14, 'after 30 days: 15 again');
  // Pro Max (the one-time plan): 60
  pro('y', 'lifetime'); const mx = await start('y', 10); ok(mx.body.of === 60 && mx.body.left === 59, 'Pro Max: 60 sounds');
  for (let i = 0; i < 59; i++) await start('y', 10);
  ok(used('y') === 60 && (await start('y', 10)).status === 429, 'and the 61st is refused');

  // Clip to post: the words of a clip, written with their times
  const cap = (u, sec, x) => ask('/caption/start', u, Object.assign({ audio: sound(sec) }, x));
  ok((await cap('nobody', 5)).body.error === 'pro', 'captions: only Pro');
  const c1 = await cap('u', 60), cs = await ask('/caption/status', 'u', { job: c1.body.job });
  ok(c1.status === 200 && cs.body.state === 'done' && cs.body.lang === 'english' && cs.body.segments.length === 1 && cs.body.segments[0].t === 'Hello there' && cs.body.segments[0].s === 0 && cs.body.segments[0].e === 2.5, 'a clip of a minute: its phrases come back, cleaned, the empty ones left out');
  ok((await ask('/caption/status', 'v', { job: c1.body.job })).body.error === 'split_job' && (await ask('/caption/status', 'u', { job: 'made-up' })).body.error === 'split_job', 'nobody else can ask about it');
  ok((await cap('u', 200)).body.error === 'split_size' && (await ask('/caption/start', 'u', { audio: Buffer.alloc(5000, 1).toString('base64') })).body.error === 'split_format' && cused('u') === 1, 'a clip longer than 190 seconds, or not an MP3, is refused and does not count');
  net.caption = { working: true }; const w = await cap('v', 10); ok((await ask('/caption/status', 'v', { job: w.body.job })).body.state === 'working', 'while the service works: working');
  net.caption = { fail: true }; await ask('/caption/status', 'v', { job: w.body.job }); await ask('/caption/status', 'v', { job: w.body.job });
  ok((await ask('/caption/status', 'v', { job: w.body.job })).body.state === 'failed' && cused('v') === 0, 'a clip it could not do is given back, once');
  net.split = { refuse: true }; ok((await cap('v', 10)).body.error === 'split_billing' && cused('v') === 0, 'no credit at the service: it does not count'); net.split = {}; net.caption = {};
  let lastCap; for (let i = 0; i < 21; i++) lastCap = await cap('z', 5);
  ok(pro('z') === undefined && lastCap.status === 429 && lastCap.body.error === 'caption_limit' && cused('z') === 20, 'captions: 20 a day for each account, the 21st is refused');
  ok((await cap('w', 5)).status === 200, 'and another account has its own');
});
