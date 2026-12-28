// The page with all four apps: the sample, the letters that move with it, the theme button, which app fits this device,
// and what the 3D scene needs to know (scene.js, loaded after the page is readable).
(function () {
  "use strict";
  const $ = (id) => document.getElementById(id), root = document.documentElement, still = matchMedia("(prefers-reduced-motion: reduce)"), clamp = (v) => Math.max(0, Math.min(1, v));
  $("theme").onclick = () => {
    const t = root.dataset.shown === "dark" ? "light" : "dark";
    root.setAttribute("data-theme", t); root.setAttribute("data-shown", t);
    try { localStorage.setItem("untune.theme", t); } catch (e) { /* private mode */ }
  };
  matchMedia("(prefers-color-scheme: dark)").addEventListener("change", (e) => { if (!root.dataset.theme) root.setAttribute("data-shown", e.matches ? "dark" : "light"); });

  const ua = navigator.userAgent, mine = /Android/.test(ua) ? "android" : /Windows/.test(ua) ? "windows" : /iPhone|iPad/.test(ua) ? "web" : /Chrome/.test(ua) ? "extension" : "web", main = $(mine).querySelector(".btn");
  $(mine).classList.add("here");
  { const a = $("mine"); if (mine !== "web") { a.textContent = main.textContent; a.href = main.getAttribute("href"); if (main.hasAttribute("download")) a.setAttribute("download", ""); } else a.textContent = "See all four apps"; }
  // ---- all four in one place: the one for this device is marked, and they lean towards the pointer
  for (const k of document.querySelectorAll(".key")) {
    if (k.dataset.app === mine) { k.classList.add("here"); const t = document.createElement("span"); t.className = "fits"; t.textContent = "For this device"; k.querySelector("b").after(t); }
    k.addEventListener("pointermove", (e) => { if (still.matches || e.pointerType !== "mouse") return; const r = k.getBoundingClientRect(); k.style.setProperty("--ry", (((e.clientX - r.left) / r.width - 0.5) * 16).toFixed(1) + "deg"); k.style.setProperty("--rx", ((0.5 - (e.clientY - r.top) / r.height) * 14).toFixed(1) + "deg"); });
    k.addEventListener("pointerleave", () => { k.style.removeProperty("--rx"); k.style.removeProperty("--ry"); });
  }

  // ---- letters
  const cut = (el, words) => { let i = 0; const out = el.textContent.split(" ").map((w) => { const s = document.createElement("span"); s.className = "w"; for (const ch of w) { const c = document.createElement("span"); c.className = "c"; c.textContent = ch; c.style.setProperty("--i", i++); s.append(c); } return s; }); el.replaceChildren(...out.flatMap((w, n) => (n ? [words ? " " : Object.assign(document.createElement("span"), { className: "c gap", textContent: " " }), w] : [w]))); };
  document.querySelectorAll(".line").forEach((l) => cut(l, false));
  document.querySelectorAll("main h2, main h3").forEach((h) => { const said = document.createElement("span"), seen = document.createElement("span"); said.className = "said"; said.textContent = seen.textContent = h.textContent; seen.setAttribute("aria-hidden", "true"); cut(seen, true); h.replaceChildren(said, seen); });
  const keep = [...document.querySelectorAll(".keep .c")], lose = [...document.querySelectorAll(".lose .c")];

  // ---- the parts of the page
  const parts = [...document.querySelectorAll("[data-part]")];
  if ("IntersectionObserver" in window && !still.matches) {
    const io = new IntersectionObserver((all) => { for (const e of all) e.target.classList.toggle("wait", !e.isIntersecting); }, { rootMargin: "-6% 0px -12% 0px" });
    document.querySelectorAll(".panel").forEach((p) => { if (p.querySelector("h2, h3")) { p.classList.add("wait"); io.observe(p); } });
  }
  let middles = []; const room = { top: 66, low: 300 };
  const measure = () => { middles = parts.map((p) => { const r = p.getBoundingClientRect(); return r.top + scrollY + r.height / 2; }); middles[0] = Math.min(middles[0], innerHeight / 2);
    // the last part is read from its top: the logo gets the room between the menu and the words
    const n = parts.length - 1, r = parts[n].getBoundingClientRect(), top = r.top + scrollY; middles[n] = Math.min(middles[n], top + innerHeight / 2);
    room.low = r.bottom + scrollY - parseFloat(getComputedStyle(parts[n]).paddingBottom) - parts[n].firstElementChild.offsetHeight - (middles[n] - innerHeight / 2); };
  new ResizeObserver(measure).observe(document.body); addEventListener("resize", measure); measure();
  /** Where the page is: 0 in the middle of the first part, 1 in the middle of the second, and so on. */
  function place() { const y = scrollY + innerHeight / 2; let i = 0; while (i < middles.length - 2 && y > middles[i + 1]) i++; return i + clamp((y - middles[i]) / (middles[i + 1] - middles[i])); }
  function swing() { const y = scrollY + innerHeight / 2; parts.forEach((p, i) => { if (!i) return; const k = (y - middles[i]) / innerHeight, far = Math.min(1, Math.max(0, Math.abs(k) - 0.26) * 1.5) * Math.sign(k); if (Math.abs(k) < 1.3) p.style.setProperty("--k", far.toFixed(4)); }); }
  if (!still.matches) { addEventListener("scroll", swing, { passive: true }); swing(); }

  // ---- the sample: both versions play together, the buttons only choose which one is heard
  const ROWS = 200, BANDS = 28;
  let c = null, src = [], bufs = null, gain = {}, playing = false, off = 0, t0 = 0, hear = "mix", loading = null, row = 30, bars = null, touched = false;
  async function load() {
    c = new AudioContext();
    const get = async (n) => { const r = await fetch(`demo/${n}.snd`); if (!r.ok) throw new Error(r.status); return c.decodeAudioData(await r.arrayBuffer()); };
    const [mix, voice] = await Promise.all([get("mix"), get("voice")]);
    bufs = { mix, voice };
    for (const k in bufs) { gain[k] = c.createGain(); gain[k].gain.value = k === hear ? 1 : 0; gain[k].connect(c.destination); }
  }
  const length = () => Math.min(bufs.mix.duration, bufs.voice.duration);
  function start() {
    off = ((((row % ROWS) + ROWS) % ROWS) / ROWS) * length(); t0 = c.currentTime + 0.05;                    // from the row that is at the gate
    src = Object.keys(bufs).map((k) => { const s = c.createBufferSource(); s.buffer = bufs[k]; s.loop = true; s.loopEnd = length(); s.connect(gain[k]); s.start(t0, off); return s; });
    playing = true;
  }
  function stop() { row = heard(); for (const s of src) { s.stop(); s.disconnect(); } src = []; playing = false; }
  const heard = () => (((off + Math.max(0, c.currentTime - t0 - (c.outputLatency || 0))) % length()) / length()) * ROWS;

  function show() { $("play").classList.toggle("on", playing); $("play").setAttribute("aria-label", playing ? "Pause the sample" : "Play the sample"); }
  function choose(id) { hear = id; link.on = id === "voice"; root.classList.toggle("voiced", link.on); for (const b of $("hear").children) b.setAttribute("aria-pressed", String(b.dataset.id === id)); if (c) for (const k in gain) gain[k].gain.setTargetAtTime(k === id ? 1 : 0, c.currentTime, 0.02); }
  $("play").onclick = async () => {
    touched = true;
    if (playing) { stop(); return show(); }
    try { await (loading = loading || load()); await c.resume(); if (!playing) start(); $("demoText").textContent = "Press play, then switch while it plays."; } catch (e) { loading = null; $("demoText").textContent = "The sample could not be loaded. Check the connection and try again."; }
    show();
  };
  $("hear").onclick = (e) => { const id = e.target.dataset.id; if (!id) return; touched = true; choose(id); if (!playing) $("play").click(); };
  document.addEventListener("visibilitychange", () => { if (document.hidden && playing) { stop(); show(); } });

  // ---- the letters dance: "Keep the voice" with the voice, "lose the music" with the music
  let sound = null, moving = false;
  const level = (r, b, k) => sound[(((Math.floor(r) % ROWS) + ROWS) % ROWS) * BANDS * 2 + b * 2 + k] / 255;
  function dance(r) {
    if (!sound || still.matches || scrollY > innerHeight) return;
    if (!playing && !moving) return; moving = playing;
    const move = (set, value) => set.forEach((el, i) => { const v = playing ? value(Math.min(BANDS - 1, 3 + Math.floor((i * 20) / set.length))) : 0; el.style.setProperty("--s", (1 + v * 0.34).toFixed(3)); el.style.setProperty("--y", (v * -0.05).toFixed(3) + "em"); });
    move(keep, (b) => level(r, b, 1)); move(lose, (b) => (link.on ? 0 : level(r, b, 0) - level(r, b, 1)));
  }

  const picture = fetch("demo/sound.txt").then((r) => (r.ok ? r.text() : "")).then((t) => (sound = t ? Uint8Array.from(atob(t.trim()), (x) => x.charCodeAt(0)) : null)).catch(() => null);

  // ---- the scene
  const link = window.UnTuneScene = {
    on: false, sound: picture, place, room, row: () => (playing ? heard() : null), idle: (r) => { if (!playing) row = r; dance(r); },
    tags: [{ el: $("tagMusic"), at: [-4.6, 8.2, -7] }, { el: $("tagVoice"), at: [4.4, -1.3, 9] }],
    // the one thing the page does by itself: after the opening it switches UnTune on, so that the music is seen leaving
    arrived: () => setTimeout(() => { if (!touched) choose("voice"); }, still.matches ? 0 : 700),
    lost: flat,
  };
  function flat() {                                             // no 3D here
    if (bars) return; root.classList.add("flat"); $("bars").hidden = false; bars = new UnTune.Bars($("bars")); measure();
    let last = 0, drawn = false;
    const draw = (t) => {
      requestAnimationFrame(draw); if (!sound || t - last < 40 || (!playing && drawn)) return; last = t; drawn = !playing;
      const r = playing ? heard() : row; for (let b = 0; b < BANDS; b++) { bars.toAll[b] = level(r, b, 0); bars.toVoice[b] = level(r, b, 1); } bars.wake(); dance(r);
    };
    requestAnimationFrame(draw); if (!touched) choose("voice");
  }
  const can = () => { try { return !!document.createElement("canvas").getContext("webgl2"); } catch (e) { return false; } };
  if (!can() || /[?&]flat\b/.test(location.search)) flat();
  else import("./scene.js").then((m) => m.start($("stage"), link)).catch((e) => { console.warn("no 3D:", e && e.message); flat(); });
})();
