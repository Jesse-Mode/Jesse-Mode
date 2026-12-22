// The community library: a sound is sent through the server, with limits, and waits for a reviewer
'use strict';
const { core, data, ok, post, dev, run } = require('./fakes.js');
const day = new Date().toISOString().slice(0, 10);
const wav = Buffer.concat([Buffer.from('RIFF'), Buffer.alloc(4), Buffer.from('WAVE'), Buffer.alloc(100, 1)]);
const png = Buffer.concat([Buffer.from([0x89]), Buffer.from('PNG'), Buffer.alloc(50, 2)]);
let m = 0; const now = Date.now; // every request a minute later: the brake against floods is not what is tested here
const tick = () => { m++; Date.now = () => now() + m * 60000; };
const send = (device, x) => (tick(), post('/library/send', Object.assign({ device, name: 'Door slam', audio: wav.toString('base64') }, x)));
const from = (ip, device) => (tick(), core.handle({ method: 'POST', path: '/library/send', raw: JSON.stringify({ device, name: 'x', audio: wav.toString('base64') }), header: (k) => (k.toLowerCase() === 'x-nf-client-connection-ip' ? ip : '') }));
const cards = () => Object.keys(data).filter((p) => p.startsWith('sounds/'));

run(async () => {
  let r = await send(dev('a'), { name: '  Door   slam ' + 'x'.repeat(60), pic: png.toString('base64') });
  const id = cards()[0] && cards()[0].split('/')[1], card = data['sounds/' + id] || {};
  ok(r.status === 200 && r.body.ok && cards().length === 1, 'a sound is taken');
  ok(card.status === 'pending' && card.ext === 'wav' && card.size === wav.length && card.pic === true && card.name.length === 40 && card.name.startsWith('Door slam x') && /^d_/.test(card.uid), 'it waits for a reviewer, with its type, size and a name cut to 40');
  ok(Buffer.isBuffer(data['audio/' + id].data) && data['audio/' + id].data.equals(wav) && Buffer.isBuffer(data['pics/' + id].data) && data['pics/' + id].uid === card.uid, 'the sound and its picture are kept under the same id');
  r = await send(dev('b'), { pic: Buffer.alloc(60, 3).toString('base64') });
  ok(r.status === 200 && !('pic' in data[cards().find((p) => p !== 'sounds/' + id)]), 'a picture that is not PNG or JPEG is left out, the sound still goes');

  ok((await send('nope')).body.error === 'device' && (await send(dev('c'), { name: '   ' })).body.error === 'text', 'it needs a device and a name');
  ok((await send(dev('c'), { audio: Buffer.alloc(800000, 1).toString('base64') })).body.error === 'size' && (await send(dev('c'), { audio: '' })).body.error === 'size' && (await send(dev('c'), { audio: '***' })).body.error === 'size', 'too big, empty or not base64: refused');
  ok((await send(dev('c'), { audio: Buffer.from('MZ' + 'x'.repeat(200)).toString('base64') })).body.error === 'format' && (await send(dev('c'), { audio: Buffer.concat([Buffer.alloc(4), Buffer.from('ftypisom'), Buffer.alloc(50)]).toString('base64') })).body.error === 'format', 'a program, or a video (mp4), is not a sound');
  const n = cards().length; ok(n === 2, 'and none of those left anything behind');

  // 20 a day for each computer
  let last; for (let i = 0; i < 21; i++) last = await send(dev('d'));
  ok(last.status === 429 && last.body.error === 'limit' && cards().length === n + 20, 'the 21st sound of a day from one computer is refused');
  ok((await send(dev('e'))).status === 200, 'another computer has its own 20');
  // a new computer every time: one internet address 60 a day, everybody 500
  for (let i = 1; i <= 61; i++) last = await from('9.9.9.9', dev(i.toString(16) + 'b'));
  ok(last.status === 429 && cards().length === n + 20 + 1 + 60, 'the 61st from one internet address is refused, even with a new computer each time');
  ok((await from('8.8.8.8', dev('f'))).status === 200, 'another address is not');
  data['libraryUse/all_' + day] = { n: 500, day }; ok((await from('7.7.7.7', dev('1'))).status === 429, 'and the day is full for everybody at 500');
});
