/* The sound controls, the same in the extension, the web app and the Android app: three presets and six sliders.
 *   const c = new UnTune.Controls({ presets, hint, sliders, settings, onChange(settings) });      needs untune-motion.js
 */
(function (root) {
  "use strict";
  const PRESETS = {
    natural: { name: "Natural", strength: 0, gaps: 0, about: "The model's own result, with nothing added." },
    balanced: { name: "Balanced", strength: 0, gaps: 70, about: "Cleaner pauses, same voice. Best for most videos." },
    strong: { name: "Strong", strength: 60, gaps: 90, about: "Least music. The voice can sound a little thinner." },
  };
  const DEFAULTS = { removal: 100, gaps: 70, strength: 0, volume: 0, clarity: 0, lowcut: 0 };
  const percent = (v) => (v ? v + "%" : "Off");
  const SLIDERS = [
    ["removal", "Music removal", 0, 100, 5, (v) => v + "%", "100% is the voice alone. Lower it to let some of the music back in."],
    ["gaps", "Cleaner pauses", 0, 100, 5, percent, "Turns the last bit of music down while nobody speaks."],
    ["strength", "Extra removal", 0, 100, 5, percent, "Takes out more, but the voice gets thinner."],
    ["volume", "Voice volume", -12, 12, 1, (v) => (v > 0 ? "+" : "") + v + " dB", ""],
    ["clarity", "Voice clarity", 0, 8, 1, (v) => (v ? "+" + v + " dB" : "Off"), "Lifts the part of the voice that makes words easy to follow."],
    ["lowcut", "Bass cut", 0, 200, 10, (v) => (v < 30 ? "Off" : "below " + v + " Hz"), "Removes low rumble and leftover bass."],
  ];

  /** Only known names and numbers in range, whatever was stored. */
  function clean(s) {
    const out = Object.assign({}, DEFAULTS);
    for (const [key, , min, max] of SLIDERS) { const v = Number(s && s[key]); if (s && s[key] != null && Number.isFinite(v)) out[key] = Math.max(min, Math.min(max, Math.round(v))); }
    return out;
  }

  class Controls {
    constructor({ presets, hint, sliders, settings, onChange }) {
      this.settings = clean(settings); this.onChange = onChange; this.hint = hint; this.rows = {};
      this.buttons = Object.entries(PRESETS).map(([id, p]) => {
        const b = document.createElement("button");
        b.type = "button"; b.textContent = p.name; b.dataset.id = id;
        b.onclick = () => this.change({ strength: p.strength, gaps: p.gaps });
        presets.append(b);
        return b;
      });
      for (const [key, name, min, max, step, say, about] of sliders ? SLIDERS : []) {
        const label = document.createElement("label"), head = document.createElement("span"), out = document.createElement("output"), input = document.createElement("input");
        label.className = "slide"; head.append(name, out);
        Object.assign(input, { type: "range", min, max, step, ariaLabel: name });      // the label belongs to the <output>, so the slider needs its own name
        input.oninput = () => { cancelAnimationFrame(input.trip); input.step = step; this.change({ [key]: +input.value }, true); };
        label.append(head, input);
        if (about) { const p = document.createElement("p"); p.className = "small"; p.textContent = about; label.append(p); }
        sliders.append(label);
        this.rows[key] = { input, out, say, min, max };
      }
      UnTune.motion.glide(presets);
      this.show();
    }

    change(part, byHand) { const was = Object.assign({}, this.settings); Object.assign(this.settings, part); this.show(byHand ? null : was); this.onChange(this.settings, part); }
    reset() { this.change(Object.assign({}, DEFAULTS)); }

    /** was: the settings before a preset was pressed, the sliders then travel to the new ones. */
    show(was) {
      const s = this.settings;
      let about = "Your own sound.";
      for (const b of this.buttons) {
        const p = PRESETS[b.dataset.id], on = p.strength === s.strength && p.gaps === s.gaps;
        b.setAttribute("aria-pressed", String(on));
        if (on) about = p.about;
      }
      if (this.hint) UnTune.motion.say(this.hint, about);
      for (const [key, r] of Object.entries(this.rows)) {
        r.out.textContent = r.input.ariaValueText = r.say(s[key]);
        const paint = (v) => { r.input.value = v; r.input.style.setProperty("--fill", (100 * (v - r.min)) / (r.max - r.min) + "%"); };
        if (was) UnTune.motion.travel(r.input, was[key], s[key], paint); else paint(s[key]);
      }
    }
  }

  root.UnTune = Object.assign(root.UnTune || {}, { Controls, PRESETS, DEFAULTS, cleanSettings: clean });
})(typeof globalThis !== "undefined" ? globalThis : self);
