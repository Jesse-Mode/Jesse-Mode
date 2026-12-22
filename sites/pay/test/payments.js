// Payment scenarios: signed Paddle events go into the real server
'use strict';
const { core, data, calls, mails, net, paddle, ok, post, webhook, run, session } = require('./fakes.js'), cfg = require('../config.js'), { isPro } = core._test;
const send = async (type, d) => { const r = await webhook(type, d); if (r.status !== 200) throw new Error(type + ' answered ' + r.status); };
const iso = (days) => new Date(Date.now() + days * 86400000).toISOString();
const txn = (id, uid, plan, total) => ({ id, customer_id: 'ctm_x', currency_code: 'USD', billed_at: iso(0), custom_data: { uid }, items: [{ price: { id: cfg.prices[plan] } }], details: { totals: { grand_total: String(total) } } });
const sub = (id, uid, plan, status, days, extra) => Object.assign({ id, status, custom_data: { uid }, items: [{ price: { id: cfg.prices[plan] } }], current_billing_period: { ends_at: iso(days) }, updated_at: iso(0) }, extra);
const user = (uid) => data['users/' + uid] || {};
const pro = (uid) => isPro(user(uid), Date.now());
const cancelled = (id) => calls.some((c) => c.method === 'POST' && c.path === '/subscriptions/' + id + '/cancel');

run(async () => {
  await send('transaction.completed', txn('t1', 'a', 'lifetime', 2499));
  ok(pro('a') && user('a').plan === 'lifetime', 'lifetime bought: Pro');
  await send('transaction.completed', txn('t2', 'b', 'lifetime', 0));
  ok(pro('b') && !user('b').lastPaidAt, 'lifetime with a 100% code (total 0): Pro, nothing to refund');

  await send('subscription.created', sub('sub_c', 'c', 'monthly', 'active', 30));
  ok(pro('c') && user('c').plan === 'monthly', 'monthly subscription: Pro');
  await send('subscription.created', sub('sub_y', 'y', 'yearly', 'active', 365));
  ok(pro('y') && user('y').plan === 'yearly', 'yearly subscription: Pro');

  await send('transaction.completed', txn('t3', 'c', 'lifetime', 2499));
  ok(user('c').plan === 'lifetime' && cancelled('sub_c'), 'monthly then lifetime: the monthly one stops charging');
  await send('subscription.canceled', sub('sub_c', 'c', 'monthly', 'canceled', 30));
  ok(pro('c') && user('c').plan === 'lifetime', 'the stopped monthly does not take lifetime away');

  await send('subscription.updated', sub('sub_old', 'd', 'monthly', 'past_due', 30));
  ok(!pro('d'), 'renewal not paid: not Pro');
  await send('subscription.created', sub('sub_new', 'd', 'yearly', 'active', 365));
  ok(pro('d') && user('d').subId === 'sub_new' && cancelled('sub_old'), 'bought again while past due: the old one stops');
  await send('subscription.canceled', sub('sub_old', 'd', 'monthly', 'canceled', 30));
  ok(pro('d') && user('d').subId === 'sub_new', 'a late event of the old subscription does not lock the new one');

  await send('subscription.created', sub('sub_e', 'e', 'monthly', 'active', -0.02));
  ok(pro('e'), 'renewal due, Paddle not answered yet: still Pro');
  user('e').periodEnd = Date.now() - 2 * 86400000;
  ok(!pro('e'), 'two days past the end with no renewal: not Pro');
  await send('subscription.updated', sub('sub_f', 'f', 'monthly', 'active', -0.02, { scheduled_change: { action: 'cancel' } }));
  ok(!pro('f'), 'cancelled at period end: ends on time');

  await send('adjustment.updated', { action: 'refund', status: 'approved', transaction_id: 't1' });
  ok(!pro('a'), 'refunded: not Pro');

  // The Paddle account is shared with other products. Our mark on a checkout is put there by the buyer, so it proves nothing: only our prices do.
  const foreign = [{ price: { id: 'pri_another_product_cheaper' } }];
  await send('subscription.created', Object.assign(sub('sub_fake', 'fk', 'monthly', 'active', 30), { custom_data: { app: cfg.app, uid: 'fk' }, items: foreign }));
  ok(!pro('fk') && !user('fk').plan, 'a subscription of another product with our mark: not Pro');
  await send('transaction.completed', Object.assign(txn('t_fake', 'fk', 'monthly', 500), { custom_data: { app: cfg.app, uid: 'fk' }, items: foreign, subscription_id: 'sub_fake' }));
  ok(!pro('fk') && !user('fk').lastPaidAt && !user('fk').lastTxn, 'nor its payment: nothing is kept, so nothing can be refunded either');
  await send('subscription.created', Object.assign(sub('sub_real', 'fk', 'monthly', 'active', 30), { custom_data: { app: cfg.app, uid: 'fk' } }));
  ok(pro('fk') && user('fk').plan === 'monthly', 'the same account with our own price is Pro');

  // cancelling with a reason: the developer is emailed under that title
  await send('transaction.completed', txn('tr', 'g_r', 'monthly', 500)); await send('subscription.created', sub('sub_r', 'g_r', 'monthly', 'active', 30));
  const c = await post('/cancel', { session: session('g_r'), mode: 'refund', reason: 'السعر مرتفع' });
  const m = mails.find((x) => x.body.subject === 'طلب إلغاء اشتراك');
  ok(c.status === 200 && !pro('g_r') && m && m.body.text.includes('السعر مرتفع'), 'cancel with a reason: cancelled, and the reason is emailed');

  // nothing was paid (a 100% code): it can be cancelled in the same days, and no money is promised
  const refunds = (id) => calls.filter((x) => x.path === '/adjustments' && x.body && x.body.transaction_id === id).length;
  const stop = (u, x) => post('/cancel', Object.assign({ session: session(u), mode: 'refund', reason: 'سبب آخر — تجربة' }, x));
  ok(c.body.refunded === true && refunds('tr') === 1, 'a paid plan: the app is told the money comes back, and Paddle is asked once');
  await send('transaction.completed', txn('tz', 'g_z', 'lifetime', 0));
  ok(core._test.refundUntil(user('g_z')) > Date.now(), 'lifetime with a 100% code: the cancel button works');
  const z = await stop('g_z');
  ok(z.status === 200 && z.body.refunded === false && !pro('g_z') && refunds('tz') === 0, 'and cancelling it ends Pro without asking Paddle for a refund');
  await send('transaction.completed', txn('tz', 'g_z', 'lifetime', 0)); ok(!pro('g_z'), 'the same payment told again does not bring it back');
  await send('subscription.created', sub('sub_l', 'g_l', 'monthly', 'active', 30)); paddle.transactions.push(Object.assign(txn('tl', 'g_l', 'monthly', 325), { status: 'completed', subscription_id: 'sub_l', custom_data: { uid: 'g_l', app: 'jessemode' } }));
  const l = await stop('g_l'); ok(l.body.refunded === true && refunds('tl') === 1 && cancelled('sub_l') && !pro('g_l'), 'cancelled before the news of the payment came: the money still goes back'); paddle.transactions.pop();
  await send('transaction.completed', txn('tq', 'g_tq', 'lifetime', 1925)); net.refundPending = true; const q2 = await stop('g_tq'); net.refundPending = false;
  ok(q2.status === 200 && q2.body.refunded && !pro('g_tq'), 'a refund already asked for does not block the cancellation');
  await send('adjustment.updated', { action: 'refund', status: 'rejected', transaction_id: 'tq' });
  ok(mails.some((x) => x.body.text.includes('Transaction: tq')), 'a refund Paddle rejected is emailed to the developer');
  await send('subscription.created', sub('sub_k', 'g_k', 'yearly', 'active', 300)); await send('transaction.completed', txn('tk', 'g_k', 'yearly', 925)); user('g_k').lastPaidAt -= 8 * 86400000;
  ok((await stop('g_k')).body.error === 'window_passed' && pro('g_k'), 'past the 7 days: no refund');
  const k = await stop('g_k', { mode: 'end', reason: 'السعر مرتفع' });
  ok(k.status === 200 && pro('g_k') && user('g_k').renews === false && k.body.refunded === false && mails[mails.length - 1].body.text.includes('السعر مرتفع'), 'but the renewal stops, Pro stays until the end, and the reason is emailed');

  await post('/checkout', { session: session('g_ag'), plan: 'monthly', device: 'c'.repeat(64), agreed: '2026-12-20' });
  ok(user('g_ag').agreedPay.v === '2026-12-20' && user('g_ag').agreedPay.plan === 'monthly' && user('g_ag').agreedPay.txn, 'the policies agreed to before paying are kept, with the date and the payment');
  await send('transaction.completed', txn('tag', 'g_ag', 'lifetime', 0)); await stop('g_ag', { agreed: '2026-12-20' });
  ok(Object.keys(data).some((x) => x.startsWith('cancels/') && data[x].uid === 'g_ag' && data[x].agreed === '2026-12-20'), 'and those agreed to before cancelling');

  // the webhook door
  ok((await webhook('transaction.completed', txn('tw', 'w', 'lifetime', 2499), { secret: 'wrong' })).status === 401 && !pro('w'), 'a webhook with a wrong signature is refused');
  ok((await webhook('transaction.completed', txn('tw', 'w', 'lifetime', 2499), { ip: '8.8.8.8' })).status === 403 && !pro('w'), 'a webhook from another address is refused');
  ok((await webhook('transaction.completed', txn('tw', 'w', 'lifetime', 2499), { age: 900 })).status === 401 && !pro('w'), 'an old webhook sent again is refused');
  for (let i = 0; i < 2; i++) await webhook('transaction.completed', txn('tt', 'tw', 'yearly', 1499), { id: 'same' });
  ok(user('tw').paidTotal === 1499, 'the same webhook twice is counted once');

  // the Paddle account is shared with another program: its customers are not ours
  const other = (d) => Object.assign(d, { items: [{ price: { id: 'pri_other' } }] });
  await send('subscription.created', other(sub('sub_o', 'g_o', 'monthly', 'active', 30))); await send('transaction.completed', other(txn('to', 'g_o', 'lifetime', 900)));
  ok(!data['users/g_o'], 'a payment for another product of the same seller changes nothing here');
  await send('transaction.completed', txn('tp', 'g_p', 'lifetime', 2499)); await send('subscription.created', other(sub('sub_o2', 'g_p', 'monthly', 'canceled', 30)));
  ok(pro('g_p') && user('g_p').plan === 'lifetime', 'and cannot take Pro away from a customer of both');
  const late = other(sub('sub_mark', 'g_q', 'monthly', 'active', 30)); late.custom_data.app = 'jessemode'; await send('subscription.created', late);
  ok(!pro('g_q') && !data['users/g_q'], 'our mark alone is not enough, at a price that is not ours (the buyer can put it there)');

  // the checkout: the price and the account are the server's
  const device = 'a'.repeat(64), buy = (u, x) => post('/checkout', Object.assign({ session: session(u), plan: 'yearly', device }, x));
  const r = await buy('g_new'), made = calls.filter((x) => x.path === '/transactions' && x.body).pop().body;
  ok(r.status === 200 && r.body.url.startsWith('https://pay.example.com/checkout/?_ptxn=txn_') && made.items[0].price_id === 'pri_y' && made.custom_data.uid === 'g_new' && made.custom_data.app === 'jessemode', 'checkout: our page, our price, the signed-in account');
  net.notApproved = true; const no = await buy('g_new'); net.notApproved = false;
  ok(no.status === 503 && no.body.error === 'pay_soon', 'checkout: while Paddle has not approved the payment page, the app is told payment opens soon');
  // nobody pays before signing in with Google or Microsoft: a plan always has an account it can be got back with
  const sales = () => calls.filter((x) => x.path === '/transactions' && x.body).length, before = sales();
  const none = [await buy('', { session: undefined }), await buy('', { session: '' }), await buy('', { session: 'made.up' })];
  ok(none.every((x) => x.status === 401), 'not signed in: no payment is opened');
  ok((await buy('d_1')).body.error === 'need_account' && (await buy('x_1')).body.error === 'need_account' && (await buy('g_')).body.error === 'need_account', 'signed in with Discord, or with anything else: no payment is opened');
  ok(sales() === before, 'and Paddle was never asked to make one');
  const ms = 'm_' + 'a1'.repeat(16), m1 = await buy(ms), bought = calls.filter((x) => x.path === '/transactions' && x.body).pop().body;
  ok(m1.status === 200 && bought.custom_data.uid === ms, 'signed in with Microsoft: the payment is tied to that account');
  await send('transaction.completed', txn('tms', ms, 'lifetime', 2499));
  const back = await post('/status', { session: session(ms), device: 'b'.repeat(64) }), lic = JSON.parse(Buffer.from(back.body.licence.split('.')[0], 'base64url'));
  ok(pro(ms) && back.status === 200 && JSON.stringify(lic).includes('lifetime'), 'and Pro comes back on another PC with the same Microsoft account');
  ok((await buy('g_p')).body.error === 'already_pro', 'a lifetime customer cannot pay again');
  ok((await buy('g_new', { session: session('g_new') + 'x' })).status === 401 && (await buy('g_new', { plan: 'free' })).body.error === 'plan', 'a changed session or an unknown plan is refused');

  // Paddle's news never comes (a wrong secret, or no destination): the server asks Paddle itself while the buyer waits
  const state = async (u) => JSON.parse(Buffer.from((await post('/status', { session: session(u), device })).body.licence.split('.')[0], 'base64url'));
  const ours = (t) => Object.assign(t, { status: 'completed', custom_data: Object.assign(t.custom_data, { app: 'jessemode' }) });
  const open = async (u, x) => (await buy(u, x)).body.url.split('_ptxn=')[1];
  const id1 = await open('g_wait'); await state('g_wait'); ok(!pro('g_wait'), 'no news yet and nothing paid: not Pro');
  core._test.forget(); paddle.subs.sub_wait = Object.assign(sub('sub_wait', 'g_wait', 'yearly', 'active', 365)); paddle.transactions.push(Object.assign(ours(txn(id1, 'g_wait', 'yearly', 1499)), { subscription_id: 'sub_wait' }));
  const now1 = await state('g_wait');
  ok(pro('g_wait') && user('g_wait').subId === 'sub_wait' && JSON.stringify(now1).includes('yearly'), 'paid, and no news from Paddle: Pro all the same, at the next question of the app');
  await send('transaction.completed', paddle.transactions[paddle.transactions.length - 1]);
  ok(user('g_wait').paidTotal === 1499, 'the news that comes later does not count the money twice');
  const id2 = await open('g_free', { plan: 'lifetime' }); core._test.forget(); paddle.transactions.push(ours(txn(id2, 'g_free', 'lifetime', 0))); await state('g_free');
  ok(pro('g_free') && user('g_free').plan === 'lifetime', 'the same with a 100% code');
  const id3 = await open('g_back', { plan: 'lifetime' }); core._test.forget(); paddle.transactions.push(Object.assign(ours(txn(id3, 'g_back', 'lifetime', 2499)), { adjustments: [{ action: 'refund', status: 'approved' }] })); await state('g_back');
  ok(!pro('g_back'), 'a payment that was given back opens nothing');
  const id4 = await open('g_thief', { plan: 'lifetime' }); core._test.forget(); paddle.transactions.push(ours(txn(id4, 'g_victim', 'lifetime', 2499))); await state('g_thief');
  ok(!pro('g_thief'), 'a payment of another account opens nothing');
  const id5 = await open('g_draft', { plan: 'lifetime' }); core._test.forget(); paddle.transactions.push(Object.assign(ours(txn(id5, 'g_draft', 'lifetime', 2499)), { status: 'ready' })); await state('g_draft');
  ok(!pro('g_draft'), 'a checkout left unpaid opens nothing');
  paddle.transactions.push(ours(txn('txn_lost', 'g_lost', 'lifetime', 2499))); const n0 = sales(), again = await buy('g_lost', { plan: 'lifetime' });
  ok(again.body.error === 'already_pro' && pro('g_lost') && sales() === n0, 'paid before and the news was lost: buying again turns Pro on instead of charging twice');
  await send('adjustment.updated', { action: 'refund', status: 'approved', transaction_id: 'txn_lost' }); await buy('g_lost', { plan: 'lifetime' });
  ok(!pro('g_lost'), 'and after its refund the old payment is not used again');
  const p = await post('/prices'); ok(p.body.prices.yearly.amount === 1499 && !JSON.stringify(p.body).includes('pro_us'), 'the public prices are those in Paddle');
});
