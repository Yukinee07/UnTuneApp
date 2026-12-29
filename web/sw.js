/* UnTune service worker: keeps every app file (page, engine, WebAssembly runtime, model) in the
 * Cache Storage so the app opens and works with no network, and receives files shared to UnTune
 * from other apps (manifest share_target, POST ./share-target). Bump VERSION after changing files. */
const VERSION = "untune-2.2.0";
const SHARED = "untune-shared";
const FILES = [
  "./", "index.html", "theme.css", "grain.png", "fonts/flex.woff2", "app.css", "app.js", "live.js", "file.js", "file-worker.js", "manifest.webmanifest",
  "untune-runtime.js", "untune-motion.js", "untune-live.js", "untune-worker.js", "untune-worklet.js", "untune-bars.js", "untune-controls.js",
  "lib/ort.wasm.min.js", "lib/ort-wasm-simd-threaded.mjs", "lib/ort-wasm-simd-threaded.wasm",
  "model/untune_v19_core_int8.onnx", "model/untune_v19_core_int8.json",
  "model/untune_light_v19_int8.onnx", "model/untune_light_v19_int8.json",
  "icons/icon48.png?v=2", "icons/icon128.png?v=2", "icons/icon192.png?v=2", "icons/icon512.png?v=2", "icons/maskable512.png?v=2",
];

self.addEventListener("install", (e) => {
  e.waitUntil(caches.open(VERSION).then((c) => c.addAll(FILES.map((f) => new Request(f, { cache: "reload" }))))
    .then(() => self.skipWaiting()));
});

self.addEventListener("activate", (e) => {
  e.waitUntil(caches.keys()
    .then((keys) => Promise.all(keys.filter((k) => k !== VERSION && k !== SHARED).map((k) => caches.delete(k))))
    .then(() => self.clients.claim()));
});

async function receiveShare(request) {
  // Keep the shared file in a cache entry; the page picks it up from there after the redirect.
  try {
    const form = await request.formData();
    const file = form.getAll("media").find((f) => f && typeof f !== "string");
    if (file) {
      const c = await caches.open(SHARED);
      await c.put("shared-file", new Response(file, { headers: {
        "content-type": file.type || "application/octet-stream",
        "x-file-name": encodeURIComponent(file.name || "shared"),
      } }));
      return Response.redirect("./?shared=1", 303);
    }
  } catch (err) { /* fall through */ }
  return Response.redirect("./", 303);
}

self.addEventListener("fetch", (e) => {
  const req = e.request;
  const url = new URL(req.url);
  if (url.origin !== self.location.origin) return;
  if (req.method === "POST" && url.pathname.endsWith("/share-target")) { e.respondWith(receiveShare(req)); return; }
  if (req.method !== "GET") return;
  const big = /\/(lib|model)\//.test(url.pathname);
  e.respondWith((async () => {
    const cache = await caches.open(VERSION);
    const opts = { ignoreSearch: req.mode === "navigate" };
    if (big) {                                       // runtime and model: cache first (large, fixed per VERSION)
      const hit = await cache.match(req, opts);
      if (hit) return hit;
      return fetch(req);
    }
    try {                                            // page, scripts, styles: network first, cache when offline
      const res = await Promise.race([fetch(req), new Promise((_, no) => setTimeout(() => no(new Error("slow")), 4000))]);
      if (res.ok && !url.search) cache.put(req, res.clone());
      return res;
    } catch (err) {
      const hit = await cache.match(req, opts) || (req.mode === "navigate" && await cache.match("./"));
      if (hit) return hit;
      throw err;
    }
  })());
});
