// The hidden page that captures the tab and plays the voice. Capturing a tab silences its own sound, so only
// UnTune is heard. The model runs in a worker (untune-worker.js).
const say = (m) => chrome.runtime.sendMessage(Object.assign({ target: "background" }, m)).catch(() => {});
const views = new Set();                                  // open popups, connected directly for the live picture

const live = new UnTune.Live({
  onStats: (stats) => { for (const v of views) v.postMessage({ type: "stats", stats }); },
  onBands: (d) => { const m = { type: "bands", in: Array.from(d.in), voice: Array.from(d.voice) }; for (const v of views) v.postMessage(m); },
  onEnd: (error) => say(error ? { type: "error", error: String(error.message || error) } : { type: "ended" }),
});

chrome.runtime.onConnect.addListener((port) => {
  if (port.name !== "view") return;
  views.add(port);
  live.watch(true);
  port.onMessage.addListener((m) => { if (m.type === "set") live.set(m.set); });
  port.onDisconnect.addListener(() => {
    views.delete(port);
    live.set({ original: false });                        // the popup closed while "original" was held
    if (!views.size) live.watch(false);
  });
});

async function start({ streamId, settings }) {
  await live.stop();
  const stream = await navigator.mediaDevices.getUserMedia({
    audio: { mandatory: { chromeMediaSource: "tab", chromeMediaSourceId: streamId } }, video: false,
  });
  await live.start(stream, Object.assign({}, settings, { original: false }));
}

chrome.runtime.onMessage.addListener((m, sender, reply) => {
  if (m.target !== "offscreen") return;
  (async () => {
    try {
      if (m.type === "start") await start(m);
      else if (m.type === "stop") await live.stop();
      else if (m.type === "set") live.set(m.settings);
      else if (m.type === "alive") { reply({ ok: true, on: live.on }); return; }
      reply({ ok: true });
    } catch (e) { reply({ ok: false, error: String((e && e.message) || e) }); }
  })();
  return true;
});
