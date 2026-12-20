// Signing in, and who sees what. admins/{uid} in Firestore decides: no document, nothing; a document, the library; pro: true, everything.
// The server and the Firestore rules check the same thing again on every request: hiding a tab here is only for tidiness.
import { initializeApp } from "https://www.gstatic.com/firebasejs/10.12.2/firebase-app.js";
import { getAuth, GoogleAuthProvider, signInWithPopup, onAuthStateChanged, signOut } from "https://www.gstatic.com/firebasejs/10.12.2/firebase-auth.js";
import { getFirestore, doc, getDoc } from "https://www.gstatic.com/firebasejs/10.12.2/firebase-firestore.js";
import { $, el, toast, ask, why } from "./ui.js";
import { owner } from "./owner.js";
import { library } from "./library.js";

const API = "{{api}}", PROJECT = "{{fbProject}}", KEY = "{{fbKey}}", DATABASE = "{{fbDatabase}}";

if (!KEY || !PROJECT || !API) {
  $("in").disabled = true; $("gateMsg").textContent = "لم يُربط الموقع بعد: املأ firebase و sites.pay في الملف services.json ثم انشر الموقع من جديد.";
} else {
  const app = initializeApp({ apiKey: KEY, authDomain: PROJECT + ".firebaseapp.com", projectId: PROJECT }), auth = getAuth(app), db = getFirestore(app, DATABASE);
  async function call(path, body) {
    const t = await auth.currentUser.getIdToken();
    const r = await fetch(API + path, { method: "POST", headers: { "Content-Type": "application/json", Authorization: "Bearer " + t }, body: JSON.stringify(body || {}) });
    const j = await r.json().catch(() => ({}));
    if (!r.ok) throw new Error(j.error || String(r.status));
    return j;
  }

  // ---------- the menu ----------
  const loaders = Object.assign(owner(call), { lib: library(db) }); let tab = "lib";
  const tabs = [...document.querySelectorAll("#tabs button[data-t]")];
  function open(t) {
    tab = t;
    for (const b of tabs) { b.classList.toggle("on", b.dataset.t === t); b.setAttribute("aria-selected", b.dataset.t === t); b.tabIndex = b.dataset.t === t ? 0 : -1; }
    document.querySelectorAll("section[data-p]").forEach((s) => { s.hidden = s.dataset.p !== t; });
    $("t-" + t).scrollIntoView({ block: "nearest", inline: "nearest" }); // on a phone the menu is a row that scrolls
    loaders[t]();
  }
  for (const b of tabs) {
    b.onclick = () => open(b.dataset.t);
    b.onkeydown = (e) => { // the arrows move in the menu: up and down beside the page, left and right when it is a row (the page reads from right to left)
      const d = { ArrowDown: 1, ArrowLeft: 1, ArrowUp: -1, ArrowRight: -1 }[e.key]; if (!d) return; e.preventDefault(); const on = tabs.filter((x) => !x.hidden), n = on[(on.indexOf(b) + d + on.length) % on.length]; n.focus(); open(n.dataset.t);
    };
  }
  $("again").onclick = () => loaders[tab]();

  // ---------- the PIN ----------
  let hasPin = true;
  function pinFace() { $("pinText").textContent = hasPin ? "تغيير PIN" : "اختيار PIN"; $("pinBtn").classList.toggle("red", !hasPin); }
  async function choosePin() {
    let pin; if (hasPin) { pin = await ask("تغيير PIN لوحة التحكم.\nاكتب PIN الحالي:", "PIN الحالي"); if (!pin) return; }
    const a = await ask((hasPin ? "" : "اختر PIN للوحة التحكم. يُطلب منك قبل كل تغيير: سعر أو كود أو إلغاء اشتراك.\n") + "اكتب PIN الجديد (من 4 إلى 8 أرقام):", "PIN الجديد"); if (!a) return;
    const b = await ask("أعد كتابة PIN الجديد:", "PIN الجديد"); if (!b) return;
    if (a !== b) return toast("لم يتطابق PIN الجديد. حاول مرة أخرى.");
    try { await call("/admin/pin", { pin, newPin: a }); toast(hasPin ? "تغيّر PIN" : "حُفظ PIN"); hasPin = true; pinFace(); } catch (e) { toast(why(e)); }
  }
  $("pinBtn").onclick = choosePin;

  // ---------- who signed in ----------
  $("in").onclick = () => signInWithPopup(auth, new GoogleAuthProvider()).catch((e) => {
    if (e.code === "auth/popup-closed-by-user" || e.code === "auth/cancelled-popup-request") return;
    $("gateMsg").textContent = e.code === "auth/unauthorized-domain" ? "هذا العنوان غير مسموح في Firebase. أضفه في Firebase ‹ Authentication ‹ Settings ‹ Authorized domains: " + location.hostname : e.code === "auth/popup-blocked" ? "المتصفح منع نافذة الدخول. اسمح بالنوافذ المنبثقة لهذا الموقع وحاول مرة أخرى." : "تعذّر تسجيل الدخول: " + e.message;
  });
  $("out").onclick = () => signOut(auth);

  let turn = 0;
  onAuthStateChanged(auth, async (user) => {
    const mine = ++turn, m = $("gateMsg");
    $("out").hidden = !user; $("again").hidden = true; $("who").textContent = user ? user.email || user.displayName || "" : "";
    $("panel").hidden = true; $("gate").hidden = false; $("in").hidden = !!user; m.textContent = user ? "لحظة…" : "";
    if (!user) return;
    let who; try { who = await getDoc(doc(db, "admins", user.uid)); } catch (e) { if (mine === turn) m.textContent = "تعذّر الوصول إلى Firebase: " + e.message; return; }
    if (mine !== turn) return; // signed out, or in with another account, meanwhile
    if (!who.exists()) { // the user id to add to admins in the Firebase console
      m.replaceChildren("هذا الحساب ليس من فريق Jesse Mode. لتضيفه: Firebase ‹ Firestore ‹ مجموعة admins ‹ مستند جديد رقمه: ", el("code", "", user.uid), " . وللمالك أضف فيه الحقل pro من نوع boolean وقيمته true.");
      return;
    }
    const boss = who.data().pro === true; m.textContent = "";
    for (const b of tabs) b.hidden = !boss && b.dataset.t !== "lib"; $("pinBtn").hidden = !boss;
    $("gate").hidden = true; $("panel").hidden = $("again").hidden = false; open(boss ? "over" : "lib");
    if (boss) try { hasPin = (await call("/admin/me")).pin; pinFace(); if (!hasPin && mine === turn) choosePin(); } catch (e) { toast(why(e)); }
  });
}
