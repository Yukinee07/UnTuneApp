/* UnTune live engine, model side. A worker of its own, so nothing the page does can delay the sound.
 *
 * In:  init   { base, model: "auto" | "best" | "light", threads }   -> ready { model, threads, ms } or failed { error }
 *      live   + a MessagePort to untune-worklet.js
 *      set    { removal, strength, gaps, volume, clarity, lowcut, original }   0..100, 0..100, 0..100, dB, dB, Hz
 *      watch  { on }      send the numbers for the live picture
 * Out: stats four times a second, bands about 25 times a second while watched, slow when this computer cannot keep up
 */
importScripts("lib/ort.wasm.min.js", "untune-runtime.js");
const NAMES = { best: "untune_v19_core_int8", light: "untune_light_v19_int8" };
let sep = null, port = null, tone = null, watch = false;
let set = { removal: 100, strength: 0, gaps: 70, volume: 0, clarity: 0, lowcut: 0, original: false };

class Tone {                                              // the same filters as in the Windows and Android apps
  constructor(rate) {
    this.rate = rate; this.wet = this.gain = null; this.cut = this.clear = -1;
    this.hp = new Float64Array(5); this.pk = new Float64Array(5);
    this.hs = new Float64Array(4); this.ps = new Float64Array(4);
  }

  static step(k, s, o, x) {
    const y = k[0] * x + s[o];
    s[o] = k[1] * x - k[3] * y + s[o + 1]; s[o + 1] = k[2] * x - k[4] * y;
    return y;
  }

  run(y, dry) {
    if (set.lowcut !== this.cut) {
      this.cut = set.lowcut;
      const w = (2 * Math.PI * Math.max(20, this.cut)) / this.rate, c = Math.cos(w), a = Math.sin(w) / 1.4142, z = 1 + a;
      this.hp.set([(1 + c) / 2 / z, -(1 + c) / z, (1 + c) / 2 / z, (-2 * c) / z, (1 - a) / z]);
    }
    if (set.clarity !== this.clear) {
      this.clear = set.clarity;
      const g = Math.pow(10, this.clear / 40), w = (2 * Math.PI * 3000) / this.rate, c = Math.cos(w), a = Math.sin(w) / 1.6, z = 1 + a / g;
      this.pk.set([(1 + a * g) / z, (-2 * c) / z, (1 - a * g) / z, (-2 * c) / z, (1 - a / g) / z]);
    }
    const wetGoal = set.original ? 0 : set.removal / 100, gainGoal = Math.pow(10, set.volume / 20), n = y[0].length;
    if (this.wet === null) { this.wet = wetGoal; this.gain = gainGoal; }
    const cut = this.cut > 25 && !set.original, clear = this.clear > 0.05 && !set.original;
    for (let c = 0; c < 2; c++) {
      const v = y[c], d = dry[c];
      for (let i = 0; i < n; i++) {
        const t = (i + 1) / n, wet = this.wet + (wetGoal - this.wet) * t;
        let x = wet * v[i] + (1 - wet) * d[i];
        if (cut) x = Tone.step(this.hp, this.hs, 2 * c, x);
        if (clear) x = Tone.step(this.pk, this.ps, 2 * c, x);
        x *= this.gain + (gainGoal - this.gain) * t;
        const a = Math.abs(x);
        v[i] = a > 0.8 ? Math.sign(x) * (0.8 + 0.2 * Math.tanh((a - 0.8) / 0.2)) : x;
      }
    }
    this.wet = wetGoal; this.gain = gainGoal;
  }
}

async function load(name) {
  const [meta, bytes] = await Promise.all([fetch(`model/${NAMES[name]}.json`).then(ok).then((r) => r.json()), fetch(`model/${NAMES[name]}.onnx`).then(ok).then((r) => r.arrayBuffer())]);
  return UnTune.Separator.create(ort, bytes, meta);
}
function ok(r) { if (!r.ok) throw new Error("model file " + r.status); return r; }

/** The time of a slow block (1 in 10), in ms. */
async function time(s, blocks = 40) {
  const x = [0, 1].map(() => Float32Array.from({ length: s.M }, () => 0.2 * (Math.random() - 0.5))), t = [];
  for (let i = -12; i < blocks; i++) { await s.processHop(x); if (i >= 0) t.push(s.lastMs); }
  s.reset();
  return t.sort((a, b) => a - b)[Math.floor(0.9 * blocks)];
}

let chain = Promise.resolve(), queue = 0, quiet = 100, dry = null, spare = null;
let count = 0, sum = 0, max = 0, inE = 0, outE = 0, lastStats = 0, lastBands = 0, slowSince = 0;

async function hop(d) {
  const x = [d.l, d.r], n = d.l.length;
  let peak = 0;
  for (let i = 0; i < n; i++) { const a = Math.abs(x[0][i]), b = Math.abs(x[1][i]); if (a > peak) peak = a; if (b > peak) peak = b; inE += a * a + b * b; }
  quiet = peak < 1e-5 ? quiet + 1 : 0;
  sep.strength = set.strength / 100; sep.gaps = set.gaps / 100; sep.watch = watch;
  let y;
  if (quiet > 40) {                                       // nothing plays: the model rests, and starts fresh with the next sound
    if (quiet === 41) { sep.reset(); sep.bandIn.fill(0); sep.bandVoice.fill(0); }
    y = [new Float32Array(n), new Float32Array(n)];
  } else {
    y = await sep.processHop(x);
    sum += sep.lastMs; count++; if (sep.lastMs > max) max = sep.lastMs;
  }
  tone.run(y, dry || (dry = [new Float32Array(n), new Float32Array(n)]));
  dry = x;                                                // the voice is one block behind
  for (let i = 0; i < n; i++) outE += y[0][i] * y[0][i] + y[1][i] * y[1][i];
  port.postMessage({ l: y[0], r: y[1], sound: quiet < 2 }, [y[0].buffer, y[1].buffer]);
  queue--;
  report(n);
}

let blocks = 0;
function report(n) {
  blocks++;
  const now = performance.now();
  if (watch && now - lastBands > 38) {
    lastBands = now;
    postMessage({ type: "bands", in: sep.bandIn.slice(), voice: (set.original ? sep.bandIn : sep.bandVoice).slice() });
  }
  if (now - lastStats < 250) return;
  const db = (e) => Math.max(-100, 10 * Math.log10(e / (2 * n * blocks) + 1e-10)), ms = count ? sum / count : 0;
  postMessage({ type: "stats", ms, max, inDb: db(inE), outDb: db(outE), silent: quiet > 60, queue });
  // blocks pile up: this computer cannot keep up with this model
  if (count && ms > 10.8) { if (!slowSince) slowSince = now; else if (now - slowSince > 1500) { slowSince = now + 60000; postMessage({ type: "slow" }); } } else if (now > slowSince) slowSince = 0;
  lastStats = now; count = sum = max = inE = outE = blocks = 0;
}

onmessage = async (e) => {
  const m = e.data;
  if (m.type === "set") { Object.assign(set, m.set); return; }
  if (m.type === "watch") { watch = m.on; if (sep && !watch) { sep.bandIn.fill(0); sep.bandVoice.fill(0); } return; }
  if (m.type === "live") {
    if (port) port.close();
    port = e.ports[0]; sep.reset(); tone = new Tone(sep.sr); dry = null; quiet = 100; queue = 0; slowSince = 0; chain = Promise.resolve();
    port.onmessage = (h) => {
      if (queue > 40) return;                             // half a second behind: leave blocks out instead of falling further back
      queue++;
      chain = chain.then(() => hop(h.data)).catch((x) => postMessage({ type: "error", error: String((x && x.message) || x) }));
    };
    return;
  }
  if (m.type !== "init") return;
  try {
    ort.env.wasm.wasmPaths = new URL("lib/", location.href).href;
    ort.env.wasm.numThreads = m.threads || 1;
    ort.env.wasm.proxy = false;
    ort.env.logLevel = "error";
    let model = m.model === "light" ? "light" : "best";
    sep = await load(model);
    let ms = await time(sep);
    postMessage({ type: "timed", model, ms });
    if (m.model === "auto" && ms > 10.2) { sep.session.release(); model = "light"; sep = await load(model); ms = await time(sep, 10); }
    tone = new Tone(sep.sr);
    postMessage({ type: "ready", model, threads: ort.env.wasm.numThreads, ms });
  } catch (x) { postMessage({ type: "failed", error: String((x && x.message) || x) }); }
};
