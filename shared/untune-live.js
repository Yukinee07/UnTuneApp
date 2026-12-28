/* UnTune live engine, page side: any MediaStream (a browser tab, a microphone) in, voice out.
 *
 *   const live = new UnTune.Live({ base, onStats, onBands, onEnd });
 *   await live.start(stream, settings);     settings: see untune-worker.js, plus model
 *   live.set({ gaps: 70 });  live.watch(true);  await live.stop();
 *
 * Sound path: stream -> AudioWorklet -> worker (V19) -> AudioWorklet -> speakers. The page only starts and stops it.
 * Delay: 23 ms for the model (it hears a little ahead), its computing time, the reserve and the sound device.
 */
(function (root) {
  "use strict";
  const KEY = "untune.reserve";

  /** Threads for the model. More than one needs a page that is cross-origin isolated. */
  function threads() {
    if (!root.crossOriginIsolated) return 1;
    return Math.max(1, Math.min(4, Math.floor((navigator.hardwareConcurrency || 2) / 2)));
  }

  class Live {
    constructor({ base = "", onStats = () => {}, onBands = () => {}, onEnd = () => {} } = {}) {
      Object.assign(this, { base, onStats, onBands, onEnd });
      this.model = ""; this.asked = ""; this.stats = {}; this.settings = {}; this.changing = false; this.watching = false; this.worker = null; this.ctx = null;
    }

    /** Loads the model. Kept after stop(), so the next start is quick. */
    prepare(model = "auto") {
      if (this.worker && this.asked === model) return this.ready;
      this.discard();
      this.asked = model;
      [this.worker, this.ready] = this.load(model);
      const w = this.worker;
      this.ready.catch(() => { if (this.worker === w) this.discard(); });
      return this.ready;
    }

    load(model) {
      const w = new Worker(this.base + "untune-worker.js");
      const ready = new Promise((yes, no) => {
        w.onerror = (e) => no(new Error(e.message || "the model worker could not start"));
        w.onmessage = ({ data: d }) => {
          if (d.type === "ready") { this.model = d.model; w.onerror = null; yes(d); }
          else if (d.type === "failed") no(new Error("model: " + d.error));
          else if (this.worker !== w) return;                       // an old worker that is being replaced
          else if (d.type === "bands") this.onBands(d);
          else if (d.type === "stats") { Object.assign(this.stats, d); this.tell(); }
          else if (d.type === "slow") this.lighter();
          else if (d.type === "error") this.end(new Error(d.error));
        };
      });
      w.postMessage({ type: "init", model, threads: threads() });
      return [w, ready];
    }

    /** V19 is too slow for this computer right now. In automatic mode Light V19 takes over while the sound goes on. */
    async lighter() {
      if (this.asked !== "auto" || this.model !== "best" || this.changing || !this.ctx) { this.stats.slow = true; return; }
      this.changing = true;
      try {
        const [w, ready] = this.load("light");
        await ready;
        const old = this.worker;
        if (!this.ctx) { w.terminate(); return; }
        this.worker = w; this.ready = ready; this.asked = "";       // the next start may try V19 again
        w.postMessage({ type: "set", set: this.settings });
        w.postMessage({ type: "watch", on: this.watching });
        this.connect();
        old.terminate();
      } catch (e) { this.stats.slow = true; } finally { this.changing = false; }
    }

    /** A direct line between the sound thread and the model. */
    connect() {
      const line = new MessageChannel();
      this.worker.postMessage({ type: "live" }, [line.port1]);
      this.node.port.postMessage({ type: "engine" }, [line.port2]);
    }

    discard() { if (this.worker) this.worker.terminate(); this.worker = null; this.asked = ""; }

    async start(stream, settings = {}) {
      await this.stop();
      this.stream = stream;
      try {
        await this.prepare(settings.model || "auto");
        this.set(settings);
        const ctx = this.ctx = new AudioContext({ sampleRate: 44100, latencyHint: "interactive" });
        await ctx.audioWorklet.addModule(this.base + "untune-worklet.js");
        let reserveMs = 8;
        try { reserveMs = +localStorage.getItem(KEY) || 8; } catch (e) { /* no storage */ }
        this.node = new AudioWorkletNode(ctx, "untune-io", { numberOfInputs: 1, numberOfOutputs: 1, outputChannelCount: [2],
          channelCount: 2, channelCountMode: "explicit", channelInterpretation: "speakers", processorOptions: { hop: 512, reserveMs } });
        this.connect();
        this.node.port.onmessage = ({ data: d }) => { Object.assign(this.stats, { gaps: d.gaps, reserveMs: d.reserveMs, queuedMs: d.queuedMs }); };
        this.node.onprocessorerror = () => this.end(new Error("the sound thread stopped"));
        this.source = ctx.createMediaStreamSource(stream);
        this.source.connect(this.node).connect(ctx.destination);
        this.stats = { threads: threads(), gaps: 0 };
        this.worker.postMessage({ type: "watch", on: this.watching });
        if (ctx.state === "suspended") await ctx.resume();
        for (const t of stream.getAudioTracks()) t.addEventListener("ended", () => { if (this.stream === stream) this.end(null); });
      } catch (e) { await this.stop(); throw e; }
    }

    tell() {
      const c = this.ctx;
      if (!c) return;
      const s = this.stats;
      s.delayMs = 23.2 + 3 + (s.ms || 0) + (s.queuedMs || 0) + 1000 * ((c.baseLatency || 0) + (c.outputLatency || 0));
      s.model = this.model;
      this.onStats(s);
    }

    set(settings) { Object.assign(this.settings, settings); if (this.worker) this.worker.postMessage({ type: "set", set: settings }); }
    watch(on) { this.watching = on; if (this.worker) this.worker.postMessage({ type: "watch", on }); }
    get on() { return !!this.ctx; }

    /** The sound ended by itself: the tab closed, the person stopped sharing, or an error. */
    async end(error) { if (!this.ctx) return; await this.stop(); this.onEnd(error); }

    async stop() {
      const { ctx, stream, node, source } = this;
      this.ctx = this.stream = this.node = this.source = null;
      if (this.stats.reserveMs) { try { localStorage.setItem(KEY, String(Math.round(this.stats.reserveMs * 2) / 2)); } catch (e) { /* no storage */ } }
      if (node) { node.port.postMessage({ type: "stop" }); node.disconnect(); }
      if (source) source.disconnect();
      if (stream) stream.getTracks().forEach((t) => t.stop());
      if (ctx) await ctx.close().catch(() => {});
    }
  }

  root.UnTune = Object.assign(root.UnTune || {}, { Live, threads });
})(typeof globalThis !== "undefined" ? globalThis : self);
