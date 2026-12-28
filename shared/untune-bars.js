/* The live picture of UnTune. Every bar is one part of the sound, low notes left, high notes right.
 * Mint is the voice that stays, gold is the music that was taken out. The numbers come from the model itself.
 *
 *   const bars = new UnTune.Bars(canvas);  bars.show(inPower, voicePower);  bars.rest();
 * The colours are the CSS variables --mint, --gold and --rest of the canvas.
 */
(function (root) {
  "use strict";
  const N = 28, db = (p) => 10 * Math.log10(p + 1e-9) - 57, clamp = (v) => Math.max(0, Math.min(1, v));

  class Bars {
    constructor(canvas) {
      this.canvas = canvas; this.g = canvas.getContext("2d");
      this.all = new Float64Array(N); this.voice = new Float64Array(N);
      this.toAll = new Float64Array(N); this.toVoice = new Float64Array(N);
      this.top = -30; this.last = 0; this.frame = 0; this.seen = 0;
      this.still = matchMedia("(prefers-reduced-motion: reduce)");
      new ResizeObserver(() => this.wake()).observe(canvas);
      new MutationObserver(() => this.wake()).observe(document.documentElement, { attributes: true, attributeFilter: ["data-theme"] });
      matchMedia("(prefers-color-scheme: dark)").addEventListener("change", () => this.wake());
      this.wake();
    }

    show(input, voice) {
      let loudest = -75;
      for (let b = 0; b < N; b++) loudest = Math.max(loudest, db(input[b]) + 0.35 * b);
      this.top += (Math.max(-48, loudest) - this.top) * (loudest > this.top ? 0.4 : 0.02);   // quiet and loud videos both fill the picture
      for (let b = 0; b < N; b++) {
        this.toAll[b] = clamp((db(input[b]) + 0.35 * b - this.top + 42) / 46);
        this.toVoice[b] = Math.min(this.toAll[b], clamp((db(voice[b]) + 0.35 * b - this.top + 42) / 46));
      }
      this.seen = performance.now();
      this.wake();
    }

    rest() { this.toAll.fill(0); this.toVoice.fill(0); this.wake(); }
    wake() { if (!this.frame) this.frame = requestAnimationFrame((t) => this.draw(t)); }

    draw(now) {
      this.frame = 0;
      const c = this.canvas, g = this.g, dpr = Math.min(3, devicePixelRatio || 1), W = c.clientWidth, H = c.clientHeight;
      if (!W || !H) return;
      if (c.width !== Math.round(W * dpr) || c.height !== Math.round(H * dpr)) { c.width = Math.round(W * dpr); c.height = Math.round(H * dpr); }
      const dt = Math.min(0.1, (now - this.last) / 1000) || 0.016; this.last = now;
      let change = 0;
      const move = (x, to) => {
        for (let b = 0; b < N; b++) {
          const from = x[b], k = this.still.matches ? 5 : to[b] > from ? 26 : 9;
          x[b] += (to[b] - from) * (1 - Math.exp(-k * dt));
          change = Math.max(change, Math.abs(to[b] - x[b]));
        }
      };
      move(this.all, this.toAll); move(this.voice, this.toVoice);
      const css = getComputedStyle(c), mint = css.getPropertyValue("--mint"), gold = css.getPropertyValue("--gold"), rest = css.getPropertyValue("--rest");
      g.setTransform(dpr, 0, 0, dpr, 0, 0);
      g.clearRect(0, 0, W, H);
      const step = W / N, w = Math.max(3, step * 0.56), r = w / 2, box = (x, y, h, colour) => { g.fillStyle = colour; g.beginPath(); g.roundRect(x, y, w, h, Math.min(r, h / 2)); g.fill(); };
      for (let b = 0; b < N; b++) {
        const x = b * step + (step - w) / 2, full = this.all[b] * (H - w), kept = Math.min(full, this.voice[b] * (H - w));
        if (full < 2) { box(x, H - w, w, rest); continue; }
        const split = full - kept > w * 0.7;
        if (split && full - kept - 3 > 0) box(x, H - full - w, Math.max(w * 0.6, full - kept - 3), gold);
        const h = split ? kept + w : full + w;
        box(x, H - h, h, kept < 1.5 && split ? rest : mint);
      }
      if (change > 0.002) this.wake();
    }
  }

  root.UnTune = Object.assign(root.UnTune || {}, { Bars });
})(typeof globalThis !== "undefined" ? globalThis : self);
