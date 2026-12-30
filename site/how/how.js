// "Inside UnTune": the machine. It shows a recording of V19 (run.txt, made by tools/make_run.py) in two speeds:
// slow motion, one block of 11.6 ms after the other, and real speed together with the sound.
(function () {
  "use strict";
  const $ = (id) => document.getElementById(id), root = document.documentElement, still = matchMedia("(prefers-reduced-motion: reduce)");
  const clamp = (v, a = 0, b = 1) => Math.max(a, Math.min(b, v)), ease = (p) => 1 - Math.pow(1 - clamp(p), 3), mixf = (a, b, p) => a + (b - a) * p, B = 41, SR = 44100;
  $("theme").onclick = () => { const t = root.dataset.shown === "dark" ? "light" : "dark"; root.setAttribute("data-theme", t); root.setAttribute("data-shown", t); try { localStorage.setItem("untune.theme", t); } catch (e) { /* private mode */ } look(); };
  matchMedia("(prefers-color-scheme: dark)").addEventListener("change", (e) => { if (!root.dataset.theme) { root.setAttribute("data-shown", e.matches ? "dark" : "light"); look(); } });

  const STEPS = {
    in: ["Sound in", "The app takes a slice of the sound, 11.6 milliseconds long. Voice and music are mixed in it.", "Short slices keep the delay short. The price is a hard deadline: each one has to be finished before the next arrives, or you hear a gap."],
    spec: ["Spectrum", "The slice is split into 1,025 pitches, from low on the left to high on the right.", "In the raw sound everything lies on top of everything. Side by side, the pitches can be treated one by one. To see them clearly, UnTune looks back over the last 46 milliseconds."],
    level: ["Loudness", "It notes how loud each group is, compared with the last two seconds.", "The next step evens out the volume, so that faint details can be seen. This note keeps the difference between a loud voice and a faint leftover. We added it in V19."],
    bands: ["Groups", "The pitches are gathered in 41 groups, narrow at the bottom and wide at the top.", "The low groups are only 108 Hz wide, because the voice has its pitch and most of its detail there. Forty-one small questions are easier than one huge one."],
    time: ["Memory", "For each group it remembers what came before. The newest moment is on the right.", "For one slice, a held vowel and a drum hit look alike. Over time they do not. It only looks back, never ahead, and that is why it works live."],
    cross: ["Comparison", "It compares all 41 groups with each other, upwards and downwards, at the same moment.", "A voice sounds in many groups at once. If the low ones say voice, the high ones should agree. Memory and comparison take turns, six times."],
    head: ["Decision", "It decides how far to open each group: wide for a voice, shut for music.", "This is all the network does. It never makes sound itself, so what you hear is always a filtered version of the real recording."],
    filter: ["Filter", "The openings meet the original sound. The gold drops out, the mint stays.", "For each pitch it uses this slice, the two before it, and the other stereo side. A voice in the middle is the same on both sides, and many instruments are not. That helps to tell them apart."],
    back: ["Back to sound", "The pitches that are left become a sound wave again.", "The window used here is shorter than the one at the start. That trick keeps the delay of the model at 23.2 milliseconds."],
    out: ["Voice only", "You hear the voice. On Windows, all of this takes 4 to 7 milliseconds.", "Gold is what was taken out in the last seconds, mint is what you heard. The next slice is already on its way: 86 of them pass through every second."],
  }, ORDER = Object.keys(STEPS);

  // ---- the recording
  let F = null, M = [], nF = 0, every = 3, blocks = 1;
  const FR = (t, k, b) => F[(clamp(Math.floor(t), 0, nF - 1) * 6 + k) * B + b] / 255;                          // k: whole, voice, opening, loudness, memory, comparison
  const frame = (t) => { const p = t - Math.floor(t), out = []; for (let k = 0; k < 6; k++) { const a = new Float32Array(B); for (let b = 0; b < B; b++) a[b] = mixf(FR(t, k, b), FR(t + 1, k, b), p); out.push(a); } return { mix: out[0], voice: out[1], open: out[2], level: out[3], mem: [out[4]], cmp: [out[5]], at: t }; };
  const ready = fetch("run.txt").then((r) => { if (!r.ok) throw new Error(r.status); return r.text(); }).then((t) => {
    const u = Uint8Array.from(atob(t.trim()), (x) => x.charCodeAt(0)), h = new Uint16Array(u.buffer, 0, 4), n = h[1]; nF = h[0]; every = h[2]; blocks = h[3]; F = u.subarray(8, 8 + nF * 6 * B);
    for (let i = 0, o = 8 + F.length; i < n; i++) {
      const take = (c) => { const a = Float32Array.from(u.subarray(o, o + c), (x) => x / 255); o += c; return a; }, t0 = u[o] + 256 * u[o + 1]; o += 2;
      const m = { block: t0, at: t0 / every, waveIn: take(48).map((x) => x * 2 - 1), waveOut: take(48).map((x) => x * 2 - 1), spec: take(96), mix: take(B), voice: take(B), open: take(B), level: take(B), mem: [], cmp: [] };
      for (const k of ["mem", "cmp"]) for (let l = 0; l < 6; l++) m[k].push(take(B)); M.push(m);
    }
  });

  // ---- places, wires
  const floor = $("floor"), box = {}, wires = $("wires"), six = floor.querySelector(".six"), fly = $("fly"), strip = $("strip"), PAD = 40;
  for (const e of floor.querySelectorAll(".box")) box[e.dataset.step] = { e, c: e.querySelector("canvas") };
  let path = {}, col = {}, dpr = 1, narrow = false;
  function look() { const s = getComputedStyle(root); for (const k of ["p-mint", "p-gold", "p-rest", "p-shell", "ink", "muted", "mint", "sunken", "line"]) col[k] = s.getPropertyValue("--" + k).trim(); dirty = true; }
  function layout() {
    dpr = Math.min(2, devicePixelRatio || 1); narrow = matchMedia("(max-width: 1000px)").matches;
    const f = floor.getBoundingClientRect(), R = {}; for (const k in box) { const e = box[k].e; R[k] = { l: e.offsetLeft, t: e.offsetTop, r: e.offsetLeft + e.offsetWidth, b: e.offsetTop + e.offsetHeight }; R[k].x = (R[k].l + R[k].r) / 2; R[k].y = (R[k].t + R[k].b) / 2; }
    const side = (a, b) => [[R[a].r, R[a].y], [R[b].l, R[a].y]], back = (a, b) => [[R[a].l, R[a].y], [R[b].r, R[a].y]], down = (a, b) => [[R[a].x, R[a].b], [R[b].x, R[b].t]], g = (a, b) => (R[a].b + R[b].t) / 2 + 2, turn = (a, b, y = g(a, b)) => [[R[a].x, R[a].b], [R[a].x, y], [R[b].x, y], [R[b].x, R[b].t]];
    const P = narrow ? { "in-spec": side("in", "spec"), "spec-level": turn("spec", "level"), "spec-bands": down("spec", "bands"), "level-bands": side("level", "bands"), "bands-time": turn("bands", "time", R.bands.b + 22), "time-cross": side("time", "cross"), "cross-head": turn("cross", "head"), "head-filter": side("head", "filter"), "filter-back": down("filter", "back"), "back-out": back("back", "out"),
      "by": [[R.spec.r, R.spec.y], [f.width - 6, R.spec.y], [f.width - 6, R.filter.y], [R.filter.r, R.filter.y]] }
      : { "in-spec": side("in", "spec"), "spec-level": [[R.spec.x, R.spec.t], [R.spec.x, R.level.y], [R.level.l, R.level.y]], "spec-bands": side("spec", "bands"), "level-bands": [[R.level.r, R.level.y], [R.bands.x, R.level.y], [R.bands.x, R.bands.t]], "bands-time": side("bands", "time"), "time-cross": side("time", "cross"), "cross-head": down("cross", "head"), "head-filter": back("head", "filter"), "filter-back": back("filter", "back"), "back-out": back("back", "out"),
      "by": [[R.spec.x, R.spec.b], [R.spec.x, g("spec", "filter")], [R.filter.x, g("spec", "filter")], [R.filter.x, R.filter.t]] };
    P["cross-time"] = narrow ? [[R.cross.x - 24, R.cross.t], [R.cross.x - 24, R.cross.t - 14], [R.time.x + 24, R.time.t - 14], [R.time.x + 24, R.time.t]] : [[R.cross.x, R.cross.t], [R.cross.x, R.cross.t - 30], [R.time.x, R.time.t - 30], [R.time.x, R.time.t]];
    const round = (p) => { let d = `M${p[0]}`; for (let i = 1; i < p.length - 1; i++) { const [a, b, c] = [p[i - 1], p[i], p[i + 1]], q = (m, n) => { const L = Math.hypot(n[0] - m[0], n[1] - m[1]) || 1, r = Math.min(16, L / 2); return [m[0] + ((n[0] - m[0]) * r) / L, m[1] + ((n[1] - m[1]) * r) / L]; }; d += `L${q(b, a)}Q${b} ${q(b, c)}`; } return d + `L${p[p.length - 1]}`; };
    wires.innerHTML = Object.keys(P).map((k) => `<path d="${round(P[k])}" data-w="${k}"/>`).join("") + Object.keys(P).map((k) => `<path class="glint" d="${round(P[k])}"/>`).join("");
    path = {}; for (const e of wires.querySelectorAll("[data-w]")) { const L = e.getTotalLength(), pts = []; for (let i = 0; i <= 60; i++) { const q = e.getPointAtLength((L * i) / 60); pts.push([q.x, q.y]); } path[e.dataset.w] = { L, pts }; }
    const top = P["cross-time"]; six.style.left = (R.time.x + R.cross.x) / 2 + "px"; six.style.top = (narrow ? R.time.t - 17 : top[1][1]) + "px";
    for (const c of [...Object.values(box).map((x) => x.c), fly, strip]) { const w = Math.round(c.clientWidth * dpr), h = Math.round(c.clientHeight * dpr); if (c.width !== w || c.height !== h) { c.width = w; c.height = h; } }
    dirty = true;
  }

  // ---- drawing. Everything in css pixels
  const rr = (g, x, y, w, h, c, a = 1) => { if (h <= 0 || w <= 0) return; g.globalAlpha = a; g.fillStyle = c; g.beginPath(); g.roundRect(x, y, w, h, Math.min(w, h) / 2); g.fill(); g.globalAlpha = 1; };
  const wave = (g, w, h, v, c, p) => { const n = v.length, s = (w - 20) / n; for (let i = 0; i < n; i++) { const q = ease(p * 2.2 - i / n), y = Math.max(2.5, Math.abs(v[i]) * (h - 24) * q); rr(g, 10 + i * s, h / 2 - y / 2, Math.max(2, s * 0.62), y, c); } };
  const cols = (w) => { const s = (w - 16) / B; return [s, Math.max(2, s * 0.7), (b) => 8 + b * s]; };
  /** One box. d: the moment, p: how far this step is (0 to 1), l: round, now: time in ms, busy: it is this step's turn */
  const DRAW = {
    in: (g, w, h, d, p) => wave(g, w, h, d.waveIn, col["p-shell"], p),
    spec(g, w, h, d, p) { const n = d.spec.length, s = (w - 16) / n; for (let i = 0; i < n; i++) { const y = Math.max(1.5, d.spec[i] * (h - 18) * ease(p * 2 - (i / n) * 0.8)); rr(g, 8 + i * s, h - 7 - y, Math.max(1, s * 0.6), y, col["p-shell"]); } },
    level(g, w, h, d, p) { const [s, bw, x] = cols(w), m = h * 0.42; rr(g, 8, m - 0.75, w - 16, 1.5, col["p-rest"]); for (let b = 0; b < B; b++) { const v = (d.level[b] - 50 / 70) * 1.5 * ease(p * 2 - b / B), y = clamp(m - v * h, 7, h - 7); rr(g, x(b) + bw / 2 - 0.75, Math.min(m, y), 1.5, Math.abs(y - m), col["p-rest"]); rr(g, x(b), y - bw / 2, bw, bw, col["p-shell"]); } },
    bands(g, w, h, d, p) { const [s, bw, x] = cols(w); for (let b = 0; b < B; b++) { const y = Math.max(bw, d.mix[b] * (h - 18) * ease(p * 2 - b / B)); rr(g, x(b), h - 7 - y, bw, y, col["p-shell"]); } },
    time(g, w, h, d, p, l, now) {                                          // the past goes to the left and fades
      const N = 22, cw = (w - 14) / N, ch = (h - 12) / B, slide = ease(p);
      for (let i = 0; i < N; i++) { const age = N - 1 - i + (1 - slide), a = Math.pow(1 - age / N, 0.75); for (let b = 0; b < B; b++) { const v = i === N - 1 ? d.mem[Math.min(l, d.mem.length - 1)][b] * slide : FR(d.at - (N - 1 - i) * 1.2, 4, b); if (v * a > 0.04) { g.globalAlpha = clamp(v * a * 1.15); g.fillStyle = i === N - 1 ? col.mint : col["p-shell"]; g.fillRect(7 + (i + 1 - slide) * cw, h - 6 - (b + 1) * ch, cw * 0.84, Math.max(1, ch * 0.8)); } } }
      g.globalAlpha = 1;
    },
    cross(g, w, h, d, p, l, now, busy) { const [s, bw, x] = cols(w), v = d.cmp[Math.min(l, d.cmp.length - 1)], up = clamp(p * 2) * B, dn = B - clamp(p * 2 - 1) * B; for (let b = 0; b < B; b++) { const met = b < up ? 1 : 0.25, r = 2 + v[b] * (h * 0.3) * met; rr(g, x(b), h / 2 - r, bw, 2 * r, b < up && p < 1 && b >= dn ? col.mint : col["p-shell"], 0.35 + 0.65 * met); }
      if (busy && p < 1) { const at = p < 0.5 ? up : dn; rr(g, x(clamp(at, 0, B - 1)) - 1, 6, 3, h - 12, col.mint); } },
    head(g, w, h, d, p) { const [s, bw, x] = cols(w); for (let b = 0; b < B; b++) { rr(g, x(b), 7, bw, h - 14, col["p-rest"], 0.38); const y = d.open[b] * (h - 14) * ease(p * 2 - b / B); if (y > 1) rr(g, x(b), h - 7 - Math.max(bw, y), bw, Math.max(bw, y), col["p-mint"]); } },
    filter(g, w, h, d, p) { const [s, bw, x] = cols(w), H = h - 22, sort = ease(p * 3), off = ease(p * 1.7 - 0.55); for (let b = 0; b < B; b++) { const all = Math.max(bw, d.mix[b] * H), v = Math.min(all, d.voice[b] * H), m = all - v;
      if (m > bw * 0.5) rr(g, x(b), h - 7 - all - off * (h * 0.9) * (0.5 + 0.5 * ((b * 7) % 5) / 4), bw, m - 1, sort < 1 && sort < b / B ? col["p-shell"] : col["p-gold"], 1 - off);
      if (v > 1) rr(g, x(b), h - 7 - Math.max(bw, v), bw, Math.max(bw, v), sort < b / B ? col["p-shell"] : col["p-mint"]); else rr(g, x(b), h - 7 - bw, bw, bw, col["p-rest"]); } },
    back: (g, w, h, d, p) => wave(g, w, h, d.waveOut, col["p-mint"], p),
    out(g, w, h, d, p) { const n = Math.round(w / 6), s = (w - 20) / n; for (let i = 0; i < n; i++) { const t = d.at - (n - 1 - i) * 0.55, a = sum(t); if (t < 0) continue; const q = i > n - 4 ? ease(p * 2) : 1, A = Math.max(2.5, a[0] * (h - 16) * q), V = Math.max(2.5, a[1] * (h - 16) * q); rr(g, 10 + i * s, h / 2 - A / 2, s * 0.62, A, col["p-gold"], 0.42); rr(g, 10 + i * s, h / 2 - V / 2, s * 0.62, V, col["p-mint"]); } },
  };
  const sums = {}; function sum(t) { t = clamp(Math.floor(t), 0, nF - 1); if (sums[t]) return sums[t]; let a = 0, v = 0; for (let b = 0; b < 26; b++) { a += FR(t, 0, b) ** 2; v += FR(t, 1, b) ** 2; } return (sums[t] = [clamp(Math.sqrt(a / 26) * 1.35), clamp(Math.sqrt(v / 26) * 1.35)]); }
  function paint(k, d, p, l, now, busy) { const c = box[k].c, g = c.getContext("2d"), w = c.width / dpr, h = c.height / dpr; g.setTransform(dpr, 0, 0, dpr, 0, 0); g.clearRect(0, 0, w, h); DRAW[k](g, w, h, d, p, l, now, busy); }
  function along(k, p) { const { pts } = path[k], q = clamp(p) * 60, i = Math.min(59, Math.floor(q)), f = q - i; return [mixf(pts[i][0], pts[i + 1][0], f), mixf(pts[i][1], pts[i + 1][1], f)]; }
  /** A handful of pieces on a wire. kind: shell, mint, ink */
  function pack(g, k, p, c, big = 1) { if (p <= 0 || p >= 1 || !path[k]) return; const gap = 13 / path[k].L; for (let i = 0; i < 5; i++) { const q = p * (1 + 5 * gap) - i * gap; if (q <= 0 || q >= 1) continue; const [x, y] = along(k, q), r = [6, 5, 6.5, 4.5, 3.5][i] * big; g.globalAlpha = 1; g.fillStyle = c; g.beginPath(); g.arc(x, y, r, 0, 7); g.fill(); g.globalAlpha = 0.55; g.fillStyle = "#fff"; g.beginPath(); g.arc(x - r * 0.3, y - r * 0.35, r * 0.28, 0, 7); g.fill(); } g.globalAlpha = 1; }

  // ---- slow motion: one list of what happens when
  const PLAN = []; let LONG = 0; {
    const go = (type, k, ms, l = 0) => { PLAN.push({ type, k, l, from: LONG, to: LONG + ms }); LONG += ms; }, W = 520, S = 2700;
    go("box", "in", S); go("wire", "in-spec", W); go("box", "spec", S); go("wire", "spec-level", W); go("box", "level", S); go("wire", "level-bands", W); go("box", "bands", S); go("wire", "bands-time", W);
    for (let l = 0; l < 6; l++) { const q = l ? 330 : 1; go("box", "time", l ? 520 : 1900, l); go("wire", "time-cross", l ? 180 : W, l); go("box", "cross", l ? 620 : 2300, l); if (l < 5) go("wire", "cross-time", 300, l); }
    go("wire", "cross-head", W); go("box", "head", S); go("wire", "head-filter", W); go("box", "filter", S + 500); go("wire", "filter-back", W); go("box", "back", S); go("wire", "back-out", W); go("box", "out", S);
  }
  const first = (k) => PLAN.find((x) => x.type === "box" && x.k === k), last = (k) => PLAN.filter((x) => x.type === "box" && x.k === k).pop();
  let mode = "slow", running = false, t = 0, mi = 0, shown = "", picked = "", dirty = true, seen = false, tick = 0;
  function slow(now) {
    const d = M[mi], cur = PLAN.find((x) => t < x.to) || PLAN[PLAN.length - 1], p = clamp((t - cur.from) / (cur.to - cur.from)), old = M[(mi + M.length - 1) % M.length];
    const step = cur.type === "box" ? cur.k : cur.k.split("-")[1];
    for (const k of ORDER) { const a = first(k), z = last(k), here = cur.type === "box" && cur.k === k; let q = t >= z.to ? 1 : t < a.from ? -1 : here ? p : 1, l = cur.l; if (k === "time" || k === "cross") { if (t >= z.to) l = 5; } if (here) q = clamp(p * 1.7);
      if (q < 0) { const c = box[k].c, g = c.getContext("2d"); g.setTransform(1, 0, 0, 1, 0, 0); g.clearRect(0, 0, c.width, c.height); if (k === "out" || k === "time") { paint(k, old, 1, 5, now); } } else paint(k, d, q, l, now, here); }
    const g = fly.getContext("2d"); g.setTransform(dpr, 0, 0, dpr, PAD * dpr, PAD * dpr); g.clearRect(-PAD, -PAD, fly.width, fly.height);
    if (cur.type === "wire") { pack(g, cur.k, p, /filter-|back-/.test(cur.k) ? col["p-mint"] : /head-/.test(cur.k) ? col.ink : col["p-shell"], cur.k === "spec-level" || cur.k === "level-bands" ? 0.7 : 1); if (cur.k === "spec-level") pack(g, "spec-bands", p, col["p-shell"]); }
    // the original sound takes its own way and waits in front of the filter
    const b0 = first("spec").to, b1 = first("filter").from; if (t > b0 && t < b1) pack(g, "by", clamp((t - b0) / (b1 - b0), 0, 0.93), col["p-shell"]);
    if (cur.k === "filter" && cur.type === "box") { const e = box.filter.e, x0 = e.offsetLeft, w = e.offsetWidth, y0 = e.offsetTop; for (let b = 0; b < B; b++) { const m = d.mix[b] - d.voice[b]; if (m < 0.12) continue; const q = clamp(p * 2.1 - 0.5 - ((b * 13) % 10) / 22); if (q <= 0 || q >= 1) continue; const r = 2.5 + m * 4; g.globalAlpha = 1 - q * q; g.fillStyle = col["p-gold"]; g.beginPath(); g.arc(x0 + 14 + (b / B) * (w - 28) + Math.sin(b * 2.1) * 26 * q, y0 + 30 - q * 78 + q * q * 34, r, 0, 7); g.fill(); } g.globalAlpha = 1; }
    [...six.querySelectorAll("i")].forEach((e, i) => e.classList.toggle("on", (cur.k === "time" || cur.k === "cross" || cur.k === "time-cross" || cur.k === "cross-time") ? i <= cur.l : t > last("cross").to));
    tell(step, true); line(d.block / blocks);
  }
  function tell(k, mark) { if (mark) for (const s in box) box[s].e.classList.toggle("on", s === k); if (k === shown) return; shown = k; const [a, b, c] = STEPS[k]; $("tName").textContent = a; $("tWhat").textContent = b; $("tWhy").textContent = c; }
  function line(at) {
    const g = strip.getContext("2d"), w = strip.width / dpr, h = strip.height / dpr, n = Math.floor(w / 5); g.setTransform(dpr, 0, 0, dpr, 0, 0); g.clearRect(0, 0, w, h);
    for (let i = 0; i < n; i++) { const a = sum((i / n) * nF), A = Math.max(3, a[0] * (h - 10)), V = Math.max(3, a[1] * (h - 10)), on = i / n <= at ? 1 : 0.42; rr(g, i * 5, h / 2 - A / 2, 3.4, A, col["p-gold"], on * 0.75); rr(g, i * 5, h / 2 - V / 2, 3.4, V, col["p-mint"], on); }
    rr(g, clamp(at * w - 2, 0, w - 4), 0, 4, h, col.ink); if (document.activeElement !== $("seek") || running) $("seek").value = Math.round(at * 1000);
  }

  // ---- real speed: the sound decides where we are
  let c = null, bufs = null, gain = {}, src = [], hear = "voice", t0 = 0, off = 0, loading = null, wavesAt = null;
  async function load() { c = new AudioContext(); const get = async (n) => { const r = await fetch(`../demo/${n}.snd`); if (!r.ok) throw new Error(r.status); return c.decodeAudioData(await r.arrayBuffer()); }; const [m, v] = await Promise.all([get("mix"), get("voice")]); bufs = { mix: m, voice: v }; for (const k in bufs) { gain[k] = c.createGain(); gain[k].gain.value = k === hear ? 1 : 0; gain[k].connect(c.destination); } }
  const len = () => (blocks * 512) / SR, heard = () => { const L = Math.min(len(), bufs.mix.duration, bufs.voice.duration); return (off + Math.max(0, c.currentTime - t0 - (c.outputLatency || 0))) % L; };
  function sound(on) { if (on) { t0 = c.currentTime + 0.04; const L = Math.min(len(), bufs.mix.duration, bufs.voice.duration); src = Object.keys(bufs).map((k) => { const s = c.createBufferSource(); s.buffer = bufs[k]; s.loop = true; s.loopEnd = L; s.connect(gain[k]); s.start(t0, off % L); return s; }); } else { if (src.length) off = heard(); for (const s of src) { s.stop(); s.disconnect(); } src = []; } }
  const piece = (k, at) => { const x = bufs[k].getChannelData(0), o = Math.floor(at * bufs[k].sampleRate), out = new Float32Array(48); for (let i = 0; i < 48; i++) { let m = 0; for (let j = 0; j < 12; j++) { const v = Math.abs(x[(o + i * 12 + j) % x.length]); if (v > m) m = v; } out[i] = Math.min(1, m * 1.7); } return out; };
  let flow = 0;
  function real(now, dt) {
    const at = src.length ? heard() : off, d = frame((at * SR) / 512 / every); d.waveIn = bufs ? piece("mix", at) : M[0].waveIn; d.waveOut = bufs ? piece("voice", at) : M[0].waveOut;
    d.spec = new Float32Array(96); for (let i = 0; i < 96; i++) { const hz = 60 * Math.pow(16000 / 60, i / 96), q = hz < 1080 ? hz / 108 : hz < 4180 ? 10 + (hz - 1080) / 258 : hz < 8140 ? 22 + (hz - 4180) / 495 : 30 + (hz - 8140) / 990, a = clamp(q - 0.5, 0, B - 1), j = Math.floor(a); d.spec[i] = mixf(d.mix[j], d.mix[Math.min(B - 1, j + 1)], a - j); }
    for (const k of ORDER) paint(k, d, k === "filter" ? 0.33 : 1, 0, now);
    const g = fly.getContext("2d"); g.setTransform(dpr, 0, 0, dpr, PAD * dpr, PAD * dpr); g.clearRect(-PAD, -PAD, fly.width, fly.height); if (running) flow += dt * 0.0011;
    const loud = sum(d.at); for (const k in path) { if (k === "cross-time") continue; const mint = /filter-|back-/.test(k), v = mint ? loud[1] : loud[0], n = Math.max(2, Math.round(path[k].L / 34)), c2 = mint ? col["p-mint"] : k === "head-filter" ? col.ink : col["p-shell"]; for (let i = 0; i < n; i++) { const q = (i / n + (flow * 260) / path[k].L) % 1, [x, y] = along(k, q); g.fillStyle = c2; g.beginPath(); g.arc(x, y, 1.6 + v * 5.4, 0, 7); g.fill(); } }
    for (const e of six.querySelectorAll("i")) e.classList.add("on");
    if (picked) tell(picked, true); else { for (const s in box) box[s].e.classList.remove("on"); if (shown !== "real") { shown = "real"; $("tName").textContent = "86 slices a second"; $("tWhat").textContent = "This is the same machine at real speed, driven by the sound you hear."; $("tWhy").textContent = "Switch to the original while it plays, and compare. Press any box to read what it does."; } }
    line(at / len());
  }

  // ---- controls
  function set(on) { if (running === on) return; running = on; $("run").classList.toggle("on", on); $("machine").classList.toggle("held", !on); $("run").setAttribute("aria-label", on ? "Pause" : "Start"); if (mode === "real" && bufs) sound(on); dirty = true; }
  async function toReal(play) { $("note").textContent = bufs ? "" : "Loading the sound."; try { await (loading = loading || load()); await c.resume(); $("note").textContent = ""; if (play && mode === "real") { running = false; set(true); } } catch (e) { loading = null; $("note").textContent = "The sound could not be loaded. Check the connection and try again."; } dirty = true; }
  function choose(m) { if (mode === m) return; const was = running; set(false); mode = m; picked = ""; for (const b of $("mode").children) b.setAttribute("aria-pressed", String(b.dataset.id === m)); $("hear").hidden = m !== "real"; $("prev").parentNode.hidden = m === "real"; if (m === "real") { off = (M[mi].block * 512) / SR; toReal(true); } else { const b = ((off * SR) / 512); mi = M.reduce((a, x, i) => (Math.abs(x.block - b) < Math.abs(M[a].block - b) ? i : a), 0); t = 0; $("note").textContent = "Slowed down several thousand times"; if (was && !still.matches) set(true); } dirty = true; }
  $("mode").onclick = (e) => { if (e.target.dataset.id && M.length) choose(e.target.dataset.id); };
  $("hear").onclick = (e) => { const id = e.target.dataset.id; if (!id) return; hear = id; for (const b of $("hear").children) b.setAttribute("aria-pressed", String(b.dataset.id === id)); if (c) for (const k in gain) gain[k].gain.setTargetAtTime(k === id ? 1 : 0, c.currentTime, 0.02); };
  $("run").onclick = () => { if (!M.length) return; held = running; if (mode === "real" && !running) toReal(true); else set(!running); };
  let held = false;
  const jump = (k) => { held = true; set(false); $("machine").classList.add("held"); const x = first(k); t = x.from + (x.to - x.from) * 0.97; dirty = true; if (narrow) box[k].e.scrollIntoView({ block: "center", behavior: still.matches ? "auto" : "smooth" }); };
  const nowStep = () => { const x = PLAN.find((q) => t < q.to) || PLAN[PLAN.length - 1]; return ORDER.indexOf(x.type === "box" ? x.k : x.k.split("-")[1]); };
  $("next").onclick = () => { let i = nowStep() + 1; if (i >= ORDER.length) { i = 0; mi = (mi + 1) % M.length; } jump(ORDER[i]); };
  $("prev").onclick = () => { let i = nowStep() - 1; if (i < 0) { i = ORDER.length - 1; mi = (mi + M.length - 1) % M.length; } jump(ORDER[i]); };
  for (const k in box) box[k].e.onclick = () => { if (!M.length) return; if (mode === "real") { picked = picked === k ? "" : k; $("machine").classList.toggle("held", !!picked); shown = ""; dirty = true; } else jump(k); };
  $("seek").oninput = () => { const a = $("seek").value / 1000; if (mode === "real") { const on = running; if (on) sound(false); off = Math.min(a * len(), len() - 0.05); if (on) sound(true); } else { const b = a * blocks; mi = M.reduce((q, x, i) => (Math.abs(x.block - b) < Math.abs(M[q].block - b) ? i : q), 0); } dirty = true; };

  // ---- the clock: draws only while the machine is on the screen and something moves
  let before = 0; function loop(now) {
    requestAnimationFrame(loop); const dt = Math.min(60, now - before); before = now; if (!seen || !M.length || document.hidden) return; if (!running && !dirty) return; dirty = false;
    if (mode === "real") return real(now, dt);
    if (running) { t += dt; if (t >= LONG) { t = 0; mi = (mi + 1) % M.length; } } slow(now);
  }
  new IntersectionObserver(([e]) => { seen = e.isIntersecting; dirty = true; if (seen && !held && !still.matches && mode === "slow" && M.length) set(true); if (!seen && mode === "real" && running) { set(false); held = true; } }, { threshold: 0.12 }).observe($("machine"));
  document.addEventListener("visibilitychange", () => { if (document.hidden && mode === "real" && running) { set(false); held = true; } });
  look(); new ResizeObserver(layout).observe(floor); document.fonts.ready.then(layout); $("note").textContent = "Slowed down several thousand times";
  ready.then(() => { if (still.matches) t = first("in").to * 0.97; dirty = true; if (seen && !held && !still.matches) set(true); requestAnimationFrame(loop); }).catch(() => { $("note").textContent = "The recording could not be loaded. Reload the page to try again."; });
  window.UnTuneInside = { state: () => ({ mode, running, t, mi, step: shown, hear, off: src.length ? heard() : off, n: M.length }), at: (k, q = 0.97, m = mi) => { held = true; set(false); mi = m; const x = first(k); t = mixf(x.from, x.to, q); dirty = true; } };   // for the tests
})();
