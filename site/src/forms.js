// The shapes the pieces build. A piece is a rounded box: place, size, corner radius, turn, colour, and how the sound moves it.
import { Quaternion, Vector3, Euler } from "three";
import { LAND, POINTS } from "./land.js";

export const BANDS = 28, MINT = 0, GOLD = 1, SHELL = 2, GLASS = 3, PAPER = 4, DIM = 5;
const STILL = 0, CELL = 1, PULSE = 2, ORBIT = 3;             // mode: how the sound moves a piece (see scene.js)
const UP = new Vector3(0, 1, 0), q0 = new Quaternion();

/** Always the same random numbers, so that the page looks the same at each visit. */
export function dice(seed) { return () => { seed = (seed + 0x6d2b79f5) | 0; let t = Math.imul(seed ^ (seed >>> 15), 1 | seed); t = (t + Math.imul(t ^ (t >>> 7), 61 | t)) ^ t; return ((t ^ (t >>> 14)) >>> 0) / 4294967296; }; }

class Form {
  constructor(count, seed) {
    this.count = count; this.n = 0; this.rnd = dice(seed);
    for (const k of ["P", "S", "Q", "E"]) this[k] = new Float32Array(count * 4);
    this.order = [...Array(count).keys()];                    // which piece goes where: mixed, so that they cross each other
    for (let i = count - 1; i > 0; i--) { const j = Math.floor(this.rnd() * (i + 1)); [this.order[i], this.order[j]] = [this.order[j], this.order[i]]; }
  }
  add(x, y, z, w, h, d, c, { r = 9, q = q0, band = 0, at = 0, mode = STILL } = {}) {
    if (this.n >= this.count) return;
    const i = this.order[this.n++] * 4;
    this.P.set([x, y, z, c], i); this.S.set([w, h, d, r], i); this.Q.set([q.x, q.y, q.z, q.w], i); this.E.set([band, at, mode, this.rnd()], i);
  }
  /** A picture of the sound: columns of small lights. */
  meter(x, y, z, w, h, columns, rows, fill = 0.72) {
    const sx = w / columns, sy = h / rows;
    for (let a = 0; a < columns; a++) for (let b = 0; b < rows; b++)
      this.add(x - w / 2 + (a + 0.5) * sx, y - h / 2 + (b + 0.5) * sy, z, sx * fill, sy * fill, 0.14, MINT, { r: 0.05, band: Math.floor((a * BANDS) / columns), at: (b + 0.5) / rows, mode: CELL });
  }
  /** Pieces that circle the shape: what was taken out. */
  ring(n, radius, wide, up = 0) {
    for (let i = 0; i < n; i++) { const s = 0.06 + 0.15 * this.rnd() ** 2; this.add(radius + (this.rnd() - 0.5) * wide, this.rnd() * 6.2832, up + (this.rnd() - 0.5) * 0.7, s, s * (1 + this.rnd()), s, this.rnd() < 0.86 ? GOLD : MINT, { band: Math.floor(this.rnd() * BANDS), mode: ORBIT }); }
  }
  /** Beads all around a line. at(t) gives the point, t from 0 to 1. */
  tube(at, length, radius, bead, colour, closed = [1, 1]) {
    const steps = Math.max(1, Math.round(length / (bead * 0.8))), around = Math.round((6.2832 * radius) / (bead * 0.92)), p = new Vector3(), t = new Vector3(), n = new Vector3(), side = new Vector3(0, 0, 1), up = new Vector3();
    const put = (centre, dir, k) => { this.add(centre.x + dir.x * radius, centre.y + dir.y * radius, centre.z + dir.z * radius, bead, bead * 1.25, bead, colour, { q: new Quaternion().setFromUnitVectors(UP, dir), band: Math.floor(k * (BANDS - 1)), mode: PULSE }); };
    for (let i = 0; i <= steps; i++) {
      const k = i / steps; p.copy(at(k)); t.copy(at(Math.min(1, k + 0.002))).sub(at(Math.max(0, k - 0.002))).normalize(); up.crossVectors(side, t).normalize();
      for (let j = 0; j < around; j++) { const a = ((j + (i % 2) / 2) / around) * 6.2832; n.copy(up).multiplyScalar(Math.cos(a)).addScaledVector(side, Math.sin(a)); put(p, n.clone(), k); }
      for (const [end, sign] of [[0, -1], [steps, 1]]) if (i === end && closed[end ? 1 : 0]) {      // round ends
        const rings = Math.round((1.5708 * radius) / (bead * 0.9));
        for (let r = 1; r <= rings; r++) { const v = (r / rings) * 1.5708, m = Math.max(1, Math.round(around * Math.cos(v))); for (let j = 0; j < m; j++) { const a = ((j + (r % 2) / 2) / m) * 6.2832; n.copy(up).multiplyScalar(Math.cos(a) * Math.cos(v)).addScaledVector(side, Math.sin(a) * Math.cos(v)).addScaledVector(t, sign * Math.sin(v)); put(p, n.clone(), k); } }
      }
    }
  }
}
const turn = (x, y, z) => new Quaternion().setFromEuler(new Euler(x, y, z));

/** The letter of the logo: a U whose last piece is knocked out. Units: half the width of the U is r. */
export function letter(r = 5.6, left = 6.2, right = 0.2) {
  const arc = Math.PI * r, total = left + arc + right, v = new Vector3();
  return { length: total, at: (k) => { const s = k * total; if (s < left) return v.set(-r, left - s, 0).clone(); if (s < left + arc) { const a = Math.PI + (s - left) / r; return v.set(Math.cos(a) * r, Math.sin(a) * r, 0).clone(); } return v.set(r, s - left - arc, 0).clone(); } };
}
export const PIECE = { x: 7.5, y: 5.6, turn: -0.42, length: 2.5, radius: 1.3 };       // the piece that flew off

export function forms(count, light) {
  const out = [];
  { // 0: Windows. A screen with the sound on it, and a keyboard that plays along
    const f = new Form(count, 11), tilt = turn(0.16, 0, 0);
    f.add(0, 1.1, 0, 12.4, 7.4, 0.55, SHELL, { r: 0.42 }); f.add(0, 1.1, 0.26, 11.8, 6.8, 0.2, GLASS, { r: 0.26 });
    f.meter(0, 1.25, 0.46, 10.9, 5.5, 28, light ? 13 : 20);
    f.add(0, -3.4, -0.3, 1.5, 2.4, 0.4, SHELL, { r: 0.2 }); f.add(0, -4.6, -0.1, 4.6, 0.26, 2.5, SHELL, { r: 0.13 });
    f.add(-0.6, -4.55, 4.3, 9.6, 0.34, 3.5, SHELL, { r: 0.17, q: tilt });
    for (let r = 0; r < 4; r++) for (let k = 0; k < 14; k++) f.add(-4.86 + k * 0.655 + (r % 2) * 0.05, -4.22 - (r - 1.5) * 0.127, 3.18 + r * 0.7, 0.54, 0.34, 0.54, r === 0 && k === 0 ? GOLD : r === 3 && k > 3 && k < 9 ? MINT : PAPER, { r: 0.1, q: tilt, band: (k * 2 + r) % BANDS, mode: PULSE });
    f.add(6.0, -4.5, 4.4, 1.3, 0.72, 2.1, PAPER, { r: 0.36 }); f.add(6.0, -4.1, 3.9, 0.16, 0.24, 0.5, MINT);
    f.ring(count - f.n, 8.9, 1.8, -1.5); out.push(f);
  }
  { // 1: the extension. One tab of the browser is mint, the others are left alone
    const f = new Form(count, 23);
    f.add(0, 0, -0.5, 12.6, 8.2, 0.4, SHELL, { r: 0.5 }); f.add(0, -0.75, -0.1, 12.0, 6.1, 0.24, PAPER, { r: 0.3 });
    [GOLD, PAPER, MINT].forEach((c, i) => f.add(-5.7 + i * 0.46, 3.55, 0, 0.3, 0.3, 0.3, c));
    [[-2.9, MINT, 0.62], [0.1, DIM, 0.16], [3.1, DIM, 0.16]].forEach(([x, c, z]) => { f.add(x, 3.52, z, 2.8, 0.66, 0.34, c, { r: 0.2 }); f.add(x - 1.0, 3.52, z + 0.2, 0.26, 0.26, 0.2, c === MINT ? GLASS : PAPER); f.add(x + 0.25, 3.52, z + 0.2, 1.5, 0.13, 0.12, c === MINT ? GLASS : PAPER); });
    f.add(-0.6, 2.66, 0.1, 10.2, 0.56, 0.24, DIM, { r: 0.28 }); f.add(5.35, 2.66, 0.55, 0.7, 0.7, 0.4, MINT, { r: 0.18 });
    f.add(-2.0, -0.72, 0.62, 7.4, 4.5, 0.3, GLASS, { r: 0.26 }); f.meter(-2.0, -0.55, 0.9, 6.6, 3.5, 28, light ? 9 : 14, 0.7);
    f.add(-2.0, -2.72, 0.95, 6.6, 0.1, 0.1, DIM); f.add(-3.6, -2.72, 1.0, 3.4, 0.13, 0.13, MINT); f.add(-1.9, -2.72, 1.05, 0.34, 0.34, 0.34, MINT);
    for (let i = 0; i < 4; i++) { const y = 0.98 - i * 1.17; f.add(2.95, y, 0.35, 1.5, 0.92, 0.18, [DIM, GOLD, DIM, DIM][i], { r: 0.14 }); f.add(4.75, y + 0.18, 0.2, 1.7, 0.16, 0.12, GLASS); f.add(4.45, y - 0.2, 0.2, 1.1, 0.13, 0.12, DIM); }
    f.ring(count - f.n, 8.0, 1.8); out.push(f);
  }
  { // 2: Android. The phone, with the sound coming out of it in arcs
    const f = new Form(count, 37);
    f.add(0, 0, 0, 5.3, 10.9, 0.62, SHELL, { r: 0.86 }); f.add(0, 0, 0.24, 4.9, 10.5, 0.26, GLASS, { r: 0.7 }); f.add(0, 4.72, 0.42, 1.2, 0.3, 0.12, DIM);
    f.add(2.7, 1.9, 0, 0.16, 1.3, 0.26, MINT); f.add(2.7, 0.2, 0, 0.16, 0.8, 0.26, DIM);
    f.meter(0, 0.85, 0.5, 4.2, 6.2, 14, light ? 20 : 31, 0.74);
    f.add(-1.72, -2.95, 0.5, 0.62, 0.62, 0.16, GOLD); f.add(0.05, -2.8, 0.5, 2.3, 0.17, 0.12, PAPER); f.add(-0.35, -3.12, 0.5, 1.5, 0.13, 0.12, DIM);
    [-1.5, -0.5, 0.5, 1.5].forEach((x, i) => f.add(x, -4.25, 0.5, 0.5, 0.5, 0.18, i === 1 ? MINT : DIM, { r: 0.16 }));
    for (let a = 0; a < 4; a++) for (const side of [-1, 1]) { const R = 4.4 + a * 1.15, n = 9 + a * 4; for (let i = 0; i < n; i++) { const v = (i / (n - 1) - 0.5) * 1.25; f.add(side * Math.cos(v) * R, Math.sin(v) * R, 0, 0.26, 0.5 + 0.1 * a, 0.26, MINT, { q: turn(0, 0, side * v), band: Math.min(27, a * 7 + (i % 7)), mode: PULSE }); } }
    f.ring(count - f.n, 8.6, 2); out.push(f);
  }
  { // 3: the web. The land of the globe grows with the sound
    const f = new Form(count, 41), n = new Vector3(), R = 5.1, step = Math.PI * (3 - Math.sqrt(5)), skip = light ? 2 : 1;
    for (let i = 0; i < POINTS; i += 1) {
      const land = (parseInt(LAND[i >> 2], 16) >> (3 - (i & 3))) & 1; if (!land || (skip > 1 && i % 5 > 2)) continue;
      const y = 1 - (2 * (i + 0.5)) / POINTS, r = Math.sqrt(1 - y * y), a = i * step; n.set(Math.sin(a) * r, y, Math.cos(a) * r);
      f.add(n.x * R, n.y * R, n.z * R, light ? 0.34 : 0.27, 0.5, light ? 0.34 : 0.27, MINT, { r: 0.09, q: new Quaternion().setFromUnitVectors(UP, n), band: Math.floor(((i * 7) % 97) / 97 * 27), mode: PULSE });
    }
    f.ring(count - f.n, 7.8, 1.6); out.push(f);
  }
  { // 4: questions
    const f = new Form(count, 53), v = new Vector3(), r = 2.7, from = 3.3, sweep = 4.17, arc = r * sweep, end = from - sweep, ex = Math.cos(end) * r, ey = Math.sin(end) * r, cx = 0, cy = ey - (ex * Math.cos(end)) / -Math.sin(end), foot = -4.7, bend = Math.hypot(ex, ey - foot) * 1.08;
    f.tube((k) => { const s = k * (arc + bend); if (s < arc) { const a = from - s / r; return v.set(Math.cos(a) * r, Math.sin(a) * r + 2.4, 0).clone(); } const u = (s - arc) / bend, w = 1 - u; return v.set(w * w * ex + 2 * w * u * cx, w * w * ey + 2 * w * u * cy + u * u * foot + 2.4, 0).clone(); }, arc + bend, 0.92, light ? 0.56 : 0.44, MINT);
    f.tube((k) => v.set((k - 0.5) * 0.02, -5.1, 0).clone(), 0.02, 1.1, light ? 0.56 : 0.44, GOLD);
    f.ring(count - f.n, 6.4, 1.6, 2.1); out.push(f);
  }
  { // 5: the logo, built from the pieces
    const r = 3.7, f = new Form(count, 67), u = letter(r, 1.38 * r, 0.06 * r), v = new Vector3(), c = Math.cos(-0.42), s = Math.sin(-0.42), L = 0.36 * r, bead = light ? 0.66 : 0.48;
    f.tube((t) => { const p = u.at(t); p.x -= 1.05; return p; }, u.length, 0.45 * r, bead, MINT);
    f.tube((t) => { const y = (t - 0.5) * L; return v.set(1.56 * r - 1.05 - s * y, 1.56 * r + c * y, 0).clone(); }, L, 0.45 * r, bead, GOLD);
    f.ring(count - f.n, 8.4, 1.8, 0.6); out.push(f);
  }
  return out;
}
