// Theme for the extension pages (popup and welcome): light or dark, switched with the sun / moon button
// in the popup header. Until that button is first pressed nothing is saved and the pages follow the
// browser. After a press the choice ("light" or "dark") is saved in chrome.storage.local under "theme".
// This file is loaded in the <head>, so it runs before the page is painted: it applies a copy of the
// choice kept in localStorage (chrome.storage answers only after the first paint, which would flash the
// wrong theme), then checks the saved value and follows changes made while the page is open.
// A choice sets data-theme on <html>; no choice removes it and the CSS follows the browser.
(function () {
  "use strict";
  const KEY = "theme";
  const clean = (t) => (t === "light" || t === "dark" ? t : "system");     // "system": no choice yet
  const browserDark = window.matchMedia("(prefers-color-scheme: dark)");
  const changed = () => document.dispatchEvent(new CustomEvent("untune-theme", { detail: current }));
  let current = "system";
  const shown = () => (current === "system" ? (browserDark.matches ? "dark" : "light") : current);

  function apply(t) {
    t = clean(t);
    const differs = t !== current;
    current = t;
    const root = document.documentElement;
    if (t === "system") root.removeAttribute("data-theme"); else root.setAttribute("data-theme", t);
    root.setAttribute("data-shown", shown());                             // which icon the button shows
    try { localStorage.setItem(KEY, t); } catch (e) { /* no localStorage: the first paint follows the browser */ }
    if (differs) changed();
  }

  try { apply(localStorage.getItem(KEY)); } catch (e) { /* see above */ }

  const store = typeof chrome !== "undefined" && chrome.storage && chrome.storage.local;
  if (store) {
    store.get(KEY).then((s) => apply(s && s[KEY])).catch(() => {});
    chrome.storage.onChanged.addListener((changes, area) => {
      if (area === "local" && changes[KEY]) apply(changes[KEY].newValue);
    });
  }
  browserDark.addEventListener("change", () => { document.documentElement.setAttribute("data-shown", shown()); if (current === "system") changed(); });

  const set = (t) => { apply(t); if (store && current !== "system") store.set({ [KEY]: current }); };
  window.UnTuneTheme = {
    get: () => current,                                   // "system" | "light" | "dark" (the saved choice)
    shown,                                                // "light" | "dark" (what the page looks like now)
    set,
    toggle: () => set(shown() === "dark" ? "light" : "dark"),
  };
})();
