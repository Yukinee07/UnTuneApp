/* UnTune sound input and output (AudioWorkletProcessor). Runs on the browser's own audio thread.
 *
 * Collects the sound into blocks of 512 samples and sends them straight to the worker that runs the model
 * (untune-worker.js). The page is not involved, so a busy page cannot make a gap. The voice comes back and is
 * played from a small reserve. The reserve sets itself:
 *   - after a gap it grows by 3 ms, after a minute without gaps it shrinks by 0.5 ms,
 *   - sound that piled up while the computer was busy is played 0.4% faster until it is gone,
 *     so the voice does not stay behind the picture.
 */
const TAPS = 16, HALF = TAPS / 2, PHASES = 128;
const KERNEL = (() => {                                   // windowed sinc, to read between two samples without dulling the voice
  const k = new Float32Array((PHASES + 1) * TAPS);
  for (let p = 0; p <= PHASES; p++) {
    let sum = 0;
    for (let t = 0; t < TAPS; t++) {
      const x = t - (HALF - 1) - p / PHASES, w = Math.abs(x) >= HALF ? 0 : 0.5 + 0.5 * Math.cos((Math.PI * x) / HALF);
      const v = Math.abs(x) < 1e-9 ? 1 : (Math.sin(Math.PI * x) / (Math.PI * x)) * w;
      k[p * TAPS + t] = v; sum += v;
    }
    for (let t = 0; t < TAPS; t++) k[p * TAPS + t] /= sum;
  }
  return k;
})();
const FADE = 128;

class UnTuneIO extends AudioWorkletProcessor {
  constructor(options) {
    super();
    const o = (options && options.processorOptions) || {};
    this.hop = o.hop || 512;
    this.reserveMs = Math.min(80, Math.max(4, o.reserveMs || 8));
    this.size = 1 << 16; this.mask = this.size - 1;       // 1.5 s
    this.fifo = [new Float32Array(this.size), new Float32Array(this.size)];
    this.w = 0; this.r = 0;                               // written, and read (with a fraction)
    this.pool = [];                                       // blocks to use again: nothing is allocated while it plays
    this.take(); this.pos = 0;
    this.playing = false; this.speed = 1; this.fadeIn = 0;
    this.gaps = 0; this.frames = 0; this.calm = 0; this.lastSound = -1e9; this.gapAt = -1e9;
    this.least = Infinity; this.before = Infinity; this.tick = 0; this.sum = 0; this.n = 0;
    this.alive = true;
    this.port.onmessage = (e) => {
      if (e.data.type === "engine") {
        if (this.engine) { this.engine.onmessage = null; this.engine.close(); this.reserveMs = Math.min(12, this.reserveMs); }   // another model takes over
        this.engine = e.ports[0];
        this.engine.onmessage = (m) => this.push(m.data);
      } else if (e.data.type === "stop") this.alive = false;
    };
  }

  take() { this.block = this.pool.pop() || { l: new Float32Array(this.hop), r: new Float32Array(this.hop) }; }

  push(d) {
    const { l, r } = d, n = l.length;
    if (this.w - this.r + n < this.size) {
      for (let i = 0; i < n; i++) { const k = (this.w + i) & this.mask; this.fifo[0][k] = l[i]; this.fifo[1][k] = r[i]; }
      this.w += n;
      if (d.sound) this.lastSound = this.frames;
    }
    if (this.pool.length < 8) this.pool.push({ l, r });
  }

  collect(input) {
    if (!input || !input.length || !this.engine) return;
    const a = input[0], b = input[1] || input[0];
    for (let i = 0; i < a.length; i++) {
      this.block.l[this.pos] = a[i]; this.block.r[this.pos] = b[i];
      if (++this.pos === this.hop) {
        this.engine.postMessage(this.block, [this.block.l.buffer, this.block.r.buffer]);
        this.take(); this.pos = 0;
      }
    }
  }

  process(inputs, outputs) {
    if (!this.alive) return false;
    this.collect(inputs[0]);
    const out = outputs[0], n = out[0].length, ms = sampleRate / 1000;
    let have = this.w - this.r - HALF - 1;
    if (!this.playing) {
      const need = this.hop + n + this.reserveMs * ms;     // the next block of the engine, ours, and the reserve
      if (have >= need) {
        if (have > need + 1024) this.r = this.w - need - HALF - 1;
        have = this.w - this.r - HALF - 1;
        this.playing = true; this.fadeIn = 0; this.least = this.before = Infinity; this.tick = 0;
        if (this.frames - this.gapAt < 250 * ms) {         // the sound went on after a short hole: that was a gap
          this.gaps++; this.calm = 0; this.reserveMs = Math.min(80, this.reserveMs + 3);
        }
        this.gapAt = -1e9;
      }
    }
    const can = this.playing ? Math.max(0, Math.min(n, Math.floor(have / this.speed))) : 0, ends = this.playing && can < n;
    const L = this.fifo[0], R = this.fifo[1], ol = out[0], or = out[1] || out[0];
    for (let i = 0; i < can; i++) {
      const whole = Math.floor(this.r), part = this.r - whole;
      let l, r;
      if (part < 1e-6) { l = L[whole & this.mask]; r = R[whole & this.mask]; }
      else {
        const p = part * PHASES, q = Math.floor(p), m = p - q, first = whole - (HALF - 1);
        l = r = 0;
        for (let t = 0, a = q * TAPS; t < TAPS; t++, a++) {
          const c = KERNEL[a] + m * (KERNEL[a + TAPS] - KERNEL[a]), k = (first + t) & this.mask;
          l += c * L[k]; r += c * R[k];
        }
      }
      let g = 1;
      if (this.fadeIn < FADE) g = ++this.fadeIn / FADE;
      if (ends && can - i <= FADE) g = Math.min(g, (can - i - 1) / FADE);
      ol[i] = l * g; or[i] = r * g;
      this.r += this.speed;
    }
    for (let i = can; i < n; i++) ol[i] = or[i] = 0;
    this.frames += n;
    if (ends) {
      this.playing = false; this.speed = 1; this.r = Math.round(this.r);
      if (this.frames - this.lastSound < 60 * ms) this.gapAt = this.frames;
    }
    if (this.playing) this.steer(this.w - this.r - HALF - 1, n, ms);
    if ((this.tock = (this.tock || 0) + n) >= sampleRate / 4) {
      this.tock = 0;
      this.port.postMessage({ type: "stats", gaps: this.gaps, reserveMs: this.reserveMs, queuedMs: this.n ? this.sum / this.n / ms : 0 });
      this.sum = this.n = 0;
    }
    return true;
  }

  steer(left, n, ms) {
    this.sum += left; this.n++;
    this.least = Math.min(this.least, left);
    this.tick += n; this.calm += n;
    if (this.tick < sampleRate / 2) return;
    const tight = Math.min(this.least, this.before), extra = tight - this.reserveMs * ms;
    this.before = this.least; this.least = Infinity; this.tick = 0;
    if (extra > 60 * ms) { this.r = Math.round(this.r + extra); this.fadeIn = 0; this.before = Infinity; }   // far behind: jump once
    if (extra > 5 * ms) this.speed = 1.004;
    else if (extra < 1 * ms && this.speed !== 1) { this.speed = 1; this.r = Math.round(this.r); }
    if (this.calm > 60000 * ms) { this.calm = 0; this.reserveMs = Math.max(4, this.reserveMs - 0.5); }
  }
}

registerProcessor("untune-io", UnTuneIO);
