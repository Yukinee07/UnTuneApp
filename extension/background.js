// UnTune: service worker. Starts and stops the capture of one tab. The sound work happens in the hidden page
// (offscreen.html), because a service worker cannot play sound.
//
// State, kept in chrome.storage.session because the browser puts this worker to sleep:
//   phase   "off" | "starting" | "on" | "error"
//   tabId, title    the captured tab
//   error, notice   what went wrong, or why UnTune stopped by itself

const DEFAULT = { phase: "off", tabId: null, title: "", error: null, notice: null };
let state = { ...DEFAULT };
let pending = null;             // the start in progress: a second click joins it instead of starting twice
const ready = chrome.storage.session.get("state").then(async ({ state: saved }) => {
  if (saved) state = { ...DEFAULT, ...saved };
  if (state.phase !== "on" && state.phase !== "starting") return;
  // The worker was asleep. Is the sound still running?
  const r = (await hasOffscreen()) && await chrome.runtime.sendMessage({ target: "offscreen", type: "alive" }).catch(() => null);
  await setState(r && r.on ? { phase: "on" } : { ...DEFAULT });
}).catch(() => {});

function setState(patch) { state = { ...state, ...patch }; return chrome.storage.session.set({ state }).catch(() => {}); }

// Pages the browser never lets an extension capture.
const RESTRICTED = /^(chrome|edge|about|chrome-extension|extension|devtools|view-source|chrome-untrusted|chrome-search|brave|opera|vivaldi):/i;
const STORES = /^https:\/\/(chromewebstore\.google\.com|chrome\.google\.com\/webstore|microsoftedge\.microsoft\.com\/addons)/i;
const isRestricted = (url) => !!url && (RESTRICTED.test(url) || STORES.test(url));

const MSG = {
  restricted: "Browser pages (chrome://, edge://, settings, new tab) and the extension store do not allow this. Open a normal website and click the UnTune icon there.",
  notInvoked: "The browser only lets UnTune capture the tab where you opened it. Click the UnTune icon on this tab again, then press Start.",
  busy: "This tab's sound is already being captured by something else, such as another extension or a screen share. Stop that first, then try again.",
  gone: "That tab is no longer open. Go to the tab with the video and try again.",
  denied: "The browser did not allow capturing this tab's sound. Reload the tab and try again.",
  model: "The voice model could not load. Open the extensions page, reload UnTune, and try again.",
};

const fail = (text) => Object.assign(new Error(text), { friendly: true });

function explain(raw, url) {
  const m = String(raw || "");
  if (/not been invoked|activeTab|cannot be captured|extensions gallery|cannot access/i.test(m))
    return url && !isRestricted(url) ? MSG.notInvoked : MSG.restricted;
  if (/active stream/i.test(m)) return MSG.busy;
  if (/no tab with id|invalid tab/i.test(m)) return MSG.gone;
  if (/NotAllowed|Permission|AbortError|Error starting tab capture/i.test(m)) return MSG.denied;
  if (/onnx|wasm|model|fetch|worker/i.test(m)) return MSG.model;
  return "UnTune hit an error (" + m.replace(/\.$/, "") + "). Reload the tab and try again.";
}

async function hasOffscreen() {
  const ctx = await chrome.runtime.getContexts({ contextTypes: ["OFFSCREEN_DOCUMENT"] });
  return ctx.length > 0;
}

async function ensureOffscreen() {
  if (await hasOffscreen()) return;
  await chrome.offscreen.createDocument({
    url: "offscreen.html",
    reasons: ["USER_MEDIA"],
    justification: "Runs the UnTune model on the captured tab audio and plays the voice.",
  });
}

async function setBadge(tabId, on) {
  if (tabId == null) return;
  try {
    await chrome.action.setBadgeText({ tabId, text: on ? "ON" : "" });
    if (on) await chrome.action.setBadgeBackgroundColor({ tabId, color: "#17b47e" });
  } catch (e) { /* the tab is gone */ }
}

async function settings() {
  const { settings: s, mix } = await chrome.storage.local.get(["settings", "mix"]).catch(() => ({}));
  return s || (mix != null ? { removal: Math.round(+mix) } : {});      // "mix" was saved by version 1
}

async function startNow({ tabId, title, url }) {
  if (state.tabId != null && (state.phase === "on" || state.phase === "error")) await stopNow();
  await setState({ phase: "starting", tabId, title: title || "", error: null, notice: null });
  if (isRestricted(url)) throw fail(MSG.restricted);
  let streamId;
  try { streamId = await chrome.tabCapture.getMediaStreamId({ targetTabId: tabId }); }
  catch (e) { throw fail(explain(e && e.message, url)); }
  await ensureOffscreen();
  const saved = await settings();
  const res = await chrome.runtime.sendMessage({ target: "offscreen", type: "start", streamId, settings: { model: "auto", removal: 100, strength: 0, gaps: 70, volume: 0, clarity: 0, lowcut: 0, ...saved } });
  if (!res || !res.ok) throw fail(explain(res && res.error, url));
  await setState({ phase: "on" });
  await setBadge(tabId, true);
}

function start(tab) {
  if (pending) return pending;
  pending = startNow(tab).catch(async (e) => {
    const error = e.friendly ? e.message : explain(e && e.message, tab.url);
    await chrome.runtime.sendMessage({ target: "offscreen", type: "stop" }).catch(() => {});
    await setBadge(tab.tabId, false);
    await setState({ phase: "error", error });
    throw new Error(error);
  }).finally(() => { pending = null; });
  return pending;
}

async function stopNow(notice = null) {
  const tabId = state.tabId;
  await chrome.runtime.sendMessage({ target: "offscreen", type: "stop" }).catch(() => {});
  await setBadge(tabId, false);
  await setState({ ...DEFAULT, notice });
}

chrome.runtime.onMessage.addListener((m, sender, reply) => {
  if (m.target !== "background") return;
  (async () => {
    await ready;
    try {
      if (m.type === "start") await start(m);
      else if (m.type === "stop") { if (pending) await pending.catch(() => {}); await stopNow(); }
      else if (m.type === "dismiss") await setState({ notice: null });
      else if (m.type === "ended" && state.phase === "on") await stopNow("UnTune stopped because the tab was closed or its sound ended.");
      else if (m.type === "error" && state.phase === "on") { await setBadge(state.tabId, false); await setState({ phase: "error", error: explain(m.error) }); }
      reply({ ok: true, state });
    } catch (e) { reply({ ok: false, error: String((e && e.message) || e), state }); }
  })();
  return true;
});

chrome.commands.onCommand.addListener(async (name, tab) => {
  if (name !== "toggle") return;
  await ready;
  if (!tab) [tab] = await chrome.tabs.query({ active: true, currentWindow: true });
  if (!tab) return;
  if (state.phase === "on" && state.tabId === tab.id) await stopNow();
  else await start({ tabId: tab.id, title: tab.title, url: tab.url }).catch(() => {});
});

chrome.tabs.onRemoved.addListener(async (tabId) => {
  await ready;
  if (state.tabId === tabId && state.phase !== "off") await stopNow("UnTune stopped because the tab was closed.");
});

// Moving to another page in the same tab clears the badge of the tab: put it back.
chrome.tabs.onUpdated.addListener(async (tabId, info) => {
  if (info.status !== "complete") return;
  await ready;
  if (state.tabId === tabId && state.phase === "on") await setBadge(tabId, true);
});

chrome.runtime.onInstalled.addListener(({ reason }) => {
  if (reason === "install") chrome.tabs.create({ url: chrome.runtime.getURL("welcome.html") });
});
