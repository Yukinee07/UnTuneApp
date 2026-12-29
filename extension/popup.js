// The UnTune popup. It shows the state kept by background.js, so opening it again always shows what is really running.
const $ = (id) => document.getElementById(id);
const RESTRICTED = /^(chrome|edge|about|chrome-extension|extension|devtools|view-source|chrome-untrusted|chrome-search|brave|opera|vivaldi):|^https:\/\/(chromewebstore\.google\.com|chrome\.google\.com\/webstore|microsoftedge\.microsoft\.com\/addons)/i;
const bars = new UnTune.Bars($("bars")), words = UnTune.motion.say;
let tab = null, state = { phase: "off" }, busy = false, settled = -1e9, stats = null, port = null, model = "auto", original = false, notice = "", controls = null, lost = false;

async function send(m) {
  try { const r = await chrome.runtime.sendMessage({ target: "background", ...m }); lost = !r; if (r && r.state) state = r.state; return r; }
  catch (e) { lost = true; return { ok: false }; }
}

const here = () => tab && state.tabId === tab.id;
const running = () => state.phase === "on" && here();

function view() {
  const blocked = !tab || (tab.url && RESTRICTED.test(tab.url)), name = (tab && tab.title) || "this tab";
  if (busy || state.phase === "starting") return ["Getting ready", "Loading the model. The first time takes a few seconds.", "Starting", true];
  if (lost) return ["UnTune did not answer", "Open the extensions page, reload UnTune, then try again.", "Try again"];
  if (running()) return original ? ["This is the original", "Let go to hear the voice alone.", "Stop"]
    : stats && !stats.silent ? ["Removing the music", state.title || name, "Stop"] : ["Ready when you are", "Play the video. UnTune hears it by itself.", "Stop"];
  if (state.phase === "on") return ["On in another tab", state.title || "", "Move it to this tab", blocked];
  if (state.phase === "error" && here()) return ["That did not work", state.error, "Try again"];
  if (blocked) return ["Not on this page", "Browser pages and extension stores do not allow this. Open a normal website and click the UnTune icon there.", "Start", true];
  return ["Keep the voice, lose the music", name, "Start"];
}

function render() {
  const [title, detail, go, off] = view(), on = running() && !busy;
  words($("title"), title); words($("detail"), detail); $("detail").classList.toggle("name", detail === state.title || detail === tab?.title); words($("go").firstElementChild, go);
  bars.wait(on && !!(stats && stats.silent));
  $("go").disabled = !!off; $("go").classList.toggle("quiet", on);
  $("compare").hidden = !on;
  const note = notice || (on && stats && stats.slow ? "This computer is too busy for V19, so the sound can break up. Light V19 needs a third of the work." : "");
  $("note").textContent = note; $("note").hidden = !note;
  $("foot").textContent = on && stats && stats.delayMs ? `Delay ${Math.round(stats.delayMs)} ms, ${stats.gaps ? stats.gaps + (stats.gaps === 1 ? " gap" : " gaps") : "no gaps"}, ${stats.model === "light" ? "Light V19" : "V19"}` : "Runs in your browser. Nothing is uploaded.";
  if (on) connect(); else disconnect();
}

function connect() {
  if (port) return;
  port = chrome.runtime.connect({ name: "view" });
  port.onMessage.addListener((m) => { if (m.type === "bands") bars.show(m.in, m.voice); else { stats = m.stats; render(); } });
  port.onDisconnect.addListener(() => { void chrome.runtime.lastError; port = null; });
}
function disconnect() { if (port) port.disconnect(); port = null; stats = null; bars.rest(); }

async function refresh() {
  await send({ type: "status" });
  if (state.notice) { notice = state.notice; send({ type: "dismiss" }); }
  render();
}

async function start() {
  if (busy || !tab) return;
  busy = true; notice = ""; disconnect(); render();
  await send({ type: "start", tabId: tab.id, title: tab.title, url: tab.url });
  busy = false; settled = performance.now(); render();
}
async function stop() {
  busy = true; disconnect();
  await send({ type: "stop" });
  busy = false; render();
}
$("go").onclick = () => {
  if (performance.now() - settled < 500) return;          // the second click of a double click
  if (running()) stop(); else start();
};

function hold(on) {
  if (original === on) return;
  original = on; bars.hold(on); UnTune.motion.whole(on);
  if (port) port.postMessage({ type: "set", set: { original: on } });
  render();
}
$("compare").onpointerdown = (e) => { e.target.setPointerCapture(e.pointerId); hold(true); };
$("compare").onpointerup = $("compare").onpointercancel = $("compare").onblur = () => hold(false);
$("compare").onkeydown = (e) => { if (e.key === " " || e.key === "Enter") { e.preventDefault(); hold(true); } };
$("compare").onkeyup = () => hold(false);

const save = () => chrome.storage.local.set({ settings: { ...controls.settings, model } });
function showModel() { for (const b of $("model").children) b.setAttribute("aria-pressed", String(b.dataset.id === model)); }
$("model").onclick = (e) => {
  const id = e.target.dataset.id;
  if (!id || id === model) return;
  model = id; showModel();
  save().then(() => { if (running()) start(); });         // the other model is loaded and takes over
};
$("reset").onclick = () => controls.reset();
$("help").onclick = () => chrome.tabs.create({ url: chrome.runtime.getURL("welcome.html") });
$("theme").onclick = () => UnTune.motion.reveal($("theme"), UnTuneTheme.toggle);
UnTune.motion.glide($("model"));

(async () => {
  try { [tab] = await chrome.tabs.query({ active: true, currentWindow: true }); } catch (e) { /* none */ }
  const { settings, mix } = await chrome.storage.local.get(["settings", "mix"]).catch(() => ({}));
  model = settings && ["auto", "best", "light"].includes(settings.model) ? settings.model : "auto";
  controls = new UnTune.Controls({ presets: $("presets"), hint: $("hint"), sliders: $("sliders"), settings: settings || (mix != null ? { removal: mix } : {}),
    onChange: (all) => { save(); if (port) port.postMessage({ type: "set", set: all }); } });
  showModel();
  await refresh();
  setInterval(refresh, 1000);
})();
