/* Cleans a whole file off the page thread.
 * in:  { type: "load", model }    { type: "run", model, left, right, strength, gaps }   (44.1 kHz, strength and gaps 0 to 1)
 * out: { type: "stage" } { type: "progress", p } { type: "done", left, right, compute } { type: "error", code, error } */
importScripts("lib/ort.wasm.min.js", "untune-runtime.js");
ort.env.wasm.wasmPaths = new URL("lib/", self.location.href).href;
ort.env.wasm.numThreads = self.crossOriginIsolated ? Math.max(1, Math.min(4, Math.floor((navigator.hardwareConcurrency || 2) / 2))) : 1;
ort.env.wasm.proxy = false;

const NAMES = { best: "untune_v19_core_int8", light: "untune_light_v19_int8" }, loaded = {};
function get(model) {
  const name = NAMES[model] || NAMES.best;
  if (!loaded[name]) {
    loaded[name] = (async () => {
      const file = async (ext) => { const r = await fetch("model/" + name + ext); if (!r.ok) throw new Error("HTTP " + r.status); return r; };
      const meta = await (await file(".json")).json();
      return UnTune.Separator.create(ort, await (await file(".onnx")).arrayBuffer(), meta);
    })();
    loaded[name].catch(() => { delete loaded[name]; });          // a failed download can be tried again
  }
  return loaded[name];
}
const problem = (code, e) => self.postMessage({ type: "error", code: e instanceof RangeError || /memory|alloc/i.test(String(e && e.message)) ? "memory" : code, error: String((e && e.message) || e) });

self.onmessage = async ({ data: d }) => {
  if (d.type === "load") return void get(d.model).catch(() => {});
  let sep;
  try { sep = await get(d.model); } catch (e) { return problem("model", e); }
  try {
    self.postMessage({ type: "stage" });
    sep.strength = d.strength; sep.gaps = d.gaps;
    const t = performance.now(), y = await sep.processAll([d.left, d.right], (p) => self.postMessage({ type: "progress", p }));
    self.postMessage({ type: "done", left: y[0], right: y[1], compute: (performance.now() - t) / 1000 }, [y[0].buffer, y[1].buffer]);
  } catch (e) { problem("run", e); }
};
