// Problem reports and the start announcement
'use strict';
const { core, data, mails, net, ok, post: send, dev, run } = require('./fakes.js');
data['admins/adm'] = { pro: true };
const post = (path, body, admin) => send(path, body, admin ? 'owner' : '');
const reports = () => Object.keys(data).filter((p) => p.startsWith('reports/')).map((p) => data[p]);

run(async () => {
  await post('/admin/pin', { newPin: '7391' }, true);
  let r = await post('/report', { device: dev('a'), text: 'الصوت يتقطع', email: 'u@x.com', version: '1.0.0', os: 'Windows 11', log: 'boom' });
  const m = mails[0] || { body: {}, headers: {} };
  ok(r.status === 200 && r.body.ok && reports().length === 1 && reports()[0].mailed === true && reports()[0].done === false, 'report saved and mailed');
  ok(JSON.stringify(m.body.to) === '["help@example.com"]' && m.body.text.includes('الصوت يتقطع') && !m.body.text.includes('boom') && !('log' in reports()[0]) && m.headers.Authorization === 'Bearer re_test' && m.body.reply_to === 'u@x.com', 'email goes to the developer with the report and without any log, and replies go to the user');

  net.mailFails = true;
  r = await post('/report', { device: dev('b'), text: 'x', version: '1.0.0', os: 'w' });
  ok(r.status === 200 && r.body.ok && reports().some((x) => x.text === 'x' && x.mailed === false), 'report kept when mail fails');
  net.mailFails = false;

  delete process.env.RESEND_API_KEY;
  r = await post('/report', { device: dev('b'), text: 'no key', version: '1.0.0', os: 'w' });
  ok(r.status === 200 && reports().some((x) => x.text === 'no key' && x.mailed === false), 'report kept when the Resend key is not set');
  process.env.RESEND_API_KEY = 're_test';

  await post('/report', { device: dev('c'), text: 'y'.repeat(5000), email: 'e'.repeat(300), version: '1.0.0', os: 'w', log: 'l'.repeat(30000) });
  const big = reports().find((x) => x.text[0] === 'y');
  ok(big && big.text.length === 2000 && big.email.length === 200, 'report parts cut to size');

  const d = dev('d'); let last;
  for (let i = 0; i < 4; i++) last = await post('/report', { device: d, text: 'r' + i, version: '1.0.0', os: 'w' });
  ok(last.status === 429 && last.body.error === 'limit' && reports().some((x) => x.text === 'r2') && !reports().some((x) => x.text === 'r3'), 'the 4th report of the day from one computer is refused');
  // one internet address, with a new computer every time (the device number can be made up): 20 a day. Everybody together: 150.
  const day = new Date().toISOString().slice(0, 10), from = (ip, n) => core.handle({ method: 'POST', path: '/report', raw: JSON.stringify({ device: dev(n.toString(16) + 'a'), text: 'ip' + n, version: '1.0.0', os: 'w' }), header: (k) => (k.toLowerCase() === 'x-nf-client-connection-ip' ? ip : '') });
  for (let i = 1; i <= 21; i++) last = await from('9.9.9.9', i);
  ok(last.status === 429 && reports().filter((x) => /^ip\d+$/.test(x.text)).length === 20, 'the 21st report from one internet address in a day is refused');
  ok((await from('8.8.8.8', 30)).status === 200, 'another address is not');
  data['reportUse/all_' + day] = { n: 150, day }; ok((await from('7.7.7.7', 31)).status === 429, 'and the day is full for everybody at 150');
  delete data['reportUse/all_' + day];

  r = await post('/report', { device: dev('e'), text: '   ', version: '1.0.0', os: 'w' });
  const r2 = await post('/report', { device: 'nope', text: 'x', version: '1.0.0', os: 'w' });
  ok(r.status === 400 && r.body.error === 'text' && r2.status === 400 && r2.body.error === 'device', 'report needs text and a device');

  r = await post('/announce', {});
  ok(r.status === 200 && r.body.on === false, 'announce empty');

  const img = 'data:image/jpeg;base64,' + 'A'.repeat(1000);
  r = await post('/admin/announce/save', { on: true, img, text: 'عرض جديد', pin: '7391' }, true);
  const a = await post('/announce', {});
  ok(r.status === 200 && r.body.ok && a.body.on === true && a.body.img === img && a.body.text === 'عرض جديد' && a.body.id === r.body.id, 'announce saved and read');

  r = await post('/admin/announce/save', { on: true, img: 'x'.repeat(900001), text: '', pin: '7391' }, true);
  const r3 = await post('/admin/announce/save', { on: true, img: 'http://evil/x.png', text: '', pin: '7391' }, true);
  ok(r.status === 413 && r.body.error === 'too_big' && r3.status === 400, 'announce too big or not an image is refused');

  r = await post('/admin/announce/save', { on: true, img: '', text: 'x', pin: '1234' }, true);
  const r4 = await post('/admin/announce/save', { on: true, img: '', text: 'x', pin: '7391' }, false);
  ok(r.status === 403 && r4.status === 401, 'announce save needs the admin and the PIN');

  const ad = await post('/admin/announce', {}, true);
  ok(ad.status === 200 && ad.body.text === 'عرض جديد', 'admin reads the announcement');

  // the Pro window at start: on until it is turned off, whatever the announcement is
  ok(a.body.offer === true && ad.body.offer === true, 'the start window is on by default');
  r = await post('/admin/startup/save', { offer: false, pin: '7391' }, true);
  const s1 = await post('/announce', {}), s2 = await post('/admin/announce', {}, true);
  ok(r.status === 200 && s1.body.offer === false && s1.body.on === true && s2.body.offer === false, 'the start window turned off, the announcement stays');
  const n1 = await post('/admin/startup/save', { offer: true, pin: '1234' }, true), n2 = await post('/admin/startup/save', { offer: true, pin: '7391' }, false), n3 = await post('/admin/startup/save', { offer: 'yes', pin: '7391' }, true);
  ok(n1.status === 403 && n2.status === 401 && n3.status === 400 && (await post('/announce', {})).body.offer === false, 'the start window needs the admin, the PIN and a plain yes or no');
  await post('/admin/startup/save', { offer: true, pin: '7391' }, true);
  ok((await post('/announce', {})).body.offer === true, 'the start window turned on again');

  r = await post('/admin/reports', {}, true);
  const list = r.body.reports || [];
  data['reports/old1'] = { at: 1, text: 'from 1.0.1', log: 'secret lines', done: false }; const old = (await post('/admin/reports', {}, true)).body;
  ok(old.mail === true && old.reports.some((x) => x.text === 'from 1.0.1') && !JSON.stringify(old).includes('secret lines'), 'the dashboard knows that mail is on, and never gets the log of an old report');
  ok(r.status === 200 && list.length >= 5 && list.every((x, i) => !i || list[i - 1].at >= x.at) && list[0].id, 'admin reports list, newest first');
  const id = list[list.length - 1].id;
  r = await post('/admin/report/done', { id, pin: '7391' }, true);
  ok(r.status === 200 && data['reports/' + id].done === true, 'admin marks a report done');

});
