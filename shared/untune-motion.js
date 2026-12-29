/* Movement of the apps: new words, the key that slides in its groove, sliders that travel, and the change of light and dark.
 * All of it is still when the device asks for less motion. */
(function (root) {
  "use strict";
  const calm = matchMedia("(prefers-reduced-motion: reduce)"), EASE = "cubic-bezier(.2, .7, .2, 1)";

  /** New words come up from below. The text is there at once, only its look moves. */
  function say(el, text) {
    if (el.textContent === text) return;
    const first = !el.textContent.trim();
    el.textContent = text;
    if (!first && !calm.matches && el.animate) el.animate([{ opacity: 0, transform: "translateY(.45em)" }, { opacity: 1, transform: "none" }], { duration: 260, easing: EASE });
  }

  /** The chosen one of a row of buttons: its key slides there. */
  function glide(box) {
    let was = "";
    const put = () => {
      const b = box.querySelector(':scope > [aria-pressed="true"], :scope > [aria-selected="true"]'), at = b && b.offsetWidth ? b.offsetLeft + "," + b.offsetWidth : "";
      box.classList.toggle("glide", !!at);
      if (!at || at === was) { was = at; return; }
      if (was) box.classList.add("moves");                    // the first place is taken without a slide
      box.style.setProperty("--x", b.offsetLeft + "px"); box.style.setProperty("--w", b.offsetWidth + "px"); was = at;
    };
    new MutationObserver(put).observe(box, { subtree: true, childList: true, attributes: true, attributeFilter: ["aria-pressed", "aria-selected"] });
    new ResizeObserver(() => { box.classList.remove("moves"); put(); }).observe(box);
    put();
  }

  /** A slider travels to a value that was not set by hand. show(v) paints it. */
  function travel(input, from, to, show) {
    cancelAnimationFrame(input.trip);
    if (calm.matches || from === to || !input.offsetWidth) return show(to);
    const start = performance.now(), step = input.trueStep = input.trueStep || input.step; input.step = "any";
    const go = (now) => { const p = Math.min(1, Math.max(0, now - start) / 320); if (p === 1) input.step = step; show(p === 1 ? to : from + (to - from) * (1 - Math.pow(1 - p, 3))); if (p < 1) input.trip = requestAnimationFrame(go); };
    input.trip = requestAnimationFrame(go);
  }

  /** The other theme opens like a circle from its button. */
  function reveal(button, change) {
    const page = document.documentElement;
    if (!document.startViewTransition || calm.matches || document.hidden) return change();
    const r = button.getBoundingClientRect(), x = r.left + r.width / 2, y = r.top + r.height / 2, far = Math.hypot(Math.max(x, innerWidth - x), Math.max(y, innerHeight - y));
    page.classList.add("reveal");
    const t = document.startViewTransition(change);
    t.ready.then(() => page.animate({ clipPath: [`circle(0 at ${x}px ${y}px)`, `circle(${far}px at ${x}px ${y}px)`] }, { duration: 480, easing: "cubic-bezier(.4, 0, .2, 1)", pseudoElement: "::view-transition-new(root)" })).catch(() => {});
    t.finished.finally(() => page.classList.remove("reveal"));
  }

  /** The gold piece of the logo goes back into its place while the original is heard. */
  const whole = (on) => { for (const m of document.querySelectorAll(".mark")) m.classList.toggle("whole", on); };

  root.UnTune = Object.assign(root.UnTune || {}, { motion: { say, glide, travel, reveal, whole } });
})(typeof globalThis !== "undefined" ? globalThis : self);
