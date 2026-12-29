/* The live picture of UnTune. Every piece is one part of the sound, low notes left, high notes right.
 * Mint is the voice that stays, gold is the music: it is knocked off, jumps with the beat and flies away in small pieces.
 * The numbers come from the model itself.
 *
 *   const bars = new UnTune.Bars(canvas, { hello: true });     hello: once shows what UnTune does
 *   bars.show(inPower, voicePower);  bars.rest();  bars.wait(true);     wait: a wave now and then, "I am listening"
 *   bars.hold(true);                                                     the original is heard: the gold goes back on the mint
 * The colours are the CSS variables --p-mint, --p-gold and --p-rest, --in is the space at both sides. Each piece is painted once and then only copied, so a frame costs very little.
 */
(function (root) {
  "use strict";
  const N = 28, db = (p) => 10 * Math.log10(p + 1e-9) - 57, clamp = (v) => Math.max(0, Math.min(1, v)), F = () => new Float64Array(N);

  /** A glossy piece with round ends, three times as high as wide. Light from the top left. */
  function piece(colour, w) {
    const c = document.createElement("canvas"), g = c.getContext("2d"), h = 3 * w, r = w / 2;
    c.width = w; c.height = h;
    const fill = (x0, y0, x1, y1, stops) => { const f = g.createLinearGradient(x0, y0, x1, y1); for (const [at, s] of stops) f.addColorStop(at, s); g.fillStyle = f; g.fillRect(0, 0, w, h); };
    g.beginPath(); g.roundRect(0, 0, w, h, r); g.fillStyle = colour; g.fill();
    g.globalCompositeOperation = "source-atop";
    fill(0, 0, w, 0, [[0, "rgba(255,255,255,.1)"], [0.3, "rgba(255,255,255,.2)"], [0.55, "rgba(0,0,0,0)"], [0.88, "rgba(0,20,14,.36)"], [1, "rgba(0,20,14,.24)"]]);
    fill(0, 0, 0, h, [[0, "rgba(255,255,255,.26)"], [0.2, "rgba(255,255,255,0)"], [0.82, "rgba(0,20,14,0)"], [1, "rgba(0,20,14,.4)"]]);
    g.fillStyle = "rgba(255,255,255,.4)"; g.beginPath(); g.roundRect(w * 0.2, r * 0.9, Math.max(1, w * 0.13), h - r * 1.9, w); g.fill();
    const s = g.createRadialGradient(w * 0.36, r * 0.62, 0, w * 0.36, r * 0.62, r * 0.55); s.addColorStop(0, "rgba(255,255,255,.85)"); s.addColorStop(1, "rgba(255,255,255,0)"); g.fillStyle = s; g.fillRect(0, 0, w, w);
    return c;
  }
  /** Copies a piece at any height: both ends as they are, the middle stretched. Shorter than wide, it is a smaller ball. */
  function put(g, s, x, y, h) {
    const w = s.width, half = w >> 1;
    if (h < w) { const d = Math.max(2, h), at = x + ((w - d) >> 1), up = d >> 1; g.drawImage(s, 0, 0, w, half, at, y, d, up); g.drawImage(s, 0, 3 * w - half, w, half, at, y + up, d, d - up); return; }
    g.drawImage(s, 0, 0, w, half, x, y, w, half); if (h > 2 * half) g.drawImage(s, 0, w, w, w, x, y + half, w, h - 2 * half); g.drawImage(s, 0, 3 * w - half, w, half, x, y + h - half, w, half);
  }
  function shadow(w) {
    const c = document.createElement("canvas"), g = c.getContext("2d"); c.width = 2 * w; c.height = w;
    const s = g.createRadialGradient(w, w, 0, w, w, w); s.addColorStop(0, "rgba(0,24,16,.5)"); s.addColorStop(0.5, "rgba(0,24,16,.2)"); s.addColorStop(1, "rgba(0,14,10,0)");
    g.setTransform(1, 0, 0, 0.5, 0, 0); g.fillStyle = s; g.fillRect(0, 0, 2 * w, 2 * w); return c;
  }

  class Bars {
    constructor(canvas, { hello = false } = {}) {
      this.canvas = canvas; this.g = canvas.getContext("2d");
      this.all = F(); this.voice = F(); this.toAll = F(); this.toVoice = F();
      this.gap = F(); this.speed = F(); this.poke = F(); this.chips = [];
      this.top = -30; this.last = 0; this.frame = 0; this.seen = 0; this.held = false; this.wave = 0; this.waiting = 0;
      this.still = matchMedia("(prefers-reduced-motion: reduce)");
      new ResizeObserver(() => this.wake()).observe(canvas);
      const paint = () => { this.look = null; this.wake(); };
      new MutationObserver(paint).observe(document.documentElement, { attributes: true, attributeFilter: ["data-theme", "data-shown"] });
      matchMedia("(prefers-color-scheme: dark)").addEventListener("change", paint);
      canvas.addEventListener("pointermove", (e) => this.touch(e.offsetX)); canvas.addEventListener("pointerdown", (e) => this.touch(e.offsetX)); canvas.addEventListener("pointerleave", () => this.touch(null));
      if (hello && !this.still.matches) this.hello();
      this.wake();
    }

    show(input, voice) {
      let loudest = -75;
      clearTimeout(this.greeting);
      for (let b = 0; b < N; b++) loudest = Math.max(loudest, db(input[b]) + 0.35 * b);
      this.top += (Math.max(-48, loudest) - this.top) * (loudest > this.top ? 0.4 : 0.02);   // quiet and loud videos both fill the picture
      for (let b = 0; b < N; b++) {
        const was = this.toAll[b] - this.toVoice[b];
        this.toAll[b] = clamp((db(input[b]) + 0.35 * b - this.top + 42) / 46);
        this.toVoice[b] = Math.min(this.toAll[b], clamp((db(voice[b]) + 0.35 * b - this.top + 42) / 46));
        const beat = this.toAll[b] - this.toVoice[b] - was;
        if (beat > 0.1 && !this.held) this.kick(b, beat);
      }
      this.seen = performance.now();
      this.wake();
    }

    rest() { clearTimeout(this.greeting); this.toAll.fill(0); this.toVoice.fill(0); this.wake(); }
    hold(on) { if (this.held === on) return; this.held = on; if (!on) for (let b = 0; b < N; b++) this.kick(b, this.all[b] - this.voice[b]); this.wake(); }
    wait(on) {
      if (on === !!this.waiting) return;
      clearInterval(this.waiting); this.waiting = 0;
      if (on && !this.still.matches) { const go = () => { if (!document.hidden) { this.wave = performance.now(); this.wake(); } }; this.waiting = setInterval(go, 2600); go(); }
    }
    wake() { if (!this.frame) this.frame = requestAnimationFrame((t) => this.draw(t)); }

    /** A beat of music: its gold piece jumps, and sometimes a chip comes off. */
    kick(b, beat) {
      if (this.still.matches) return;
      this.speed[b] += beat * 9;
      if (this.chips.length < 40 && Math.random() < beat * 1.6) this.chips.push({ b, x: (Math.random() - 0.5) * 0.6, y: null, vx: (Math.random() - 0.5) * 3.2, vy: -(4 + Math.random() * 7), a: Math.random() * 3, va: (Math.random() - 0.5) * 9, s: 0.34 + Math.random() * 0.3, t: 0, end: 0.8 + Math.random() * 0.7 });
    }
    /** Nothing plays: the pieces rise under the pointer. */
    touch(x) {
      const side = (this.side || 0) / Math.min(2.5, devicePixelRatio || 1), W = this.canvas.clientWidth - 2 * side;
      for (let b = 0; b < N; b++) { const d = x == null ? 99 : ((b + 0.5) / N - (x - side) / W) * N; this.poke[b] = 0.46 * Math.exp((-d * d) / 7); }
      this.wake();
    }
    /** Once, when the page opens: a sound with music in it, the music goes, the voice stays, then quiet. */
    hello() {
      const say = (b) => Math.max(0, 0.75 * Math.exp(-((b - 9) ** 2) / 22) + 0.5 * Math.exp(-((b - 19) ** 2) / 9)), song = (b) => 0.42 + 0.3 * Math.abs(Math.sin(b * 0.9 + 0.5)), later = (ms, f) => { this.greeting = setTimeout(() => { f(); this.wake(); }, ms); };
      this.born = performance.now() + 60;
      later(420, () => { for (let b = 0; b < N; b++) { this.toVoice[b] = say(b) * 0.9; this.toAll[b] = Math.min(0.96, Math.max(song(b), this.toVoice[b] + 0.1)); }
        later(620, () => { for (let b = 0; b < N; b++) { this.kick(b, 0.5 + 0.3 * Math.random()); this.toAll[b] = this.toVoice[b]; }
          later(900, () => { this.toAll.fill(0); this.toVoice.fill(0); }); }); });
    }

    draw(now) {
      this.frame = 0;
      const c = this.canvas, g = this.g, dpr = Math.min(2.5, devicePixelRatio || 1), W = Math.round(c.clientWidth * dpr), H = Math.round(c.clientHeight * dpr);
      if (!W || !H) return;
      if (c.width !== W || c.height !== H) { c.width = W; c.height = H; this.look = null; }
      const css = this.look ? null : getComputedStyle(c), side = css ? (this.side = (parseFloat(css.getPropertyValue("--in")) || 0) * dpr) : this.side;
      const step = (W - 2 * side) / N, w = Math.max(3, Math.round(step * 0.66)), half = w >> 1, floor = H - Math.round(w * 0.55), high = (H - w) * 0.8;
      if (css) { const v = (n, m) => css.getPropertyValue(n) || css.getPropertyValue(m); this.look = { mint: piece(v("--p-mint", "--mint"), w), gold: piece(v("--p-gold", "--gold"), w), rest: piece(v("--p-rest", "--rest"), w), shadow: shadow(w) }; }
      const { mint, gold, rest, shadow: dark } = this.look, dt = Math.min(0.05, (now - this.last) / 1000) || 0.016, still = this.still.matches; this.last = now;
      const quiet = now - this.seen > 700;
      let busy = this.chips.length > 0;
      const move = (x, to, more) => {
        for (let b = 0; b < N; b++) {
          const goal = more ? Math.max(to[b], more[b]) : to[b], k = still ? 5 : goal > x[b] ? 24 : 8;
          x[b] += (goal - x[b]) * (1 - Math.exp(-k * dt));
          if (Math.abs(goal - x[b]) > 0.002) busy = true;
        }
      };
      move(this.all, this.toAll, quiet && this.poke); move(this.voice, this.toVoice, quiet && this.poke);
      g.clearRect(0, 0, W, H);
      const top = F();
      for (let b = 0; b < N; b++) {
        const x = Math.round(side + b * step + (step - w) / 2);
        let size = 1, hop = 0;
        if (this.born) { const p = (now - this.born - b * 14) / 300; if (p < 1) { busy = true; if (p <= 0) continue; size = 1 - Math.pow(1 - p, 3) * Math.cos(p * 5); } }
        if (this.wave) { const p = (now - this.wave - b * 32) / 520; if (p > 0 && p < 1) hop = Math.sin(p * Math.PI) ** 2 * w * 1.1; if (p < 1) busy = true; }
        // the gold rests a little above the mint, jumps when kicked, and lies on it while the original is heard
        const goal = this.held ? -0.12 : 0.34, a = (goal - this.gap[b]) * 210 - this.speed[b] * 15; this.speed[b] += a * dt; this.gap[b] = Math.max(-0.12, this.gap[b] + this.speed[b] * dt);
        const full = this.all[b] * high, kept = Math.min(full, this.voice[b] * high), music = full - kept;
        if (music > 2 && (Math.abs(this.speed[b]) > 0.02 || Math.abs(goal - this.gap[b]) > 0.01)) busy = true;
        g.globalAlpha = hop ? 1 - hop / w * 0.5 : 1; g.drawImage(dark, x - half, floor - half, 2 * w, w); g.globalAlpha = 1;
        const h = Math.round(w + kept), y = floor - h - Math.round(hop), low = kept < w * 0.22;
        if (size !== 1) { const d = Math.round(w * Math.min(1, Math.max(0.1, size))); put(g, rest, x, floor - d, d); top[b] = floor - d; continue; }
        put(g, low ? rest : mint, x, y, h); top[b] = y;
        if (music > w * 0.3) { const m = Math.round(Math.max(w * 0.5, music - w * 0.34)), up = Math.round(this.gap[b] * w); put(g, gold, x, Math.max(0, y - up - m), m); top[b] = Math.max(0, y - up - m); }
      }
      if (this.born && now - this.born > 800) this.born = 0;
      if (this.wave && now - this.wave > N * 32 + 520) this.wave = 0;
      for (const p of this.chips) {
        if (p.y == null) { p.x = side + (p.b + 0.5) * step + p.x * w; p.y = Math.max(w, top[p.b] || floor); }
        p.t += dt; p.x += p.vx * w * dt; p.y += p.vy * w * dt; p.vy *= 1 - 0.5 * dt; p.a += p.va * dt;
        const left = 1 - p.t / p.end; if (left <= 0) continue;
        const s = p.s * w * Math.min(1, left * 3); g.setTransform(Math.cos(p.a), Math.sin(p.a), -Math.sin(p.a), Math.cos(p.a), p.x, p.y); g.globalAlpha = Math.min(1, left * 2.2); g.drawImage(gold, -s / 2, -s * 1.1, s, s * 2.2);
      }
      g.setTransform(1, 0, 0, 1, 0, 0); g.globalAlpha = 1;
      this.chips = this.chips.filter((p) => p.t < p.end);
      if (busy) this.wake();
    }
  }

  root.UnTune = Object.assign(root.UnTune || {}, { Bars, piece, put });
})(typeof globalThis !== "undefined" ? globalThis : self);
