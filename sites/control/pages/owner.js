// The pages of the owner: money, subscribers, prices, codes, reports, the announcement and the log. All through the server.
import { $, LOC, el, note, btn, table, toast, ask, why, money, toMinor, digits, day, when, endOf } from "./ui.js";

const planName = { monthly: "شهري", yearly: "سنوي", lifetime: "مدى الحياة", gift: "هدية", free: "مجاني" };
const stateName = { active: "نشط", trialing: "تجربة مجانية", canceled: "ملغى", refunded: "مسترد", past_due: "دفع متأخر" };
const srcName = { paddle: "الموقع", store: "المتجر", gift: "هدية" };
const whatName = { report_done: "بلاغ: تم", announce: "تغيير الإعلان", startup: "نافذة الاشتراك عند التشغيل", cancel: "إلغاء اشتراك", price: "تغيير سعر", discount: "كود خصم جديد", discount_off: "إيقاف كود خصم", gift: "أكواد هدايا جديدة", gift_off: "إيقاف كود هدية", pin: "تغيير PIN", cancel_failed: "تعذّر إيقاف اشتراك قديم: أوقفه من Paddle" };

export function owner(call) {
  async function load(box, path, body, draw) {
    box.replaceChildren(note("جارٍ التحميل…"));
    try { draw(await call(path, body)); } catch (e) { box.replaceChildren(note(why(e))); }
  }
  // asks (with the PIN), does it, says how it went. True when it was done.
  async function change(question, path, body, done, button) {
    const pin = await ask(question, "PIN"); if (!pin) return null;
    if (button) button.disabled = true;
    try { const r = await call(path, Object.assign({ pin }, body)); toast(typeof done === "function" ? done(r) : done); return r; } catch (e) { toast(why(e)); return null; } finally { if (button) button.disabled = false; }
  }

  // ---------- overview: money and subscribers ----------
  $("days").onchange = over;
  function over() {
    const box = $("overBody");
    return load(box, "/admin/overview", { days: Number($("days").value) }, (d) => {
      const curs = Object.keys(d.money).sort((a, b) => d.money[b].gross - d.money[a].gross), tiles = el("div", "tiles"), n = d.counts, out = [tiles];
      const tile = (k, v, s) => { const t = el("div", "tile"); t.append(el("div", "k", k), el("div", "v", v)); if (s) t.append(el("div", "s", s)); tiles.append(t); };
      if (!curs.length) tile("الدخل", money(0, "USD"), "لا دفعات في هذه المدة");
      for (const c of curs) {
        const m = d.money[c];
        tile("الدخل" + (curs.length > 1 ? " " + c : ""), money(m.gross, c), m.count + " دفعة، منها ضرائب " + money(m.tax, c));
        tile("صافي أرباحك", money(m.earnings, c), "بعد رسوم Paddle " + money(m.fee, c));
        tile("المبالغ المستردة", money(m.refunds, c));
      }
      tile("مشتركو Pro الآن", String(n.pro), n.monthly + " شهري · " + n.yearly + " سنوي · " + n.lifetime + " مدى الحياة · " + n.gift + " هدية");
      if (n.trialing) tile("في التجربة المجانية", String(n.trialing));
      tile("يتجدد تلقائيًا", String(n.renewing), n.store ? n.store + " عبر Microsoft Store" : "");
      tile("مشتركون جدد", String(n.newPro), "في هذه المدة");
      tile("إلغاءات", String(n.canceled), "في هذه المدة");
      tile("حسابات", String(n.accounts), n.newAccounts + " جديد في هذه المدة");
      if (curs.length) out.push(chart(d, curs[0]));
      if (d.txnPages) out.push(el("p", "warn", "المدة طويلة: عُرضت أحدث 1800 دفعة فقط."));
      box.replaceChildren(...out);
    });
  }
  // Income per day (per month for a year), in the main currency. One series: the title names it, a hover tells each bar.
  function chart(d, cur) {
    const wrap = el("div", "box chart"), byMonth = d.days > 90;
    wrap.append(el("h2", "", (byMonth ? "الدخل الشهري" : "الدخل اليومي") + " (" + cur + ")"));
    // the days are those of the server (UTC), so a payment near midnight is never lost
    const buckets = [], now = new Date(), utc = (o) => Object.assign({ timeZone: "UTC" }, o);
    if (byMonth) for (let i = 11; i >= 0; i--) { const t = new Date(Date.UTC(now.getUTCFullYear(), now.getUTCMonth() - i, 1)); buckets.push({ key: t.toISOString().slice(0, 7), label: t.toLocaleDateString(LOC, utc({ month: "short", year: "2-digit" })), v: 0 }); }
    else for (let i = d.days; i >= 0; i--) { const t = new Date(now.getTime() - i * 86400000); buckets.push({ key: t.toISOString().slice(0, 10), label: t.toLocaleDateString(LOC, utc({ month: "short", day: "numeric" })), v: 0 }); }
    for (const [k, v] of Object.entries(d.daily)) { const b = buckets.find((x) => x.key === (byMonth ? k.slice(0, 7) : k)); if (b) b.v += v[cur] || 0; }
    const W = Math.max(480, Math.round($("overBody").clientWidth - 42)), H = 220, L = 70, B = 24, T = 8, max = Math.max(1, ...buckets.map((b) => b.v)), ns = "http://www.w3.org/2000/svg";
    const mk = (t, a) => { const e = document.createElementNS(ns, t); for (const k in a) e.setAttribute(k, a[k]); return e; };
    const svg = mk("svg", { viewBox: "0 0 " + W + " " + H, role: "img", "aria-label": wrap.firstChild.textContent + ": " + money(buckets.reduce((a, b) => a + b.v, 0), cur) }), grid = mk("g", { class: "grid" }), tip = el("div", "tip"); svg.append(grid);
    for (let i = 0; i <= 3; i++) { const y = T + (H - B - T) * (1 - i / 3), tx = mk("text", { x: L - 8, y: y + 4, "text-anchor": "end" }); tx.textContent = money(max * i / 3, cur); grid.append(mk("line", { x1: L, x2: W, y1: y, y2: y }), tx); }
    const step = (W - L) / buckets.length, gap = Math.min(2, step * 0.3), bw = Math.max(1, step - gap), every = Math.ceil(buckets.length / 8);
    buckets.forEach((b, i) => {
      const x = L + i * step + gap / 2, h = (H - B - T) * b.v / max, y = H - B - h, r = Math.min(4, bw / 2, h), g = mk("g", {}), hit = mk("rect", { class: "hit", x: L + i * step, y: T, width: step, height: H - B - T });
      // 4px rounded top, square on the baseline
      const bar = mk("path", { class: "bar", d: h <= 0 ? "" : "M" + x + "," + (H - B) + "V" + (y + r) + "Q" + x + "," + y + " " + (x + r) + "," + y + "H" + (x + bw - r) + "Q" + (x + bw) + "," + y + " " + (x + bw) + "," + (y + r) + "V" + (H - B) + "Z" });
      g.append(bar, hit); svg.append(g);
      hit.onmouseenter = () => { g.classList.add("on"); tip.textContent = b.label + ": " + money(b.v, cur); const sb = svg.getBoundingClientRect(), wb = wrap.getBoundingClientRect(); tip.style.left = sb.left - wb.left + (L + (i + 0.5) * step) / W * sb.width + "px"; tip.style.top = sb.top - wb.top + y / H * sb.height + "px"; tip.classList.add("show"); };
      hit.onmouseleave = () => { g.classList.remove("on"); tip.classList.remove("show"); };
      if (i % every === 0) { const tx = mk("text", { x: L + (i + 0.5) * step, y: H - 6, "text-anchor": "middle" }), ax = mk("g", { class: "axis" }); tx.textContent = b.label; ax.append(tx); svg.append(ax); }
    });
    wrap.append(svg, tip); return wrap;
  }

  // ---------- subscribers ----------
  let list = [];
  $("findBtn").onclick = users; $("find").onkeydown = (e) => { if (e.key === "Enter") users(); }; $("onlyPro").onchange = drawUsers;
  function users() { return load($("usersBody"), "/admin/users", { q: $("find").value.trim() }, (d) => { list = d.users || []; drawUsers(); }); }
  function drawUsers() {
    const box = $("usersBody"), q = $("find").value.trim(), hits = list.filter((u) => q || !$("onlyPro").checked || u.pro || u.plan);
    if (!hits.length) return box.replaceChildren(note(q ? "لا نتائج." : "لا مشتركين بعد."));
    box.replaceChildren(table(["الحساب", "User ID", "الباقة", "الحالة", "بدأ الاشتراك", "ينتهي / يتجدد", "آخر دفعة", "مجموع ما دفع", ""], hits.map((u) => {
      const tr = el("tr"), who = el("td"), id = el("td"), plan = el("td"), st = el("td", "", stateName[u.status] || u.status || "—"), acts = el("td"), a = el("div", "acts"), sub = el("div", "dim"); sub.append(el("span", "ltr", u.uid), u.createdAt ? " · " + day(u.createdAt) : "");
      who.append(el("div", "", u.email || u.name || "—"), sub); id.append(el("code", "", u.proId || "—"));
      plan.append(el("span", "badge" + (u.pro ? " pro" : ""), u.pro ? "Pro " + (planName[u.plan] || u.plan) : "مجاني")); if (u.source) plan.append(el("div", "dim", srcName[u.source] || u.source));
      if (u.abuse) st.append(el("div", "warn", "حاول تجربة ثانية"));
      if (u.pro) { a.append(btn("إلغاء", "small", () => cancel(u, false))); if (u.source !== "gift" && u.lastPaidAt) a.append(btn("إلغاء واسترداد", "small bad", () => cancel(u, true))); } acts.append(a);
      tr.append(who, id, plan, st, el("td", "", u.plan ? day(u.startedAt) : "—"), el("td", "", u.plan === "lifetime" ? "للأبد" : u.periodEnd ? day(u.periodEnd) + (u.renews !== false && u.pro && u.source !== "gift" ? " ↻" : "") : "—"), el("td", "", day(u.lastPaidAt)), el("td", "ltr", u.paidTotal ? money(u.paidTotal, u.currency) : "—"), acts);
      return tr;
    })));
  }
  async function cancel(u, refund) {
    const name = u.email || u.name || u.proId || u.uid;
    const msg = refund ? "إلغاء اشتراك " + name + " الآن واسترداد آخر دفعة كاملة؟ يرجع إلى الباقة المجانية فورًا، ولا يمكن التراجع." : "إلغاء اشتراك " + name + " الآن بدون استرداد؟ يرجع إلى الباقة المجانية فورًا.";
    if (await change(msg, "/admin/cancel", { uid: u.uid, refund }, (r) => (r.refunded ? "أُلغي الاشتراك وسيُسترد المبلغ" : "أُلغي الاشتراك"))) users();
  }

  // ---------- prices ----------
  function prices() {
    const box = $("pricesBody");
    return load(box, "/admin/prices", {}, (d) => {
      const rows = ["monthly", "yearly", "lifetime"].filter((p) => d.prices[p]).map((plan) => {
        const x = d.prices[plan], r = el("div", "price"), left = el("div"), inp = el("input"); inp.inputMode = "decimal"; inp.setAttribute("aria-label", "السعر الجديد لـ " + planName[plan]);
        inp.placeholder = (x.amount / Math.pow(10, digits(x.currency))).toFixed(digits(x.currency));
        left.append(el("div", "", planName[plan] + (x.interval ? " (" + (x.interval === "year" ? "كل سنة" : "كل شهر") + ")" : " (دفعة واحدة)")), el("div", "amt", money(x.amount, x.currency)), el("div", "dim ltr", x.id));
        const save = btn("غيّر السعر", "red", async () => {
          const m = toMinor(inp.value, x.currency); if (!(m > 0)) return toast("اكتب السعر الجديد أولًا");
          if (await change("السعر الجديد لـ " + planName[plan] + ": " + money(m, x.currency) + "؟\nيُطبَّق على المشتركين الجدد فقط.", "/admin/price", { plan, amount: String(m) }, (a) => (a.codesFailed ? "تغيّر السعر، لكن راجع أكواد الخصم: قد لا تعمل مع السعر الجديد" : "تغيّر السعر"), save)) prices();
        });
        r.append(left, inp, save); return r;
      });
      box.replaceChildren(...(rows.length ? rows : [note("لا توجد أسعار: أضف أرقامها (pri_…) في services.json.")]));
    });
  }

  // ---------- discount codes ----------
  $("dRecur").onchange = () => { $("dMonthsL").hidden = !$("dRecur").checked; };
  $("dMake").onclick = async () => {
    const type = $("dType").value, code = $("dCode").value.trim().toUpperCase(), plans = [...document.querySelectorAll(".dPlan:checked")].map((x) => x.value); let amount = $("dAmount").value.trim().replace(",", ".");
    if (!/^[A-Z0-9_-]{3,32}$/.test(code)) return toast("اكتب الكود: 3 أحرف على الأقل، إنجليزية وأرقام وشرطة فقط");
    if (!(Number(amount) > 0) || (type !== "flat" && Number(amount) > 100)) return toast(type === "flat" ? "اكتب مبلغ الخصم" : "اكتب نسبة الخصم من 1 إلى 100");
    if (!plans.length) return toast("اختر باقة واحدة على الأقل");
    let off = amount + "%";
    if (type === "flat") { let cur; try { cur = Object.values((await call("/admin/prices")).prices)[0].currency; } catch (e) { return toast(why(e)); } amount = String(toMinor(amount, cur)); off = money(amount, cur); }
    const r = await change("إنشاء كود الخصم " + code + " بقيمة " + off + "؟", "/admin/discount", { code, type, amount, limit: Number($("dLimit").value) || 0, expires: endOf($("dExpires").value), recur: $("dRecur").checked, months: Number($("dMonths").value) || 0, plans, note: $("dNote").value.trim() }, "أُنشئ الكود " + code, $("dMake"));
    if (r) { ["dCode", "dAmount", "dLimit", "dExpires", "dNote", "dMonths"].forEach((i) => { $(i).value = ""; }); disc(); }
  };
  const off = (b) => el("span", "badge" + (b === "فعّال" ? " pro" : ""), b);
  function disc() {
    const box = $("discBody");
    return load(box, "/admin/discounts", {}, (d) => {
      const l = d.discounts || []; if (!l.length) return box.replaceChildren(note("لا أكواد خصم بعد."));
      box.replaceChildren(table(["الكود", "الخصم", "الباقات", "الاستخدام", "ينتهي", "الحالة", ""], l.map((x) => {
        const tr = el("tr"), c = el("td"), st = el("td"), a = el("td"); c.append(el("code", "", x.code)); if (x.note && x.note !== x.code) c.append(el("div", "dim", x.note)); st.append(off(x.status === "active" ? "فعّال" : "موقوف"));
        if (x.status === "active") a.append(btn("أوقف", "small bad", async () => { if (await change("إيقاف الكود " + x.code + "؟ لا يمكن تفعيله مرة أخرى.", "/admin/discount/off", { id: x.id }, "أُوقف الكود")) disc(); }));
        tr.append(c, el("td", "", (x.type === "percentage" ? x.amount + "%" : money(x.amount, x.currency)) + (x.recur ? (x.months ? " · " + x.months + " دورات" : " · كل تجديد") : " · أول دفعة")), el("td", "", x.plans.length ? x.plans.map((p) => planName[p]).join("، ") : "الكل"), el("td", "ltr", x.used + (x.limit ? " / " + x.limit : "")), el("td", "", day(x.expires)), st, a); return tr;
      })));
    });
  }

  // ---------- gift codes ----------
  $("gMake").onclick = async () => {
    const count = Number($("gCount").value) || 1, code = $("gCode").value.trim().toUpperCase();
    if (code && count !== 1) return toast("الكود الذي تختاره يكون كودًا واحدًا: اجعل العدد 1");
    const r = await change("إنشاء " + (code || count + " كود") + " هدية؟", "/admin/gift", { days: Number($("gDays").value), count, uses: Number($("gUses").value) || 1, expires: endOf($("gExpires").value), code, note: $("gNote").value.trim() }, "أُنشئت الأكواد", $("gMake"));
    if (!r) return; const codes = el("div", "codes"); r.codes.forEach((c) => codes.append(el("code", "", c)));
    $("gMade").replaceChildren(el("p", "sub", "أُنشئ " + r.codes.length + " كود:"), codes, btn("انسخ الكل", "small", () => navigator.clipboard.writeText(r.codes.join("\n")).then(() => toast("نُسخت الأكواد"), () => toast("تعذّر النسخ: حدّد الأكواد وانسخها"))));
    $("gCode").value = ""; $("gNote").value = ""; gifts();
  };
  function gifts() {
    const box = $("giftsBody");
    return load(box, "/admin/gifts", {}, (d) => {
      const l = d.gifts || []; if (!l.length) return box.replaceChildren(note("لا أكواد هدايا بعد."));
      box.replaceChildren(table(["الكود", "المدة", "الاستخدام", "صالح حتى", "أُنشئ", "الحالة", ""], l.map((g) => {
        const tr = el("tr"), c = el("td"), st = el("td"), a = el("td"); c.append(el("code", "", g.code)); if (g.note) c.append(el("div", "dim", g.note));
        st.append(off(!g.active ? "موقوف" : (g.uses || 0) >= g.maxUses ? "استُخدم" : g.expiresAt && g.expiresAt < Date.now() ? "انتهى" : "فعّال"));
        if (g.active) a.append(btn("أوقف", "small bad", async () => { if (await change("إيقاف الكود " + g.code + "؟ من استخدمه يبقى معه Pro حتى نهاية مدته.", "/admin/gift/off", { code: g.code }, "أُوقف الكود")) gifts(); }));
        tr.append(c, el("td", "", g.days ? g.days + " يوم" : "مدى الحياة"), el("td", "ltr", (g.uses || 0) + " / " + g.maxUses), el("td", "", day(g.expiresAt)), el("td", "", day(g.createdAt)), st, a); return tr;
      })));
    });
  }

  // ---------- problem reports ----------
  function reports() {
    const box = $("reportsBody");
    return load(box, "/admin/reports", {}, (d) => {
      $("noMail").hidden = d.mail !== false; const l = d.reports || []; if (!l.length) return box.replaceChildren(note("لا بلاغات بعد."));
      box.replaceChildren(...l.map((x) => {
        const c = el("div", "box" + (x.done ? " done" : ""));
        c.append(el("p", "sub", when(x.at) + " · " + (x.version || "—") + " · " + (x.os || "—") + (x.mailed ? "" : " · لم يُرسل بالإيميل")), el("p", "report", x.text));
        if (x.email) { const a = el("a", "ltr", x.email); a.href = "mailto:" + encodeURIComponent(x.email); c.append(a); }
        if (!x.done) { const r = el("div", "row"); r.append(btn("تم", "small", async () => { if (await change("تعليم هذا البلاغ «تم»؟", "/admin/report/done", { id: x.id }, "تم")) reports(); })); c.append(r); }
        return c;
      }));
    });
  }

  // ---------- the announcement ----------
  let img = "", offer = true;
  function offerFace() { $("oState").textContent = offer ? "تظهر الآن" : "مطفأة الآن"; $("oFlip").textContent = offer ? "أطفئها" : "شغّلها"; $("oFlip").className = offer ? "" : "red"; $("oFlip").disabled = false; }
  $("oFlip").onclick = async () => {
    const r = await change(offer ? "إطفاء نافذة الاشتراك؟ لن تظهر عند تشغيل البرنامج القادم." : "تشغيل نافذة الاشتراك؟ ستظهر لأصحاب الباقة المجانية عند كل تشغيل.", "/admin/startup/save", { offer: !offer }, offer ? "أُطفئت النافذة" : "اشتغلت النافذة", $("oFlip")); if (r) { offer = r.offer; offerFace(); }
  };
  function prev() { $("aPrev").hidden = !img; if (img) $("aPrev").src = img; else $("aPrev").removeAttribute("src"); }
  async function announce() {
    $("aMsg").textContent = "جارٍ التحميل…";
    try { const d = await call("/admin/announce"); offer = d.offer !== false; offerFace(); $("oMsg").textContent = ""; img = d.img || ""; $("aText").value = d.text || ""; $("aOn").checked = !!d.on; $("aMsg").textContent = d.id ? "آخر حفظ: " + when(d.id) : ""; prev(); } catch (e) { $("aMsg").textContent = $("oMsg").textContent = why(e); }
  }
  // the picked picture, at most 1200 px wide, as a JPEG small enough to keep in one document
  $("aFile").onchange = () => {
    const file = $("aFile").files[0]; if (!file) return;
    const im = new Image(), url = URL.createObjectURL(file);
    im.onload = () => {
      const w = Math.min(1200, im.naturalWidth), h = Math.round(im.naturalHeight * w / im.naturalWidth), cv = document.createElement("canvas"), g = cv.getContext("2d"); cv.width = w; cv.height = h; g.fillStyle = "#fff"; g.fillRect(0, 0, w, h); g.drawImage(im, 0, 0, w, h);
      let q = 0.85, out = cv.toDataURL("image/jpeg", q); while (out.length > 900000 && q > 0.4) { q -= 0.15; out = cv.toDataURL("image/jpeg", q); }
      URL.revokeObjectURL(url); if (out.length > 900000) return toast(why(new Error("too_big"))); img = out; prev();
    };
    im.onerror = () => { URL.revokeObjectURL(url); toast(why(new Error("img"))); };
    im.src = url;
  };
  $("aClear").onclick = () => { img = ""; $("aFile").value = ""; prev(); };
  $("aSave").onclick = async () => {
    const on = $("aOn").checked, text = $("aText").value.trim(); if (on && !img && !text) return toast("أضف صورة أو نصًا أولًا");
    const r = await change(on ? "حفظ الإعلان؟ يظهر للمستخدمين عند التشغيل القادم." : "حفظ الإعلان موقوفًا؟", "/admin/announce/save", { on, img, text }, "حُفظ الإعلان", $("aSave")); if (r) $("aMsg").textContent = "آخر حفظ: " + when(r.id);
  };

  // ---------- log of changes ----------
  function log() {
    const box = $("logBody");
    return load(box, "/admin/log", {}, (d) => {
      const l = d.log || []; if (!l.length) return box.replaceChildren(note("لا تغييرات بعد."));
      box.replaceChildren(table(null, l.map((x) => { const tr = el("tr"); tr.append(el("td", "", when(x.at)), el("td", "", whatName[x.what] || x.what), el("td", "dim ltr", JSON.stringify(x.data)), el("td", "dim", x.by)); return tr; })));
    });
  }
  // prices, discount codes and gift codes share one page
  const plans = () => { prices(); disc(); gifts(); };
  return { over, users, plans, reports, announce, log };
}
