// Small parts every tab uses. Every text is set as text, never as HTML: names, emails and sounds come from users.
export const $ = (id) => document.getElementById(id);
export const LOC = "ar-u-nu-latn";

let toastT;
export function toast(t) { const e = $("toast"); e.textContent = t; e.classList.add("show"); clearTimeout(toastT); toastT = setTimeout(() => e.classList.remove("show"), 3600); }
export function el(tag, cls, text) { const e = document.createElement(tag); if (cls) e.className = cls; if (text != null) e.textContent = text; return e; }
export const note = (t) => el("p", "note", t);
export function btn(t, cls, on) { const b = el("button", cls, t); b.type = "button"; b.onclick = on; return b; }
export function table(heads, rows) {
  const t = el("table", "table"), tb = el("tbody"); tb.append(...rows);
  if (heads) { const tr = el("tr"), th = el("thead"); heads.forEach((h) => tr.append(el("th", "", h))); th.append(tr); t.append(th); }
  t.append(tb); return t;
}

// money: Paddle amounts are in the smallest unit (cents)
export const digits = (c) => { try { return new Intl.NumberFormat("en", { style: "currency", currency: c }).resolvedOptions().maximumFractionDigits; } catch (e) { return 2; } };
// an amount always reads left to right, even inside an Arabic sentence
export const money = (minor, c) => { if (!c) return "—"; const n = Number(minor || 0) / Math.pow(10, digits(c)); let s; try { s = new Intl.NumberFormat("en-US", { style: "currency", currency: c }).format(n); } catch (e) { s = n.toFixed(2) + " " + c; } return "\u2066" + s + "\u2069"; };
export const toMinor = (major, c) => Math.round(Number(String(major).replace(",", ".")) * Math.pow(10, digits(c)));
export const day = (t) => (t ? new Date(t).toLocaleDateString(LOC, { year: "numeric", month: "short", day: "numeric" }) : "—");
export const when = (t) => new Date(Number(t)).toLocaleString(LOC);
export const endOf = (v) => (v ? new Date(v + "T23:59:59").getTime() : 0);

const errors = {
  signin: "انتهت الجلسة. سجّل الدخول مرة أخرى.", not_admin: "هذا القسم لصاحب Jesse Mode فقط.", payment: "رفضت Paddle الطلب. السبب في سجل الخادم: Netlify ‹ موقع الدفع ‹ Logs ‹ Functions.",
  bad_code: "الكود غير صالح: أحرف إنجليزية وأرقام وشرطة فقط.", code_taken: "هذا الكود مستخدم من قبل (حتى لو كان موقوفًا). اختر اسمًا آخر.", amount: "القيمة غير صحيحة.", no_user: "المستخدم غير موجود.",
  gift: "قيم الهدية غير صحيحة.", pin: "PIN غير صحيح.", pin_first: "اختر PIN أولًا من زر «اختيار PIN».", pin_locked: "محاولات خاطئة كثيرة: الإجراءات مقفلة 15 دقيقة.", pin_new: "PIN سهل أو غير صحيح. اختر من 4 إلى 8 أرقام، وليس مثل 1234 أو 1111.",
  plan: "الباقة غير موجودة في services.json أو في Paddle.", server: "خطأ في الخادم. التفاصيل في Netlify ‹ موقع الدفع ‹ Logs ‹ Functions.", busy: "طلبات كثيرة، انتظر قليلًا.",
  too_big: "الصورة كبيرة جدًا. اختر صورة أصغر.", img: "الصورة غير صالحة.", limit: "عدد كبير من الطلبات."
};
export const why = (e) => errors[e.message] || (e instanceof TypeError ? "تعذّر الوصول إلى الخادم. تأكد من الإنترنت، ومن أن موقع الدفع منشور." : "تعذّر: " + e.message);

// A question before a change. With `pin`, it asks for a PIN and gives it back; without, it gives true. Null when the answer is no.
// The PIN is checked on the server and never kept in the page.
export function ask(msg, pin) {
  return new Promise((done) => {
    const box = $("ask"), inp = $("askPin"), was = document.activeElement;
    $("askMsg").textContent = msg; inp.value = ""; inp.hidden = !pin; inp.placeholder = pin || ""; inp.setAttribute("aria-label", pin || "");
    const end = (v) => { box.hidden = true; inp.value = ""; $("askForm").onsubmit = $("askNo").onclick = box.onclick = box.onkeydown = null; if (was && was.focus) was.focus(); done(v); };
    $("askForm").onsubmit = (e) => { e.preventDefault(); if (!pin) return end(true); const p = inp.value.trim(); if (/^[0-9]{4,8}$/.test(p)) end(p); else inp.focus(); };
    $("askNo").onclick = () => end(null);
    box.onclick = (e) => { if (e.target === box) end(null); };
    box.onkeydown = (e) => { // Escape says no; Tab stays inside the question
      if (e.key === "Escape") return end(null); if (e.key !== "Tab") return;
      const all = [inp, $("askYes"), $("askNo")].filter((x) => !x.hidden), i = all.indexOf(document.activeElement); e.preventDefault(); all[(i + (e.shiftKey ? all.length - 1 : 1)) % all.length].focus();
    };
    box.hidden = false; (pin ? inp : $("askYes")).focus();
  });
}
