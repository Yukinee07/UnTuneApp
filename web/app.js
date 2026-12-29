/* UnTune page, first part: what Live (live.js) and the file cleaner (file.js) share. The same page runs in a browser
 * and inside the Android app, where the sound of other apps comes from LiveService.java. */
(function () {
  "use strict";
  const $ = (id) => document.getElementById(id);
  const isApp = !!(window.Capacitor && Capacitor.isNativePlatform && Capacitor.isNativePlatform());
  const store = {
    get(k) { try { return localStorage.getItem(k); } catch (e) { return null; } },
    set(k, v) { try { localStorage.setItem(k, v); } catch (e) { /* private mode */ } },
    json(k) { try { return JSON.parse(store.get(k)) || {}; } catch (e) { return {}; } },
  };
  const saved = store.json("untune.settings");
  const App = window.App = {
    $, isApp, store, native: (m, o) => Capacitor.nativePromise("UnTuneLive", m, o || {}),
    more: { model: ["auto", "best", "light"].includes(saved.model) ? saved.model : "auto", autooff: saved.autooff >= 0 ? saved.autooff : 10, buffer: saved.v3 && saved.buffer >= 0 ? saved.buffer : 0 },
    listeners: [], onSettings(f) { this.listeners.push(f); },
    get settings() { return Object.assign({}, App.controls.settings, App.more); },
    /** A row of buttons of which one is chosen. */
    choose(box, value, pick) {
      const show = (v) => { for (const b of box.children) b.setAttribute("aria-pressed", String(b.dataset.id === v)); };
      box.addEventListener("click", (e) => { const id = e.target.dataset.id; if (id) { show(id); pick(id); } });
      show(value); UnTune.motion.glide(box);
      return show;
    },
  };

  const changed = (part) => { store.set("untune.settings", JSON.stringify(Object.assign(App.settings, { v3: 1 }))); for (const f of App.listeners) f(App.settings, part || {}); };
  App.controls = new UnTune.Controls({ presets: $("presets"), hint: $("hint"), sliders: $("sliders"), settings: saved, onChange: (all, part) => changed(part) });
  const showModel = App.choose($("model"), App.more.model, (id) => { App.more.model = id; changed({ model: id }); });
  for (const [key, out, say] of [["autooff", "offOut", (v) => (v ? "after " + v + " min" : "Never")], ["buffer", "delayOut", (v) => (v ? v + " ms" : "Automatic")]]) {
    const i = $(key), show = () => { $(out).textContent = i.ariaValueText = say(App.more[key]); i.style.setProperty("--fill", (100 * (App.more[key] - i.min)) / (i.max - i.min) + "%"); };
    i.value = App.more[key]; show();
    i.oninput = () => { App.more[key] = +i.value; show(); changed({ [key]: +i.value }); };
    App["show_" + key] = () => { i.value = App.more[key]; show(); };
  }
  $("reset").onclick = () => { Object.assign(App.more, { model: "auto", autooff: 10, buffer: 0 }); showModel("auto"); App.show_autooff(); App.show_buffer(); App.controls.reset(); changed({ model: "auto" }); };

  // ---- tabs
  const names = ["live", "file"];
  App.tab = "live";
  App.showTab = (name) => {
    document.querySelector(".stage").dataset.from = names.indexOf(name) < names.indexOf(App.tab) ? "left" : "right";      // the side it comes in from
    App.tab = name;
    for (const n of names) { $("tab-" + n).setAttribute("aria-selected", String(n === name)); $("tab-" + n).tabIndex = n === name ? 0 : -1; $("pane-" + n).hidden = n !== name; }
    $("modelBox").hidden = name === "file";
    document.dispatchEvent(new CustomEvent("untune-tab", { detail: name }));
  };
  UnTune.motion.glide(document.querySelector(".tabs"));
  for (const n of names) $("tab-" + n).onclick = () => App.showTab(n);
  document.querySelector(".tabs").addEventListener("keydown", (e) => {
    if (e.key !== "ArrowLeft" && e.key !== "ArrowRight") return;
    const n = App.tab === "live" ? "file" : "live";
    App.showTab(n); $("tab-" + n).focus();
  });

  // ---- light and dark
  const device = matchMedia("(prefers-color-scheme: dark)");
  const paint = () => { const dark = untuneTheme(store.get("untune.theme")); if (isApp) App.native("bars", { dark }).catch(() => {}); document.dispatchEvent(new Event("untune-theme")); };
  $("theme").onclick = () => { store.set("untune.theme", document.documentElement.dataset.shown === "dark" ? "light" : "dark"); UnTune.motion.reveal($("theme"), paint); };
  device.addEventListener("change", paint);
  if (isApp) paint();

  // ---- install and offline (browser only)
  if (isApp) { document.querySelectorAll(".web-only").forEach((e) => e.remove()); $("offline").textContent = "Works offline."; return; }
  let ask = null;
  addEventListener("beforeinstallprompt", (e) => { e.preventDefault(); ask = e; $("install").hidden = false; });
  addEventListener("appinstalled", () => { ask = null; $("install").hidden = true; });
  $("install").onclick = async () => { if (!ask) return; ask.prompt(); await ask.userChoice.catch(() => {}); ask = null; $("install").hidden = true; };
  if ("serviceWorker" in navigator && isSecureContext) {
    navigator.serviceWorker.register("sw.js").then(() => navigator.serviceWorker.ready).then(() => { $("offline").textContent = "Works offline."; }).catch(() => {});
  }
})();
