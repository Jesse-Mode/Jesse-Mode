// The community library: the sounds people sent, waiting, accepted or refused. Straight from Firestore: its rules let only reviewers in.
import { collection, getDocs, doc, getDoc, updateDoc, deleteDoc } from "https://www.gstatic.com/firebasejs/10.12.2/firebase-firestore.js";
import { $, el, note, btn, toast, ask } from "./ui.js";

// what the first bytes say the file is: only sound files pass (the same check as the app)
export function kind(b) {
  if (!b || b.length < 12) return null;
  const at = (i, s) => [...s].every((ch, k) => b[i + k] === ch.charCodeAt(0));
  if (at(0, "RIFF") && at(8, "WAVE")) return "wav";
  if (at(0, "fLaC")) return "flac";
  if (at(4, "ftyp") && (at(8, "M4A ") || at(8, "M4B "))) return "m4a";
  if (at(0, "ID3") || (b[0] === 0xFF && (b[1] & 0xE0) === 0xE0)) return "mp3";
  return null;
}
const types = { mp3: "audio/mpeg", wav: "audio/wav", m4a: "audio/mp4", flac: "audio/flac" };

export function library(db) {
  let show = "pending", rows = [], playing = null; const picked = new Set();
  const pics = new Map(), sounds = new Map(); // pictures and sounds already fetched, by id
  const tabs = document.querySelectorAll("button[data-s]");
  tabs.forEach((b) => { b.onclick = () => { tabs.forEach((x) => x.classList.toggle("on", x === b)); show = b.dataset.s; picked.clear(); draw(); }; });
  $("libFind").oninput = draw;

  // every sound, of every state, read once; the buttons only filter it
  async function load() {
    const list = $("libBody"); list.replaceChildren(note("جارٍ التحميل…")); picked.clear(); stop();
    try {
      const snap = await getDocs(collection(db, "sounds"));
      rows = snap.docs.map((d) => ({ ...d.data(), id: d.id })).sort((a, b) => String(a.name || "").localeCompare(String(b.name || ""), "ar"));
      draw();
    } catch (e) { list.replaceChildren(note("تعذّر التحميل: " + e.message)); }
  }
  const inTab = (r) => show === "all" || r.status === show;
  function visible() { const q = $("libFind").value.trim().toLowerCase(); return rows.filter((r) => inTab(r) && (!q || String(r.name || "").toLowerCase().includes(q))); }
  function draw() {
    stop();
    const n = (s) => "(" + rows.filter((r) => r.status === s).length + ")";
    $("nPending").textContent = n("pending"); $("nApproved").textContent = n("approved"); $("nAll").textContent = "(" + rows.length + ")";
    const list = $("libBody"), hits = visible();
    for (const id of [...picked]) if (!hits.some((r) => r.id === id)) picked.delete(id);
    bulk();
    if (!rows.filter(inTab).length) return list.replaceChildren(note(show === "pending" ? "لا توجد أصوات بانتظار المراجعة." : show === "approved" ? "المكتبة فارغة: لا توجد أصوات مقبولة بعد." : "لا توجد أصوات."));
    if (!hits.length) return list.replaceChildren(note("لا توجد نتائج."));
    list.replaceChildren(...hits.map(card));
  }

  // ---------- choosing several at once ----------
  function bulk() {
    const hits = visible(), sel = rows.filter((r) => picked.has(r.id));
    $("pickAll").checked = hits.length > 0 && hits.every((r) => picked.has(r.id)); $("pickAll").disabled = !hits.length;
    $("picked").textContent = sel.length ? "محدد: " + sel.length : "";
    $("okSel").disabled = !sel.some((r) => r.status !== "approved");
    $("backSel").disabled = !sel.some((r) => r.status === "approved");
    $("delSel").disabled = !sel.length;
  }
  $("pickAll").onchange = () => { const on = $("pickAll").checked; visible().forEach((r) => { if (on) picked.add(r.id); else picked.delete(r.id); }); draw(); };
  async function many(list, question, what, done) {
    if (!list.length || !(await ask(question))) return;
    ["okSel", "backSel", "delSel"].forEach((id) => { $(id).disabled = true; }); let ok = 0;
    for (const r of list) { try { await what(r); ok++; } catch (e) { console.error(e); } }
    picked.clear(); draw(); toast(done + " " + ok + " من " + list.length);
  }
  const chosen = () => rows.filter((r) => picked.has(r.id));
  const status = async (r, to) => { await updateDoc(doc(db, "sounds", r.id), { status: to }); r.status = to; };
  $("okSel").onclick = () => { const l = chosen().filter((r) => r.status !== "approved"); many(l, "قبول " + l.length + " صوت ونشرها في المكتبة؟", (r) => status(r, "approved"), "قُبل"); };
  $("backSel").onclick = () => { const l = chosen().filter((r) => r.status === "approved"); many(l, "إخفاء " + l.length + " صوت من المكتبة وإعادتها للمراجعة؟", (r) => status(r, "pending"), "أُعيد للمراجعة"); };
  $("delSel").onclick = () => { const l = chosen(); many(l, "حذف " + l.length + " صوت نهائيًا؟ تختفي من المكتبة ولا يمكن استرجاعها.", remove, "حُذف"); };
  // the sound, its picture, then the card: a deletion that stops half way can be done again
  async function remove(r) {
    await deleteDoc(doc(db, "audio", r.id)); if (r.pic) await deleteDoc(doc(db, "pics", r.id)); await deleteDoc(doc(db, "sounds", r.id));
    for (const m of [pics, sounds]) if (m.has(r.id)) { URL.revokeObjectURL(m.get(r.id)); m.delete(r.id); }
    rows = rows.filter((x) => x !== r); picked.delete(r.id);
  }

  // ---------- one sound ----------
  function stop() { if (playing) { playing.a.pause(); playing.b.textContent = "▶"; playing = null; } }
  function card(r) {
    const c = el("div", "sound" + (picked.has(r.id) ? " sel" : "")), live = r.status === "approved";
    const pick = el("input"); pick.type = "checkbox"; pick.checked = picked.has(r.id); pick.setAttribute("aria-label", "حدّد " + (r.name || ""));
    pick.onchange = () => { if (pick.checked) picked.add(r.id); else picked.delete(r.id); c.classList.toggle("sel", pick.checked); bulk(); };
    // the picture the sender chose, if any (PNG or JPEG only)
    const pic = el("img", "pic"); pic.alt = ""; pic.src = pics.get(r.id) || "logo.png";
    if (r.pic && !pics.has(r.id)) getDoc(doc(db, "pics", r.id)).then((d) => {
      if (!d.exists()) return; const b = d.data().data.toUint8Array(), png = b[0] === 0x89 && b[1] === 0x50, jpg = b[0] === 0xFF && b[1] === 0xD8;
      if (png || jpg) { const u = URL.createObjectURL(new Blob([b], { type: png ? "image/png" : "image/jpeg" })); pics.set(r.id, u); pic.src = u; }
    }).catch(() => {});
    const play = btn("▶", "play"); play.title = "استمع"; play.setAttribute("aria-label", "استمع إلى " + (r.name || ""));
    const name = el("input", "name"); name.value = r.name || ""; name.maxLength = 40; name.setAttribute("aria-label", "اسم الصوت");
    const tech = el("span", "ltr", String(r.ext || "?").toUpperCase() + " · " + Math.max(1, Math.round((r.size || 0) / 1024)) + " KB · " + String(r.uid || "").slice(0, 8)), warn = el("div", "warn"), meta = el("div", "meta"), mid = el("div"), acts = el("div", "acts");
    meta.append(el("span", "badge" + (live ? " pro" : ""), live ? "في المكتبة" : "بانتظار المراجعة"), tech); mid.append(name, meta, warn);

    play.onclick = async () => {
      const again = playing && playing.b === play; stop(); if (again) return;
      try {
        if (!sounds.has(r.id)) {
          play.textContent = "…"; const d = await getDoc(doc(db, "audio", r.id)); play.textContent = "▶";
          if (!d.exists()) { warn.textContent = "لا يوجد ملف صوت لهذا الصوت. احذفه."; return; }
          const bytes = d.data().data.toUint8Array(), k = kind(bytes); if (!k) { warn.textContent = "تحذير: هذا الملف ليس صوتًا. احذفه."; return; }
          sounds.set(r.id, URL.createObjectURL(new Blob([bytes], { type: types[k] })));
        }
        stop(); const a = new Audio(sounds.get(r.id)); a.onended = stop;
        a.onloadedmetadata = () => { if (isFinite(a.duration) && !tech.dataset.len) { tech.dataset.len = 1; tech.textContent += " · " + a.duration.toFixed(1) + " s"; } };
        playing = { a, b: play }; play.textContent = "■"; await a.play();
      } catch (e) { if (e.name === "AbortError") return; stop(); play.textContent = "▶"; warn.textContent = "تعذّر التشغيل: " + e.message; }
    };
    name.onchange = async () => {
      const v = name.value.trim(); if (!v) { name.value = r.name; return; }
      try { await updateDoc(doc(db, "sounds", r.id), { name: v }); r.name = v; toast("حُفظ الاسم"); } catch (e) { toast("تعذّر الحفظ: " + e.message); name.value = r.name; }
    };
    const yes = btn(live ? "أعده للمراجعة" : "اقبل", live ? "" : "red", async () => {
      yes.disabled = no.disabled = true;
      try { await status(r, live ? "pending" : "approved"); draw(); toast(live ? "اختفى الصوت من المكتبة ورجع للمراجعة" : "قُبل الصوت وظهر في المكتبة"); } catch (e) { yes.disabled = no.disabled = false; toast("تعذّر: " + e.message); }
    });
    const no = btn(live ? "احذف من المكتبة" : "ارفض واحذف", "bad", async () => {
      if (!(await ask("حذف «" + (r.name || "") + "» نهائيًا؟ لا يمكن استرجاعه."))) return;
      yes.disabled = no.disabled = true;
      try { await remove(r); draw(); toast("حُذف الصوت"); } catch (e) { yes.disabled = no.disabled = false; toast("تعذّر الحذف: " + e.message); }
    });
    acts.append(yes, no); c.append(pick, pic, play, mid, acts); return c;
  }
  return load;
}
