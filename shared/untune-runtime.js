/* UnTune browser runtime: streaming voice separation with ONNX Runtime Web, no server.
 *
 * The model file holds the network for one frame of sound only; this file does the Fourier transforms. For every hop of 512 new samples per
 * channel (44.1 kHz stereo):
 *   1. frame = last 2048 samples of each channel (1536 kept from before + the 512 new ones)
 *   2. spec  = rfft(frame * analysis_window)               -> 1025 complex bins per channel
 *   3. voice_spec, state = model(spec, state)               (ONNX Runtime Web, WebAssembly)
 *   4. seg   = irfft(voice_spec, 2048), last 1024 samples, times synthesis_tail
 *   5. seg[:512] += kept overlap; output seg[:512]; keep seg[512:]
 * Output sample i is input sample i - 512 (11.6 ms); 23.2 ms algorithmic latency in total.
 *
 * Works in a page, a worker, an extension's offscreen document and in Node (for the tests):
 *   const sep = await UnTune.Separator.create(ort, modelBytes, meta);
 *   const [l, r] = await sep.processHop(left512, right512);
 */
(function (root) {
  "use strict";

  // ------------------------------------------------------------------ FFT (radix 2, in place)
  class FFT {
    constructor(n) {
      if (n & (n - 1)) throw new Error("FFT size must be a power of two");
      this.n = n;
      this.rev = new Uint32Array(n);
      const bits = Math.log2(n);
      for (let i = 0; i < n; i++) {
        let r = 0;
        for (let b = 0; b < bits; b++) r |= ((i >> b) & 1) << (bits - 1 - b);
        this.rev[i] = r;
      }
      this.cos = new Float64Array(n / 2);
      this.sin = new Float64Array(n / 2);
      for (let i = 0; i < n / 2; i++) {
        this.cos[i] = Math.cos((2 * Math.PI * i) / n);
        this.sin[i] = Math.sin((2 * Math.PI * i) / n);
      }
    }

    /** In-place complex FFT. inverse = true computes the unscaled inverse transform. */
    transform(re, im, inverse = false) {
      const n = this.n, rev = this.rev;
      for (let i = 0; i < n; i++) {
        const j = rev[i];
        if (j > i) {
          let t = re[i]; re[i] = re[j]; re[j] = t;
          t = im[i]; im[i] = im[j]; im[j] = t;
        }
      }
      const sgn = inverse ? 1 : -1;
      for (let size = 2; size <= n; size <<= 1) {
        const half = size >> 1, step = n / size;
        for (let start = 0; start < n; start += size) {
          for (let k = 0; k < half; k++) {
            const wr = this.cos[k * step], wi = sgn * this.sin[k * step];
            const a = start + k, b = a + half;
            const xr = re[b] * wr - im[b] * wi;
            const xi = re[b] * wi + im[b] * wr;
            re[b] = re[a] - xr; im[b] = im[a] - xi;
            re[a] += xr; im[a] += xi;
          }
        }
      }
    }
  }

  const BANDS = 28;

  // ------------------------------------------------------------------ separator
  class Separator {
    /**
     * ort: the onnxruntime-web module; model: URL string or ArrayBuffer/Uint8Array of the .onnx file;
     * meta: the model's .json (windows, shapes, state names).
     */
    static async create(ort, model, meta, options = {}) {
      const opts = Object.assign({ executionProviders: ["wasm"], graphOptimizationLevel: "all" }, options);
      const src = typeof model === "string" ? model : new Uint8Array(model);
      const session = await ort.InferenceSession.create(src, opts);
      return new Separator(ort, session, meta);
    }

    constructor(ort, session, meta) {
      this.ort = ort;
      this.session = session;
      this.meta = meta;
      this.N = meta.n_fft; this.M = meta.hop; this.C = meta.channels;
      this.S = meta.synthesis_support; this.F = this.N / 2 + 1;
      this.latency = meta.latency_samples;
      this.sr = meta.sr;
      this.ana = Float32Array.from(meta.analysis_window);
      this.syn = Float32Array.from(meta.synthesis_tail);
      this.stateNames = meta.state_inputs;
      this.stateShapes = meta.state_shapes;
      this.outNames = session.outputNames;
      this.fft = new FFT(this.N);
      this.re = new Float64Array(this.N);
      this.im = new Float64Array(this.N);
      this.spec = new Float32Array(this.F * this.C * 2);
      this.lastMs = 0;
      this.strength = 0; this.gaps = 0;                  // 0 to 1; both 0 = the plain model output
      this.watch = false;
      this.bandIn = new Float32Array(BANDS); this.bandVoice = new Float32Array(BANDS);
      this.bandOf = Int8Array.from({ length: this.F }, (_, f) => {
        const hz = (f * this.sr) / this.N;
        return hz < 60 || hz > 16000 ? -1 : Math.min(BANDS - 1, Math.floor((BANDS * Math.log(hz / 60)) / Math.log(16000 / 60)));
      });
      this.narrow = [...Array(BANDS).keys()].filter((b) => !this.bandOf.includes(b));   // narrower than one frequency step
      this.reset();
    }

    reset() {
      const { C, N, M, S } = this;
      this.gapLevel = 0;
      this.inBuf = Array.from({ length: C }, () => new Float32Array(N - M));
      this.ola = Array.from({ length: C }, () => new Float32Array(S - M));
      this.state = this.stateShapes.map((s) => new this.ort.Tensor("float32",
        new Float32Array(s.reduce((a, b) => a * b, 1)), s));
    }

    /** One hop: arrays of C Float32Array(512) -> arrays of C Float32Array(512), the voice, 512 samples late. */
    async processHop(hop) {
      const t0 = (typeof performance !== "undefined" ? performance : Date).now();
      const { C, N, M, S, F, re, im, spec, ana, syn } = this;
      for (let c = 0; c < C; c++) {                      // steps 1 and 2
        const keep = this.inBuf[c], x = hop[c];
        for (let n = 0; n < N - M; n++) { re[n] = keep[n] * ana[n]; im[n] = 0; }
        for (let n = 0; n < M; n++) { re[N - M + n] = x[n] * ana[N - M + n]; im[N - M + n] = 0; }
        keep.copyWithin(0, M);
        keep.set(x, N - 2 * M);
        this.fft.transform(re, im, false);
        for (let f = 0; f < F; f++) {
          const o = (f * C + c) * 2;
          spec[o] = re[f]; spec[o + 1] = im[f];
        }
      }
      const feeds = { spec: new this.ort.Tensor("float32", spec, [1, F, C, 2]) };
      this.stateNames.forEach((name, i) => { feeds[name] = this.state[i]; });
      const res = await this.session.run(feeds);           // step 3
      const Y = res[this.outNames[0]].data;
      this._controls(spec, Y);
      this.state = this.outNames.slice(1).map((n) => res[n]);
      const out = [];
      for (let c = 0; c < C; c++) {                      // steps 4 and 5
        for (let f = 0; f < F; f++) {
          const o = (f * C + c) * 2;
          re[f] = Y[o]; im[f] = Y[o + 1];
        }
        for (let f = 1; f < N / 2; f++) { re[N - f] = re[f]; im[N - f] = -im[f]; }   // Hermitian
        im[0] = 0; im[N / 2] = 0;
        this.fft.transform(re, im, true);
        const y = new Float32Array(M), ola = this.ola[c], base = N - S;
        for (let n = 0; n < M; n++) y[n] = (re[base + n] / N) * syn[n] + ola[n];
        for (let n = 0; n < S - M; n++) ola[n] = (re[base + M + n] / N) * syn[M + n];
        out.push(y);
      }
      this.lastMs = (typeof performance !== "undefined" ? performance : Date).now() - t0;
      return out;
    }

    /* strength: the gain the model chose for each frequency, raised to the power 1 + strength.
     * gaps: turns the output down while the model keeps almost nothing of the input (nobody is speaking).
     * With watch on, bandIn and bandVoice hold the power of the sound and of the voice in BANDS parts of the
     * spectrum (60 Hz to 16 kHz, evenly spaced to the ear). The live picture is drawn from them. */
    _controls(X, Y) {
      const s = this.strength, g = this.gaps, W = this.C * 2, watch = this.watch;
      if (!(s > 0) && !(g > 0) && !watch) return;
      const { bandOf, bandIn, bandVoice } = this;
      if (watch) { bandIn.fill(0); bandVoice.fill(0); }
      let pin = 1e-9, pout = 1e-9;
      for (let f = 0; f < this.F; f++) {
        let px = 1e-12, py = 0;
        const from = f * W, to = from + W;
        for (let o = from; o < to; o++) { px += X[o] * X[o]; py += Y[o] * Y[o]; }
        pin += px; pout += py;
        if (s > 0 && py < px) { const a = Math.pow(py / px, 0.5 * s); for (let o = from; o < to; o++) Y[o] *= a; py *= a * a; }
        if (watch && bandOf[f] >= 0) { bandIn[bandOf[f]] += px; bandVoice[bandOf[f]] += py; }
      }
      if (watch) for (const b of this.narrow) { const n = b > 0 ? b - 1 : 1; bandIn[b] = bandIn[n]; bandVoice[b] = bandVoice[n]; }
      if (!(g > 0)) return;
      const kept = 10 * Math.log10(pout / pin);
      this.gapLevel = kept > this.gapLevel ? kept : 0.85 * this.gapLevel + 0.15 * kept;
      const cut = Math.min(24, Math.max(0, (-25 + 15 * g - this.gapLevel) * 2));
      if (cut > 0) {
        const a = Math.pow(10, -cut / 20);
        for (let i = 0; i < Y.length; i++) Y[i] *= a;
        if (watch) for (let b = 0; b < BANDS; b++) bandVoice[b] *= a * a;
      }
    }

    /** Whole signal: arrays of C Float32Array(L) -> voice, time-aligned with the input. */
    async processAll(x, onProgress) {
      const { C, M, latency } = this;
      const L = x[0].length;
      const n = Math.ceil((L + latency) / M);
      const out = Array.from({ length: C }, () => new Float32Array(n * M));
      this.reset();
      const hop = Array.from({ length: C }, () => new Float32Array(M));
      for (let t = 0; t < n; t++) {
        for (let c = 0; c < C; c++) {
          hop[c].fill(0);
          const a = t * M;
          if (a < L) hop[c].set(x[c].subarray(a, Math.min(L, a + M)));
        }
        const y = await this.processHop(hop);
        for (let c = 0; c < C; c++) out[c].set(y[c], t * M);
        if (onProgress && t % 200 === 0) await onProgress(t / n);
      }
      return out.map((o) => o.slice(latency, latency + L));
    }
  }

  root.UnTune = Object.assign(root.UnTune || {}, { FFT, Separator, BANDS });
  if (typeof module !== "undefined" && module.exports) module.exports = root.UnTune;
})(typeof globalThis !== "undefined" ? globalThis : self);
