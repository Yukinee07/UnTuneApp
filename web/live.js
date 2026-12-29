/* UnTune page: Live. In a browser the sound comes from another tab or the microphone (untune-live.js); in the Android
 * app from every other app (LiveService.java, watched by asking for its status). */
(function () {
  "use strict";
  const { $, isApp, store } = App;
  const bars = new UnTune.Bars($("bars"), { hello: true }), words = UnTune.motion.say;
  let original = false, busy = "", stats = null, on = false, quiet = 0;

  function say(title, detail) {
    words($("title"), title); words($("detail"), detail);
  }
  function note(title, text, steps) {
    $("noteTitle").textContent = title || ""; $("noteText").textContent = text || ""; $("note").hidden = !title;
    $("noteSteps").replaceChildren(...(steps || []).map((s) => { const li = document.createElement("li"); li.textContent = s; return li; }));
    $("noteSteps").hidden = !steps;
  }
  function buttons(label, running) {
    words($("go").firstElementChild, label); $("go").classList.toggle("quiet", running); $("go").disabled = !!busy; $("compare").hidden = !running;
  }
  let hold = () => {};
  const press = (v) => { if (original !== v) { original = v; bars.hold(v); UnTune.motion.whole(v); hold(v); } };
  $("compare").onpointerdown = (e) => { try { e.target.setPointerCapture(e.pointerId); } catch (x) { /* gone already */ } press(true); };
  $("compare").onpointerup = $("compare").onpointercancel = $("compare").onblur = () => press(false);
  $("compare").onkeydown = (e) => { if (e.key === " " || e.key === "Enter") { e.preventDefault(); press(true); } };
  $("compare").onkeyup = () => press(false);
  $("compare").oncontextmenu = (e) => e.preventDefault();

  if (isApp) return phone();

  // ================================================================== browser
  const canShare = !!(navigator.mediaDevices && navigator.mediaDevices.getDisplayMedia) && !/Android|iPhone|iPad|Mobile/i.test(navigator.userAgent);
  let source = canShare && store.get("untune.source") !== "mic" ? "tab" : "mic";
  const live = new UnTune.Live({
    onStats: (s) => { stats = s; quiet = s.silent ? quiet || Date.now() : 0; show(); },
    onBands: (d) => bars.show(d.in, d.voice),
    onEnd: (error) => { on = false; stats = null; bars.rest(); show(); if (error) note("The sound stopped", String(error.message || error)); },
  });
  $("source").hidden = !canShare; $("phoneTip").hidden = canShare;
  App.choose($("source"), source, async (id) => { if (id === source) return; source = id; store.set("untune.source", id); note(""); if (on) await stop(); show(); });

  function show() {
    const tab = source === "tab";
    bars.wait(on && !busy && !!(stats && stats.silent));
    if (busy) { say("Getting ready", busy); return buttons("Starting", false); }
    if (on) {
      if (original) say("This is the original", "Let go to hear the voice alone.");
      else if (stats && !stats.silent) say("Removing the music", tab ? "Go back to the tab with the video. Its sound now comes from UnTune." : "You hear the voice from the microphone.");
      else if (tab && quiet && Date.now() - quiet > 8000) say("No sound from that tab yet", "Play the video there. If it is already playing, press Stop and pick the tab it plays in.");
      else say("Ready when you are", tab ? "Play the video in the other tab." : "Speak or play something near the microphone.");
      $("facts").textContent = stats && stats.delayMs ? `Delay ${Math.round(stats.delayMs)} ms, ${stats.gaps ? stats.gaps + (stats.gaps === 1 ? " gap" : " gaps") : "no gaps"}, ${stats.model === "light" ? "Light V19" : "V19"}` : "";
      if (stats && stats.slow) note("This computer is too busy for V19", "The sound can break up. Choose Light V19 under Fine tune.");
      return buttons("Stop", true);
    }
    $("facts").textContent = "";
    say("Keep the voice, lose the music", tab ? "Press Start and pick the tab with the video, not a window. Keep the tab audio switch on." : "Cleans what the microphone hears. Use headphones, or the speaker is heard again.");
    buttons("Start", false);
  }

  async function sound() {
    if (source === "mic") return navigator.mediaDevices.getUserMedia({ audio: { echoCancellation: false, noiseSuppression: false, autoGainControl: false, channelCount: { ideal: 2 } } });
    const s = await navigator.mediaDevices.getDisplayMedia({
      video: { displaySurface: "browser", frameRate: 1, width: 16, height: 16 }, preferCurrentTab: false, selfBrowserSurface: "exclude", systemAudio: "exclude", windowAudio: "exclude", surfaceSwitching: "include", monitorTypeSurfaces: "exclude",
      audio: { suppressLocalAudioPlayback: true, echoCancellation: false, noiseSuppression: false, autoGainControl: false },
    });
    // Only a tab can be cleaned. With a window Chrome offers the sound of the whole computer and mutes the speakers for it, UnTune's own voice too.
    const [picture] = s.getVideoTracks(), kind = picture && picture.getSettings().displaySurface;
    if (kind && kind !== "browser") { s.getTracks().forEach((t) => t.stop()); throw Object.assign(new Error("not a tab"), { name: "NotTab" }); }
    if (!s.getAudioTracks().length) { s.getTracks().forEach((t) => t.stop()); throw Object.assign(new Error("no sound"), { name: "NoSound" }); }
    return s;
  }

  async function start() {
    note("");
    if (!isSecureContext || !navigator.mediaDevices) return note("This page needs https", "Browsers allow sound capture only on secure pages.");
    busy = source === "tab" ? "Pick the tab with the video in the browser's window." : "Allow the microphone if the browser asks.";
    show();
    const wanted = App.settings, loading = live.prepare(wanted.model);       // the model loads while the person picks a tab
    loading.catch(() => {});
    let stream = null;
    try {
      stream = await sound();
      busy = "Loading the model. The first time takes a few seconds."; show();
      await loading;
      live.watch(true);
      await live.start(stream, Object.assign(wanted, { original: false }));
      on = true; quiet = 0;
      // The picture is not needed. Chrome keeps the sound when the picture is stopped.
      stream.getVideoTracks().forEach((t) => t.stop());
    } catch (e) {
      if (stream) stream.getTracks().forEach((t) => t.stop());
      problem(e);
    }
    busy = ""; show();
  }

  function problem(e) {
    const n = (e && e.name) || "", m = String((e && e.message) || e);
    if (n === "NotTab") note("That was a window, not a tab", "A browser cannot take the music out of a whole window. For other programs, use UnTune for Windows.", ["Press Start again.", "At the top of the browser's list choose the tabs, not Window.", "Pick the tab with the video and press Share."]);
    else if (n === "NoSound") note("That tab was shared without its sound", "Press Start again, pick the tab with the video and leave the tab audio switch on.");
    else if (n === "NotAllowedError" && source === "tab") note(/system|policy/i.test(m) ? "The browser did not allow it" : "No tab was chosen", "Press Start and pick the tab with the video. UnTune uses only its sound.");
    else if (n === "NotAllowedError") note("The microphone is blocked", "To allow it:", ["Click the icon to the left of the address.", "Set Microphone to Allow.", "Press Start again."]);
    else if (n === "NotFoundError") note("No microphone was found", "Connect a microphone or a headset, then press Start again.");
    else if (n === "NotReadableError" || n === "AbortError") note("The sound is busy", "Another program is using it, for example a call. Close it, then press Start again.");
    else if (/model|fetch|worker|wasm/i.test(m)) note("The model could not be loaded", navigator.onLine ? "Reload the page and try again." : "UnTune needs the internet once, for about 13 MB. After that it works offline.");
    else note("Live could not start", m);
  }
  async function stop() { on = false; stats = null; original = false; await live.stop(); live.watch(false); bars.rest(); show(); }

  hold = (v) => { live.set({ original: v }); show(); };
  $("go").onclick = () => (on ? stop() : start());
  App.onSettings((all, part) => {
    if (on && "model" in part) { const s = live.stream; restart(s); } else if (on) live.set(all);
  });
  /** Another model: the sound source stays, so the browser does not ask again. */
  async function restart(stream) {
    if (busy) return;
    busy = "Changing the model."; show();
    const copy = stream.clone();
    try { await live.start(copy, Object.assign(App.settings, { original: false })); } catch (e) { on = false; bars.rest(); problem(e); }
    busy = ""; show();
  }
  document.addEventListener("untune-tab", (e) => { if (e.detail === "file" && on) stop(); });
  addEventListener("pagehide", () => { if (on) live.stop(); });
  // The microphone never stays open in the background. A tab keeps being cleaned: the person is watching it.
  document.addEventListener("visibilitychange", () => { live.watch(on && !document.hidden); if (document.hidden && on && source === "mic") { stop(); note("The microphone was turned off", "UnTune closes it when you leave the page."); } });
  show();

  // ================================================================== the Android app
  function phone() {
    const P = App.native;
    let s = { state: "off" }, info = {}, timer = 0, loudHeld = 0, explained = store.get("untune.explained") === "3", told = false;
    const running = () => !["off", "ready", "error"].includes(s.state);
    const wanted = () => { const a = App.settings; return { model: a.model, removal: a.removal / 100, strength: a.strength / 100, gaps: a.gaps / 100, volumeDb: a.volume, clarityDb: a.clarity, lowCut: a.lowcut, bufferMs: a.buffer, autoOffMin: a.autooff, original }; };

    function show() {
      const r = running() && !busy;
      bars.wait(r && s.state === "waiting");
      if (busy) say("Getting ready", busy);
      else if (r && original) say("This is the original", "Let go to hear the voice alone.");
      else if (s.state === "starting") say("Getting ready", "Checking how fast this phone is. This takes a few seconds.");
      else if (s.dnd && r) say("Do Not Disturb is on", "It silences UnTune. Turn it off, or allow alarms in it.");
      else if (s.state === "on") say("Removing the music", `You hear the voice only${s.route ? ", on " + ({ Bluetooth: "Bluetooth", Headphones: "the headphones" }[s.route] || "the phone speaker") : ""}.`);
      else if (s.state === "waiting") say("Ready when you are", "Play a video in any app.");
      else if (s.state === "blocked") say("This app keeps its sound to itself", "Spotify, Netflix and a few others do not allow it. Try another app, or clean the video as a file.");
      else if (s.state === "ready") say("Keep the voice, lose the music", "Press Start. Android will not ask again.");
      else say("Keep the voice, lose the music", "Press Start, then play a video in YouTube, Instagram or any other app.");
      buttons(busy ? "Starting" : r ? "Stop" : told ? "Continue" : "Start", r && s.state !== "starting");
      if (r) $("go").classList.add("quiet");
      $("loud").hidden = !r || s.state === "starting";
      if (r && Date.now() - loudHeld > 900) loud(Math.round(100 * (s.volume || 0)));
      $("off").hidden = s.state !== "ready" || !!busy;
      $("facts").textContent = r && s.blocks ? `Delay ${Math.round(s.delayMs)} ms, ${s.gaps ? s.gaps + (s.gaps === 1 ? " gap" : " gaps") : "no gaps"}, ${s.model === "light" ? "Light V19" : "V19"}` : s.state === "ready" ? "UnTune waits in the background and captures nothing, so Android does not have to ask again." : "";
      if (r && s.blocks) tech();
      if (r && s.bandsIn && s.state === "on") bars.show(s.bandsIn, s.bandsVoice); else if (!r || s.state !== "on") bars.rest();
    }
    function tech() {
      const rows = [["Model", (s.model === "light" ? "Light V19" : "V19") + `, ${s.threads} thread${s.threads === 1 ? "" : "s"}` + (s.switched ? ", changed because the phone was busy" : "")],
        ["Time per block, limit 11.6 ms", `${s.msAvg.toFixed(1)} ms, slowest ${s.msMax.toFixed(1)}`], ["Gaps, skipped", `${s.gaps}, ${s.dropped}`], ["Reserve against gaps", `${Math.round(s.reserveMs)} ms`], ["Level in, out", `${s.inDb.toFixed(0)}, ${s.outDb.toFixed(0)} dB`],
        ["Asleep", s.asleep ? "Yes, nothing is playing" : "No"], ["Phone", `${info.phone}, Android API ${info.sdk}`]];
      $("techList").replaceChildren(...rows.flatMap(([a, b]) => { const t = document.createElement("dt"), d = document.createElement("dd"); t.textContent = a; d.textContent = b; return [t, d]; }));
    }
    function loud(v) { $("loudness").value = v; $("loudness").style.setProperty("--fill", v + "%"); $("loudOut").textContent = v + "%"; }
    $("loudness").oninput = (e) => { loudHeld = Date.now(); loud(+e.target.value); P("volume", { level: e.target.value / 100 }).catch(() => {}); };

    async function poll() {
      clearTimeout(timer);
      const was = s.state;
      try { s = await P("status"); } catch (e) { return; }                    // the app is closing
      if (s.state === "error" && was !== "error") note("Live stopped", s.error);
      if (s.note && !running() && was !== s.state) note("Live turned itself off", s.note);
      show();
      if (!document.hidden) timer = setTimeout(poll, s.state === "on" ? 50 : running() ? 300 : 1000);
    }
    async function start() {
      told = false; note(""); busy = s.state === "ready" ? "One moment." : info.unlocked ? "One moment." : "Android asks for permission. UnTune takes only the sound, never the picture.";
      show();
      try { await P("start", wanted()); } catch (e) {
        const c = e && e.code;
        if (c === "DENIED") note("Android is blocking the sound", "Open Settings, Apps, UnTune, Permissions, Microphone and choose “Allow only while using the app”. Android uses this one permission for hearing other apps too. UnTune does not open the microphone.");
        else if (c === "CONSENT") note("Android needs your OK", "Press Start again, then Start in Android's own window. UnTune takes the sound only.");
        else note("Live could not start", String((e && e.message) || e));
      }
      busy = ""; await poll();
    }
    $("go").onclick = async () => {
      if (busy) return;
      if (running()) { await P("stop").catch(() => {}); original = false; setTimeout(poll, 250); return; }
      if (!explained && !info.unlocked) {
        explained = told = true; store.set("untune.explained", "3");
        note("Android will ask two things, once", "", ["Record audio: choose “While using the app”. UnTune does not open the microphone.", "Share or record the screen: press Start. Android has no separate question for sound. The picture is never taken."]);
        show(); return;
      }
      start();
    };
    $("off").onclick = () => P("off").catch(() => {}).then(() => setTimeout(poll, 250));
    hold = () => { P("set", wanted()).catch(() => {}); show(); };
    App.onSettings(() => P("set", wanted()).catch(() => {}));
    document.addEventListener("visibilitychange", () => { if (!document.hidden) poll(); });
    document.addEventListener("untune-tab", (e) => { $("tech").hidden = e.detail === "file"; });
    (async () => {
      try { info = await P("info"); } catch (e) { /* an old version of the app */ }
      if (!info.supported) { say("Clean a file", "Cleaning other apps needs Android 10 or newer."); $("go").hidden = true; App.showTab("file"); $("tab-live").hidden = true; return; }
      document.querySelectorAll(".app-only").forEach((e) => { e.hidden = e.id === "off"; });
      if (info.unlocked) $("noAsk").hidden = true;
      P("set", wanted()).catch(() => {});
      poll();
    })();
    show();
  }
})();
