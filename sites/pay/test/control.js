// The control site: who may do what, the PIN, prices, codes and money
'use strict';
const { data, calls, paddle, ok, post, webhook, session, dev, run } = require('./fakes.js');
data['admins/adm'] = { pro: true }; data['admins/rev'] = { name: 'a library reviewer' };
const own = (path, body) => post('/admin/' + path, body, 'owner'), pin = '7391';
const iso = (days) => new Date(Date.now() + days * 86400000).toISOString();
const pay = (id, price, total, days) => ({ id, status: 'completed', currency_code: 'USD', billed_at: iso(days), custom_data: {}, items: [{ price: { id: price } }], details: { totals: { grand_total: String(total), tax: '0', fee: '50', earnings: String(total - 50), currency_code: 'USD' } } });

run(async () => {
  ok((await post('/admin/overview', {}, '')).status === 401 && (await post('/admin/overview', {}, 'reviewer')).body.error === 'not_admin' && (await post('/admin/users', {}, 'reviewer')).status === 403, 'money and customers are for the owner only, not for library reviewers');
  ok((await own('gift', { days: 30, pin: '4444' })).body.error === 'pin_first' && (await own('gift', { days: 30 })).body.error === 'pin_first', 'no change before a PIN is chosen, and no PIN works by itself');
  ok((await own('pin', { newPin: '1234' })).body.error === 'pin_new' && (await own('pin', { newPin: '4444' })).body.error === 'pin_new', 'an easy PIN is refused');
  ok((await own('pin', { newPin: pin })).status === 200 && !JSON.stringify(data['config/adminPin']).includes('"' + pin + '"'), 'the first PIN is chosen, and kept only as a hash');
  ok((await own('pin', { newPin: '8520' })).body.error === 'pin' && (await own('pin', { pin, newPin: '8520' })).status === 200 && (await own('pin', { pin: '8520', newPin: pin })).status === 200, 'changing it needs the one before');

  // gift codes
  let r = await own('gift', { pin, days: 30, count: 2, uses: 1 }); const code = r.body.codes[0];
  ok(r.body.codes.length === 2 && data['gifts/' + code].days === 30, 'gift codes made');
  r = await post('/redeem', { session: session('g_5'), code, device: dev('b') });
  ok(r.status === 200 && data['users/g_5'].plan === 'gift' && data['gifts/' + code].uses === 1, 'a gift code opens Pro');
  ok((await post('/redeem', { session: session('g_6'), code, device: dev('b') })).body.error === 'code_used', 'a used-up gift code is refused');
  ok((await post('/redeem', { session: session('d_6'), code: 'GIFT-XXXX' })).body.error === 'need_account', 'a gift needs a Google or Microsoft account');

  // discount codes, beside the codes of another product
  paddle.discounts.push({ id: 'dsc_theirs', code: 'OTHER10', type: 'percentage', amount: '10', status: 'active', enabled_for_checkout: true, restrict_to: ['pro_other'] }, { id: 'dsc_any', code: 'ANY10', type: 'percentage', amount: '10', status: 'active', enabled_for_checkout: true, restrict_to: null });
  r = await own('discount', { pin, code: 'sale25', type: 'percentage', amount: '25', plans: ['monthly'] });
  const all = await own('discount', { pin, code: 'ALL5', type: 'flat', amount: '100', plans: ['monthly', 'yearly', 'lifetime'] });
  const sale = paddle.discounts.find((d) => d.code === 'SALE25') || {}, five = paddle.discounts.find((d) => d.code === 'ALL5') || {};
  ok(r.status === 200 && all.status === 200 && String(sale.restrict_to) === 'pri_m' && String(five.restrict_to) === 'pro_us', 'a discount code is tied to our plans');
  r = await own('discounts'); ok(r.body.discounts.map((d) => d.code).sort().join() === 'ALL5,SALE25' && r.body.discounts.find((d) => d.code === 'SALE25').plans[0] === 'monthly', 'only our codes are listed');
  ok((await own('discount/off', { pin, id: 'dsc_theirs' })).status === 404 && paddle.discounts[0].status === 'active', 'a code of the other product cannot be stopped here');
  const buy = (plan, c, u) => post('/checkout', { session: session(u || 'g_8'), plan, device: dev('c'), code: c });
  ok((await buy('monthly', 'sale25')).status === 200 && calls.filter((c) => c.path === '/transactions' && c.body).pop().body.discount_id === sale.id, 'the code lowers the price of its plan');
  ok((await buy('monthly', '')).body.url.startsWith('https://pay.example.com/checkout/?_ptxn=txn_'), "the payment opens on our own page, not on the account's default one");
  ok((await buy('yearly', 'SALE25')).body.error === 'code_plan' && (await buy('yearly', 'ALL5')).status === 200, 'and only of its plan');
  ok((await buy('monthly', 'OTHER10')).body.error === 'bad_code' && (await buy('monthly', 'ANY10')).body.error === 'bad_code' && (await buy('monthly', 'NOPE')).body.error === 'bad_code', 'codes of the other product are not accepted');

  // a new price
  r = await own('price', { pin, plan: 'monthly', amount: '599' }); const id = r.body.prices.monthly;
  ok(r.status === 200 && paddle.prices[id].unit_price.amount === '599' && paddle.prices[id].product_id === 'pro_us' && sale.restrict_to.includes(id), 'a new price, and the discount code follows it');
  ok((await post('/prices')).body.prices.monthly.amount === 599 && (await buy('monthly', 'SALE25', 'g_9')).status === 200, 'new customers get the new price');
  await webhook('subscription.updated', { id: 'sub_1', status: 'active', custom_data: { uid: 'g_10' }, items: [{ price: { id: 'pri_m' } }], current_billing_period: { ends_at: iso(30) }, updated_at: iso(0) });
  ok(data['users/g_10'].plan === 'monthly', 'those on the old price stay Pro');
  ok((await own('price', { pin, plan: 'monthly', amount: '5' })).body.error === 'amount', 'a price under 70 cents is refused');

  // money: ours only
  paddle.transactions.push(pay('t1', 'pri_y', 1499, -1), pay('t2', 'pri_other', 9000, -1), pay('t0', 'pri_l', 2499, -200), pay('t9', 'pri_other', 5000, -200));
  const back = (txn, total, status) => ({ action: 'refund', status: status || 'approved', transaction_id: txn, currency_code: 'USD', created_at: iso(-1), totals: { total: String(total) } });
  paddle.adjustments.push(back('t0', 2499), back('t2', 9000), back('t9', 5000), back('t1', 1499, 'rejected'));
  r = await own('overview', { days: 30 }); const m = r.body.money.USD;
  ok(m.gross === 1499 && m.count === 1 && m.refunds === 2499, "the money page counts our payments and refunds, not the other product's");
  ok(r.body.counts.pro === 2 && r.body.counts.gift === 1, 'and our customers');

  // looking for a customer, ending a subscription
  ok((await own('users', { q: data['users/g_5'].proId })).body.users[0].uid === 'g_5' && (await own('users', { q: 'g_5' })).body.users.length === 1 && (await own('users', {})).status === 200, 'customers are found by Pro ID and account');
  ok((await own('cancel', { pin, uid: 'g_5' })).status === 200 && data['users/g_5'].status === 'canceled', 'a subscription is ended from here');
  ok((await own('log')).body.log.some((x) => x.what === 'price') && !JSON.stringify((await own('log')).body).includes(pin), 'every change is written down, without the PIN');

  let last; for (let i = 0; i < 5; i++) last = await own('gift', { pin: '9999', days: 1 });
  ok(last.body.error === 'pin_locked' && (await own('gift', { pin, days: 1 })).body.error === 'pin_locked', 'five wrong PINs lock every change, even with the right one');
});
