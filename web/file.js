/* UnTune page: clean a video or audio file, play it (original or voice), save it, share it. */
(function () {
  "use strict";
  const { $, isApp, store } = App, SR = 44100, LONG = 600;
  const fmt = (s) => { s = Math.max(0, s || 0); return Math.floor(s / 60) + ":" + String(Math.floor(s % 60)).padStart(2, "0"); };
  const cancelled = () => Object.assign(new Error("cancelled"), { cancelled: true });
  let quality = store.get("untune.quality3") === "light" ? "light" : "best", hear = "voice", ctx = null, player = null, result = null, url = null, last = null;

  const HINTS = { best: "The full V19 model: the cleanest voice.", light: "The small V19 model: about three times faster, a little less clean." };
  const showHint = () => { $("qualityHint").textContent = HINTS[quality]; };
  App.choose($("quality"), quality, (id) => { quality = id; store.set("untune.quality3", id); showHint(); if (worker) worker.postMessage({ type: "load", model: id }); });
  showHint();
  const state = (s) => { $("pane-file").dataset.state = s; };
  const error = (title, text) => { $("errorTitle").textContent = title || ""; $("errorText").textContent = text || ""; $("error").hidden = !title; };

  // ---- the model: a worker in browsers, the native engine in the app (the same model files, more processor cores)
  let worker = null, job = null, nativeJob = 0;
  function getWorker() {
    if (worker) return worker;
    const w = worker = new Worker("file-worker.js");
    w.onmessage = ({ data: d }) => {
      if (!job) return;
      if (d.type === "stage") job.stage(); else if (d.type === "progress") job.progress(d.p);
      else { const j = job; job = null; if (d.type === "done") j.yes(d); else j.no(Object.assign(new Error(d.error), { code: d.code })); }
    };
    w.onerror = (e) => { e.preventDefault(); w.terminate(); if (worker === w) worker = null; if (job) { const j = job; job = null; j.no(Object.assign(new Error(e.message || "the worker stopped"), { code: /memory|alloc/i.test(e.message) ? "memory" : "run" })); } };
    w.postMessage({ type: "load", model: quality });
    return w;
  }
  const inWorker = (left, right, model, set, on) => new Promise((yes, no) => {
    const w = getWorker();
    job = { yes, no, stage: on.stage, progress: on.progress };
    w.postMessage({ type: "run", model, left, right, strength: set.strength / 100, gaps: set.gaps / 100 }, [left.buffer, right.buffer]);
  });
  const toB64 = (u) => { let s = ""; for (let i = 0; i < u.length; i += 0x8000) s += String.fromCharCode.apply(null, u.subarray(i, i + 0x8000)); return btoa(s); };
  const fromB64 = (b) => { const s = atob(b), u = new Uint8Array(s.length); for (let i = 0; i < u.length; i++) u[i] = s.charCodeAt(i); return u; };
  async function inApp(left, right, model, set, on) {
    const my = ++nativeJob, HOP = 512, N = left.length, total = Math.ceil((N + HOP) / HOP), STEP = 172, t = performance.now();
    const { id } = await App.native("fileOpen", { quality: model === "light" ? "standard" : "high", strength: set.strength / 100, gaps: set.gaps / 100 });
    on.stage();
    const L = new Float32Array(N), R = new Float32Array(N), s16 = (v) => Math.max(-32768, Math.min(32767, Math.round(v * 32768)));
    for (let b = 0; b < total; b += STEP) {
      if (my !== nativeJob) throw cancelled();
      const k = Math.min(STEP, total - b), pcm = new Int16Array(k * HOP * 2);
      for (let i = 0, s = b * HOP; i < k * HOP && s < N; i++, s++) { pcm[2 * i] = s16(left[s]); pcm[2 * i + 1] = s16(right[s]); }
      const y = new Int16Array(fromB64((await App.native("fileChunk", { id, data: toB64(new Uint8Array(pcm.buffer)) })).data).buffer);
      for (let i = 0, d = b * HOP - HOP; i < k * HOP && d < N; i++, d++) if (d >= 0) { L[d] = y[2 * i] / 32768; R[d] = y[2 * i + 1] / 32768; }
      on.progress((b + k) / total);
    }
    App.native("fileClose").catch(() => {});
    return { left: L, right: R, compute: (performance.now() - t) / 1000 };
  }
  function stopModel() {
    nativeJob++; if (isApp) App.native("fileClose").catch(() => {});
    if (job) { const j = job; job = null; worker.terminate(); worker = null; j.no(cancelled()); }
  }

  // ---- one file, from choosing it to the result
  let wake = null;
  async function awake(on) {
    try {
      if (on && !wake && navigator.wakeLock) { wake = await navigator.wakeLock.request("screen"); wake.addEventListener("release", () => { wake = null; }); }
      else if (!on && wake) await wake.release();
    } catch (e) { /* not available */ }
  }
  function clear() {
    if (player) player.destroy();
    player = result = null;
    $("video").removeAttribute("src"); $("video").load();
    if (url) URL.revokeObjectURL(url);
    url = null; $("saveHint").textContent = ""; $("redo").hidden = true;
  }
  /** The browser's own player tells the length and whether there is a picture. */
  const probe = (u) => new Promise((yes) => {
    const v = $("video"), done = () => { v.onloadedmetadata = v.onerror = null; clearTimeout(t); yes({ picture: v.videoWidth > 0, seconds: isFinite(v.duration) ? v.duration : 0 }); }, t = setTimeout(done, 8000);
    v.onloadedmetadata = v.onerror = done; v.src = u;
  });
  let answer = null;
  function askLong(s) {
    $("longText").textContent = `It is ${Math.round(s / 60)} minutes long. Cleaning it takes a while and needs about ${Math.max(100, Math.round((s * SR * 40) / 1e8) * 100)} MB of free memory.`;
    $("longWarn").hidden = false; $("progress").hidden = true;
    return new Promise((yes) => { answer = yes; });
  }
  const reply = (v) => { const a = answer; answer = null; $("longWarn").hidden = true; $("progress").hidden = false; if (a) a(v); };
  $("longGo").onclick = () => reply(true);
  $("longStop").onclick = () => { cancel(); $("file").click(); };

  function meter(p) {
    $("meter").classList.toggle("busy", p == null);
    if (p == null) $("meter").removeAttribute("aria-valuenow"); else { $("bar").style.width = 100 * p + "%"; $("meter").setAttribute("aria-valuenow", Math.round(100 * p)); }
  }
  const left_s = (s) => (s < 5 ? "Almost done" : s < 60 ? `About ${Math.ceil(s / 5) * 5} s left` : `About ${Math.round(s / 60)} min left`);
  function explain(e) {
    const m = String((e && e.message) || e), device = isApp || /Android|iPhone|iPad/.test(navigator.userAgent) ? "phone" : "computer";
    if (e.code === "unreadable") return ["UnTune could not read this file", `It may be damaged, have no sound, or use a format this ${device} cannot open. MP4, M4A, MP3, WAV, OGG and WebM work.`];
    if (e.code === "memory" || e instanceof RangeError || /memory|alloc/i.test(m)) return ["Not enough memory for this file", "Close other programs and try again, or use a shorter clip."];
    if (e.code === "model") return ["The model could not be loaded", isApp ? "Close UnTune and open it again." : navigator.onLine ? "Reload the page and try again." : "UnTune needs the internet once, for about 13 MB. After that it works offline."];
    return ["Cleaning stopped", `Something went wrong (${m}). Try again${quality === "best" ? ", or choose Fast" : ""}.`];
  }

  let gen = 0;                                          // a new file or Cancel makes older work stop quietly
  async function open(file) {
    if (!file) return;
    const my = ++gen, alive = () => { if (my !== gen) throw cancelled(); }, bad = (m) => Object.assign(new Error(m), { code: "unreadable" });
    stopModel(); reply(false); clear(); error(""); last = file;
    const c = ctx = ctx || new AudioContext({ latencyHint: "playback" }), model = quality, set = App.settings, name = file.name || "Shared file";
    if (c.state === "suspended") c.resume().catch(() => {});
    state("work"); $("fname").textContent = name; $("fmeta").textContent = model === "light" ? "Light V19" : "V19"; $("status").textContent = "Reading the file"; $("eta").textContent = ""; meter(null);
    awake(true);
    try {
      if (!file.size) throw bad("empty");
      url = URL.createObjectURL(file);
      const meta = await probe(url); alive();
      if (meta.seconds > LONG && !(await askLong(meta.seconds))) throw cancelled();
      alive();
      let sound;
      try { sound = await new OfflineAudioContext(2, 1, SR).decodeAudioData(await file.arrayBuffer()); } catch (e) { alive(); throw e instanceof RangeError ? e : bad("decode"); }
      alive();
      const n = sound.length, seconds = n / SR;
      if (!n) throw bad("no sound");
      if (!meta.seconds && seconds > LONG && !(await askLong(seconds))) throw cancelled();
      alive();
      $("fmeta").textContent = `${fmt(seconds)}, ${model === "light" ? "Light V19" : "V19"}`; $("status").textContent = "Loading the model";
      const a = sound.getChannelData(0), b = sound.numberOfChannels > 1 ? sound.getChannelData(1) : a;
      let t = 0, eta = null;
      const on = {
        stage() { t = performance.now(); $("status").textContent = "Taking the music out"; },
        progress(p) {
          if (my !== gen) return;
          meter(p); $("status").textContent = `Taking the music out, ${Math.round(100 * p)}%`;
          const used = (performance.now() - t) / 1000;
          if (p > 0.02 && used > 1) { const e = (used * (1 - p)) / p; eta = eta == null ? e : 0.8 * eta + 0.2 * e; $("eta").textContent = left_s(eta); }
        },
      };
      let out = null;
      if (isApp) try { out = await inApp(a, b, model, set, on); } catch (e) { if (e.cancelled || e.code === "cancelled") throw cancelled(); console.error("UnTune native engine", e); }
      if (!out) out = await inWorker(new Float32Array(a), new Float32Array(b), model, set, on);
      alive();
      const buffer = (l, r) => { const x = c.createBuffer(2, n, SR); x.copyToChannel(l, 0); x.copyToChannel(r, 1); return x; };
      result = { voice: buffer(out.left, out.right), orig: buffer(a, b), name: name.replace(/\.[^.]+$/, ""), strength: set.strength, gaps: set.gaps };
      $("screen").hidden = !meta.picture; $("rname").textContent = name;
      state("result");
      player = new Player(c, result.orig, result.voice, meta.picture ? $("video") : null);
      player.hear(hear);
      $("share").hidden = !canShare();
      $("saveHint").textContent = isApp ? "Saves a WAV file to Downloads/UnTune." : "Saves a WAV file to your Downloads folder.";
      $("summary").textContent = `${fmt(seconds)} of sound cleaned in ${out.compute < 10 ? out.compute.toFixed(1) : Math.round(out.compute)} s, ${(seconds / out.compute).toFixed(1)} times faster than playing it.`;
      if (seconds / out.compute < 1.05) $("summary").textContent = `${fmt(seconds)} of sound cleaned in ${Math.round(out.compute)} s.`;
      window.__untune = { seconds, compute: out.compute, picture: meta.picture, model, player, result };       // read by the tests
    } catch (e) {
      if (e.cancelled || my !== gen) return;
      clear(); state("home"); error(...explain(e));
    } finally { if (my === gen) awake(false); $("file").value = ""; }
  }
  function cancel() { gen++; stopModel(); reply(false); awake(false); clear(); state("home"); }
  $("file").onchange = (e) => open(e.target.files[0]);
  $("cancel").onclick = cancel;
  $("again").onclick = () => $("file").click();
  $("redo").onclick = () => open(last);

  const pane = document.documentElement;                // drop anywhere on the page
  if (isApp || matchMedia("(pointer: coarse)").matches) $("pickHint").textContent = "Reels, WhatsApp videos, voice notes, recordings";
  pane.addEventListener("dragover", (e) => { if ([...e.dataTransfer.types].includes("Files")) { e.preventDefault(); App.showTab("file"); $("pick").classList.add("over"); } });
  pane.addEventListener("dragleave", (e) => { if (!e.relatedTarget) $("pick").classList.remove("over"); });
  pane.addEventListener("drop", (e) => { $("pick").classList.remove("over"); if (e.dataTransfer.files.length) { e.preventDefault(); open(e.dataTransfer.files[0]); } });

  // ---- bass cut, clarity and volume for the player and the saved file (the same filters as in Live)
  function tone(c) {
    const hp = c.createBiquadFilter(), pk = c.createBiquadFilter(), g = c.createGain();
    hp.type = "highpass"; hp.Q.value = -3; pk.type = "peaking"; pk.frequency.value = 3000; pk.Q.value = 0.8;
    hp.connect(pk).connect(g);
    const apply = () => { const s = App.settings; hp.frequency.value = s.lowcut < 30 ? 10 : s.lowcut; pk.gain.value = s.clarity; g.gain.value = Math.pow(10, s.volume / 20); };
    apply();
    return { input: hp, output: g, apply };
  }

  // ---- the two waveforms, in the pieces of the live picture: gold is the whole sound, mint is the voice inside it. What was played is lit
  class Wave {
    constructor(canvas, orig, voice) {
      this.c = canvas; this.p = 0;
      const N = 480, all = Wave.peaks(orig, N), v = Wave.peaks(voice, N), top = Math.max(1e-6, ...all);
      this.all = all.map((x) => Math.min(1, x / top)); this.voice = v.map((x, i) => Math.min(this.all[i], x / top));
      this.paint = () => { this.w = 0; this.draw(); };
      (this.size = new ResizeObserver(() => this.draw())).observe(canvas);
      document.addEventListener("untune-theme", this.paint); this.paint();
    }
    static peaks(buf, N) {
      const a = buf.getChannelData(0), b = buf.getChannelData(1), n = a.length, step = Math.max(1, Math.floor(n / N / 256)), out = [];
      for (let i = 0; i < N; i++) { let m = 0; for (let j = Math.floor((i * n) / N), e = Math.floor(((i + 1) * n) / N); j < e; j += step) m = Math.max(m, Math.abs(a[j] + b[j]) / 2); out.push(m); }
      return out;
    }
    /** Both states of the whole row are painted once, a frame then copies them and only draws the pieces at the playing position. */
    layers(W, H, d) {
      const s = getComputedStyle(this.c), mint = UnTune.piece(s.getPropertyValue("--p-mint"), this.w), gold = UnTune.piece(s.getPropertyValue("--p-gold"), this.w), N = this.all.length;
      this.n = Math.floor((W + this.step - this.w) / this.step); this.left = Math.round((W - (this.n - 1) * this.step - this.w) / 2);
      const tall = (x) => Math.max(this.w, Math.round(Math.pow(x, 0.7) * H * 0.86));
      this.bar = (g, i, big) => {
        let a = 0, v = 0;
        for (let j = Math.floor((i * N) / this.n), e = Math.max(j + 1, Math.floor(((i + 1) * N) / this.n)); j < e; j++) { a = Math.max(a, this.all[j]); v = Math.max(v, this.voice[j]); }
        const x = this.left + i * this.step, h = Math.min(H, Math.round(tall(v) * big)), t = Math.min(H, Math.round(tall(a) * big)), up = (t - h) >> 1, gap = Math.round(1.5 * d);
        if (up > this.w * 0.5 + gap) { const m = up - gap, was = g.globalAlpha; if (this.only) g.globalAlpha = was * 0.35; UnTune.put(g, gold, x, (H - t) >> 1, m); UnTune.put(g, gold, x, ((H + h) >> 1) + gap, m); g.globalAlpha = was; }      // only the voice is heard: the gold is faint
        UnTune.put(g, mint, x, (H - h) >> 1, h);
      };
      this.lit = document.createElement("canvas"); this.lit.width = W; this.lit.height = H;
      const g = this.lit.getContext("2d"); for (let i = 0; i < this.n; i++) this.bar(g, i, 1);
    }
    draw() {
      const c = this.c, d = Math.min(2.5, devicePixelRatio || 1), W = Math.round(c.clientWidth * d), H = Math.round(c.clientHeight * d), g = c.getContext("2d");
      if (!W || !H) return;
      if (c.width !== W || c.height !== H || !this.w) { c.width = W; c.height = H; this.w = Math.round(5 * d); this.step = Math.round(8 * d); this.layers(W, H, d); }
      const at = Math.round(this.p * W), now = Math.min(this.n - 1, Math.floor(this.p * this.n)), near = this.p > 0 && this.p < 1 ? 3 : -1, from = this.left + (now - near) * this.step - ((this.step - this.w) >> 1), to = from + (2 * near + 1) * this.step;
      g.clearRect(0, 0, W, H);
      g.globalAlpha = 0.38; g.drawImage(this.lit, 0, 0); g.globalAlpha = 1;
      if (at > 0) { g.clearRect(0, 0, at, H); g.drawImage(this.lit, 0, 0, at, H, 0, 0, at, H); }
      if (near > 0) { g.clearRect(from, 0, to - from, H); for (let i = Math.max(0, now - near); i <= Math.min(this.n - 1, now + near); i++) { const far = Math.abs(i + 0.5 - this.p * this.n); g.globalAlpha = i <= now ? 1 : 0.38; this.bar(g, i, 1 + 0.26 * Math.max(0, 1 - far / near)); } g.globalAlpha = 1; }
    }
    destroy() { this.size.disconnect(); document.removeEventListener("untune-theme", this.paint); }
  }

  // ---- the player: Web Audio is the clock, the muted video follows it
  class Player {
    constructor(c, orig, voice, video) {
      Object.assign(this, { c, video, dur: orig.duration, bufs: { orig, voice }, srcs: [], playing: false, off: 0 });
      this.tone = tone(c);
      this.g = { orig: c.createGain(), voice: c.createGain(), rest: c.createGain(), out: c.createGain() };      // rest: original mixed into the voice below 100% removal
      this.g.voice.connect(this.tone.input); this.g.rest.connect(this.tone.input); this.tone.output.connect(this.g.out).connect(c.destination); this.g.orig.connect(c.destination);
      this.wave = new Wave($("waveCanvas"), orig, voice);
      $("play").onclick = () => (this.playing ? this.pause() : this.play());
      $("seek").oninput = (e) => this.seek((e.target.value / 1000) * this.dur);
      if (video) { video.currentTime = 0; video.onclick = () => $("play").click(); }
      $("tDur").textContent = fmt(this.dur);
      this.ui();
    }
    get time() { return this.playing ? Math.min(this.dur, this.off + this.c.currentTime - this.t0) : this.off; }
    hear(what) {
      const t = this.c.currentTime, w = App.settings.removal / 100, v = what === "voice", to = (g, x) => g.gain.setTargetAtTime(x, t, 0.01);
      to(this.g.out, v ? 1 : 0); to(this.g.orig, v ? 0 : 1); to(this.g.voice, w); to(this.g.rest, 1 - w);
      this.tone.apply(); if (this.wave.only !== v) { this.wave.only = v; this.wave.paint(); }
    }
    sources(on) {
      for (const s of this.srcs) { try { s.stop(); } catch (e) { /* not started */ } s.disconnect(); }
      this.srcs = [];
      if (!on) return;
      this.t0 = this.c.currentTime;
      for (const k of ["orig", "voice"]) { const s = this.c.createBufferSource(); s.buffer = this.bufs[k]; s.connect(this.g[k]); if (k === "orig") s.connect(this.g.rest); s.start(0, this.off); this.srcs.push(s); }
    }
    play() {
      if (this.c.state === "suspended") this.c.resume();
      if (this.off >= this.dur - 0.05) this.off = 0;
      this.sources(true); this.playing = true;
      if (this.video) { this.video.currentTime = this.off; this.video.play().catch(() => {}); }
      const step = () => {
        if (!this.playing) return;
        const t = this.time, v = this.video;
        if (t >= this.dur) { this.pause(); this.off = this.dur; this.ui(); return; }
        if (v && !v.seeking && v.readyState >= 2) {
          const want = Math.max(0, t - (this.c.outputLatency || this.c.baseLatency || 0)), d = want - v.currentTime;
          if (Math.abs(d) > 0.3) v.currentTime = want; else v.playbackRate = 1 + Math.max(-0.1, Math.min(0.1, d));
          if (v.paused && !v.ended) v.play().catch(() => {});
        }
        this.ui(); requestAnimationFrame(step);
      };
      requestAnimationFrame(step);
    }
    pause() {
      if (!this.playing) return;
      this.off = this.time; this.playing = false; this.sources(false);
      if (this.video) { this.video.pause(); this.video.currentTime = this.off; }
      this.ui();
    }
    seek(t) { this.off = Math.max(0, Math.min(this.dur, t)); if (this.video) this.video.currentTime = this.off; if (this.playing) this.sources(true); this.ui(); }
    ui() {
      const t = this.time;
      $("play").classList.toggle("on", this.playing); $("play").setAttribute("aria-label", this.playing ? "Pause" : "Play");
      $("seek").value = (1000 * t) / this.dur; $("seek").setAttribute("aria-valuetext", `${fmt(t)} of ${fmt(this.dur)}`); $("tNow").textContent = fmt(t);
      const p = t / this.dur; if (Math.abs(p - this.wave.p) > 5e-4 || p === 0) { this.wave.p = p; this.wave.draw(); }
    }
    destroy() { this.playing = false; this.sources(false); for (const g of Object.values(this.g)) g.disconnect(); this.wave.destroy(); if (this.video) { this.video.pause(); this.video.onclick = null; } $("play").classList.remove("on"); }
  }
  App.choose($("hear"), hear, (id) => { hear = id; if (player) player.hear(id); });
  App.onSettings((all) => {
    if (player) player.hear(hear);
    $("redo").hidden = !(result && (result.strength !== all.strength || result.gaps !== all.gaps));
  });
  document.addEventListener("untune-tab", (e) => { if (e.detail === "live" && player) player.pause(); if (e.detail === "file" && !isApp) setTimeout(getWorker, 400); });       // after the pane has come in

  // ---- save and share. What is saved is what is heard.
  async function wav() {
    const s = App.settings, { orig, voice } = result, n = voice.length;
    let L = voice.getChannelData(0), R = voice.getChannelData(1);
    if (s.removal < 100 || s.volume || s.clarity || s.lowcut >= 30) {
      const c = new OfflineAudioContext(2, n, SR), t = tone(c);
      for (const [b, w] of [[voice, s.removal / 100], [orig, 1 - s.removal / 100]]) { const x = c.createBufferSource(), g = c.createGain(); x.buffer = b; g.gain.value = w; x.connect(g).connect(t.input); x.start(); }
      t.output.connect(c.destination);
      const r = await c.startRendering(); L = r.getChannelData(0); R = r.getChannelData(1);
    }
    const buf = new ArrayBuffer(44 + 4 * n), v = new DataView(buf), pcm = new Int16Array(buf, 44), str = (o, x) => { for (let i = 0; i < x.length; i++) v.setUint8(o + i, x.charCodeAt(i)); };
    str(0, "RIFF"); v.setUint32(4, 36 + 4 * n, true); str(8, "WAVEfmt "); v.setUint32(16, 16, true); v.setUint16(20, 1, true); v.setUint16(22, 2, true); v.setUint32(24, SR, true);
    v.setUint32(28, SR * 4, true); v.setUint16(32, 4, true); v.setUint16(34, 16, true); str(36, "data"); v.setUint32(40, 4 * n, true);
    for (let i = 0; i < n; i++) { pcm[2 * i] = 32767 * Math.max(-1, Math.min(1, L[i])); pcm[2 * i + 1] = 32767 * Math.max(-1, Math.min(1, R[i])); }
    return new File([buf], `${result.name} (voice).wav`, { type: "audio/wav" });
  }
  function canShare() { try { return !!(navigator.canShare && navigator.canShare({ files: [new File(["x"], "a.wav", { type: "audio/wav" })] })); } catch (e) { return false; } }
  async function saveInApp(f) {
    const P = (m, o) => Capacitor.nativePromise("UnTuneSave", m, o), { id } = await P("begin", { name: f.name }), PART = 3 << 20;
    for (let i = 0; i < f.size; i += PART) await P("append", { id, data: toB64(new Uint8Array(await f.slice(i, i + PART).arrayBuffer())) });
    return (await P("finish", { id, name: f.name, mime: f.type })).path;
  }
  $("save").onclick = async () => {
    const hint = $("saveHint");
    $("save").disabled = true; hint.textContent = "Saving";
    try {
      const f = await wav();
      if (isApp) hint.textContent = "Saved to " + (await saveInApp(f));
      else { const u = URL.createObjectURL(f), a = document.createElement("a"); a.href = u; a.download = f.name; a.click(); setTimeout(() => URL.revokeObjectURL(u), 60000); hint.textContent = `Saved as “${f.name}”.`; }
    } catch (e) { hint.textContent = `The file could not be saved (${(e && e.message) || e}). Check the free space, then try again.`; }
    $("save").disabled = false;
  };
  $("share").onclick = async () => { try { await navigator.share({ files: [await wav()], title: "UnTune" }); } catch (e) { /* closed without sharing */ } };

  // ---- a file shared to the installed web app (sw.js keeps it for a moment)
  if (/[?&]shared=1/.test(location.search)) (async () => {
    history.replaceState(null, "", location.pathname); App.showTab("file");
    try {
      const c = await caches.open("untune-shared"), r = await c.match("shared-file");
      if (r) { await c.delete("shared-file"); open(new File([await r.blob()], decodeURIComponent(r.headers.get("x-file-name") || "shared"), { type: r.headers.get("content-type") || "" })); }
    } catch (e) { error("The shared file could not be opened", "Choose it with the button instead."); }
  })();
})();
