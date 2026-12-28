// The 3D scene behind the page. About 2900 glossy pieces, one mesh: first they are the real sound of the sample, flowing
// through the letter of the logo, which throws the music out. Then they build each app, a question mark and the logo.
// All movement is computed on the graphics card; the page only says where it is (scroll), what is heard, and where the pointer is.
import * as T from "three";
import { forms, letter, PIECE, BANDS } from "./forms.js";

const ROWS_OF_SAMPLE = 200, GATE = 0.46;
const clamp = (v, a = 0, b = 1) => Math.max(a, Math.min(b, v)), lerp = (a, b, k) => a + (b - a) * k, smooth = (k) => k * k * (3 - 2 * k);

/** A box with round corners that can be given any size without spoiling the corners: "corner" says to which corner a point belongs. */
function roundedBox(fine) {
  const line = fine ? [[-1, -1], [-0.52, -1], [0, -1], [0, 1], [0.52, 1], [1, 1]] : [[-1, -1], [0, -1], [0, 1], [1, 1]], N = line.length, normal = [], corner = [], index = [];
  for (let axis = 0; axis < 3; axis++) for (const s of [-1, 1]) {
    const from = normal.length / 3, u = (axis + 1) % 3, v = (axis + 2) % 3;
    for (const [a, ca] of line) for (const [b, cb] of line) { const n = [0, 0, 0], c = [0, 0, 0]; n[axis] = s; n[u] = Math.tan(a * 0.7854); n[v] = Math.tan(b * 0.7854); const l = Math.hypot(...n); c[axis] = s; c[u] = ca; c[v] = cb; normal.push(...n.map((x) => x / l)); corner.push(...c); }
    for (let i = 0; i < N - 1; i++) for (let j = 0; j < N - 1; j++) { const p = from + i * N + j, q = p + N; index.push(...(s > 0 ? [p, q, q + 1, p, q + 1, p + 1] : [p, q + 1, q, p, p + 1, q + 1])); }
  }
  return { normal: new Float32Array(normal), corner: new Float32Array(corner), index };
}

const HEAD = /* glsl */ `
attribute vec3 corner; attribute float id;
attribute vec4 P0, S0, Q0, E0, P1, S1, Q1, E1;
uniform float uTime, uRow, uOn, uMix, uFlow0, uFlow1, uSplit, uIntro, uCalm, uRows, uPush, uWave, uWild;
uniform sampler2D uSound; uniform float uAll[${BANDS}], uVoice[${BANDS}];
uniform mat3 uTurn0, uTurn1; uniform vec3 uFrom, uRay, uColour[6];
varying vec3 vTint; varying float vGlow;
struct Piece { vec3 p; vec3 s; float r; vec4 q; vec3 c; float g; };
vec3 round3(vec3 h, float r) { return r > 8. ? vec3(min(h.x, min(h.y, h.z))) : min(vec3(r), h); }
float h1(float n) { return fract(sin(n * 12.9898 + 4.1414) * 43758.5453); }
vec3 spin(vec4 q, vec3 v) { return v + 2. * cross(q.xyz, cross(q.xyz, v) + q.w * v); }
vec4 join(vec4 a, vec4 b) { return vec4(a.w * b.xyz + b.w * a.xyz + cross(a.xyz, b.xyz), a.w * b.w - dot(a.xyz, b.xyz)); }
vec4 about(vec3 axis, float a) { return vec4(normalize(axis) * sin(a * .5), cos(a * .5)); }

// The sound: 28 bands wide, time runs towards the viewer. The row at the gate is the one that is heard now.
Piece flow() {
  Piece o; float kind = mod(id, 2.), cell = floor(id / 2.), band = mod(cell, ${BANDS}.), slot = floor(cell / ${BANDS}.), a = h1(id), b = h1(id + 71.), c = h1(id + 133.);
  float gate = floor(uRows * ${GATE}), s = mod(slot + uRow, uRows), row = floor(uRow + gate - s + .5);
  vec2 v = texelFetch(uSound, ivec2(int(band), int(mod(row, ${ROWS_OF_SAMPLE}.))), 0).rg;
  float past = max(0., s - gate), w = .215, tall = 3.5, ends = smoothstep(0., 5., s) * (1. - smoothstep(uRows - 5., uRows - .5, s));
  float now = exp(-pow((s - gate) * .55, 2.)), low = v.g * tall, high = max(0., v.r - v.g) * tall;
  o.p = vec3((band - ${(BANDS - 1) / 2}) * .3, 0., (s - gate) * .345); o.q = vec4(0., 0., 0., 1.); o.r = 9.;
  if (kind < .5) { float h = w + low; o.s = vec3(w, h, w) * ends; o.p.y = h * .5 - uSplit * 1.6; o.c = mix(uColour[5], uColour[0], smoothstep(.0, .12, v.g)); o.g = now * .5 + .06; }
  else {
    float show = smoothstep(.05, .16, high), h = max(w, high); o.s = vec3(w, h, w) * ends * show; o.c = uColour[1]; o.g = now * .4 + .05;
    o.p.y = low + w + .1 + h * .5 + uSplit * 3.4;
    // behind the gate the music is thrown out: up, to the sides, turning
    float k = clamp((past - a * 1.6) / (9. + 7. * b), 0., 1.) * uOn * (1. - uSplit);
    o.p += vec3((a - .5) * 11. * k + sin(k * 6. + b * 6.) * .5 * k, (9.5 + 6. * c) * k * (1. - .36 * k), (b - .75) * 7. * k); 
    o.q = about(vec3(a - .5, b - .5, c - .5), k * (6. + 10. * a)); o.s *= 1. - smoothstep(.72, 1., k); o.g += k * .25;
  }
  // the opening: they rain down, far ones first
  float i = 1. - smoothstep(0., 1., clamp(uIntro * 2.1 - (s / uRows) * .8 - a * .3, 0., 1.)); o.p.y += i * i * (16. + 10. * b); o.p.x += i * (c - .5) * 9.; o.q = join(about(vec3(b - .5, a - .5, .3), i * 7.), o.q); o.s *= 1. - i * .4;
  return o;
}
Piece made(vec4 P, vec4 S, vec4 Q, vec4 E, mat3 turn) {
  Piece o; int band = int(E.x + .5); float all = uAll[band], voice = uVoice[band], mode = E.z, x = E.w; o.p = P.xyz; o.s = S.xyz; o.r = S.w; o.q = Q; o.c = uColour[int(P.w + .5)]; o.g = 0.;
  if (mode > .5 && mode < 1.5) {                                  // a light of the sound picture
    float isVoice = smoothstep(-.02, .02, voice - E.y), isMusic = smoothstep(-.02, .02, all - E.y) * (1. - isVoice);
    o.c = mix(mix(uColour[5] * .55, uColour[1], isMusic), uColour[0], isVoice); o.g = max(isVoice, isMusic * (1. - uOn)) * .55; o.s *= mix(1., .32, isMusic * uOn); o.p.z += isMusic * uOn * .5 + isVoice * .1;
    o.c = mix(o.c, uColour[5] * .8, isMusic * uOn * .75);
  } else if (mode > 1.5 && mode < 2.5) { float k = voice * .75 * uCalm; o.p += spin(Q, vec3(0., S.y * k * .5, 0.)); o.s.y *= 1. + k; o.g = k * .3; }
  else if (mode > 2.5) {                                          // circling
    float a = P.y + uTime * (.1 + .16 * x), up = P.z + sin(a * 3. + x * 9.) * .3; o.p = vec3(cos(a) * P.x, up - 1.6, sin(a) * P.x); o.p.yz = mat2(.94, .34, -.34, .94) * o.p.yz; o.p.xy = mat2(.985, .17, -.17, .985) * o.p.xy;
    o.q = about(vec3(x - .5, .7, fract(x * 7.) - .5), uTime * (.4 + x)); o.s *= 1. + all * .9; o.g = all * .2; return o;
  }
  o.p = turn * o.p; return o;
}
void place(out vec3 at, out vec3 n) {
  Piece a, b; if (uFlow0 > .5) a = flow(); else a = made(P0, S0, Q0, E0, uTurn0); if (uFlow1 > .5) b = flow(); else b = made(P1, S1, Q1, E1, uTurn1);
  float x = h1(id + 7.), y = h1(id + 19.), z = h1(id + 41.), m = clamp(uMix * 1.55 - x * .55, 0., 1.); m = m * m * (3. - 2. * m);
  float air = sin(m * 3.14159) * uWild; vec3 p = mix(a.p, b.p, m), s = mix(a.s, b.s, m);
  // on the way from one shape to the next they fly as two strands wound around each other: music and voice
  float kind = mod(id, 2.), up = (z - .5) * 15., wind = up * .52 + uMix * 7. + uTime * .35 + kind * 3.14159 + (x - .5) * 1.1, wide = 4.6 + (y - .5) * 2.2 + sin(up * .5 + uTime) * .5;
  vec3 strand = vec3(cos(wind) * wide, up, sin(wind) * wide); strand.xy = mat2(.94, -.34, .34, .94) * strand.xy; p = mix(p, strand, smoothstep(0., .85, air)); s = min(s, mix(s, vec3(.62 + y * .3), air));
  vec3 half0 = max(s * .5, 0.);
  vec4 qb = dot(a.q, b.q) < 0. ? -b.q : b.q, q = join(about(vec3(y - .5, z - .5, x - .5), m * 6.28318 * uWild), normalize(mix(a.q, qb, m)));
  // the pointer pushes them aside, a click sends a wave
  vec3 off = p - (uFrom + uRay * dot(p - uFrom, uRay)); float d = length(off) + .001; p += off / d * (uPush * 1.5 * exp(-d * d * .38) + sin(clamp((uWave * 16. - d) * .55, 0., 3.14159)) * 1.7 * (1. - uWave) * step(.001, uWave));
  vec3 r = min(mix(round3(max(a.s * .5, 0.), a.r), round3(max(b.s * .5, 0.), b.r), m), half0);
  vec3 local = corner * (half0 - r) + normal * r; vec3 turned = spin(q, local), nn = spin(q, normalize(normal / max(r, vec3(1e-4))));
  float made0 = (1. - uFlow0) * (1. - m), made1 = (1. - uFlow1) * m; 
  if (E0.z < 2.5 && made0 > 0.) { turned = mix(turned, uTurn0 * turned, made0); nn = mix(nn, uTurn0 * nn, made0); }
  if (E1.z < 2.5 && made1 > 0.) { turned = mix(turned, uTurn1 * turned, made1); nn = mix(nn, uTurn1 * nn, made1); }
  at = p + turned; n = normalize(nn); vTint = mix(mix(a.c, b.c, m), uColour[int(kind)], air * .85); vGlow = mix(a.g, b.g, m);
}
`;

export async function start(canvas, link) {
  const still = matchMedia("(prefers-reduced-motion: reduce)"), phone = Math.min(screen.width, screen.height) < 700 || matchMedia("(pointer: coarse)").matches, light = phone || (navigator.hardwareConcurrency || 4) < 4;
  const rows = light ? 36 : 52, count = rows * BANDS * 2;
  const sound = await link.sound; if (!sound || sound.length !== ROWS_OF_SAMPLE * BANDS * 2) throw new Error("the picture of the sample did not load");
  const gl = new T.WebGLRenderer({ canvas, antialias: true, alpha: true, powerPreference: "high-performance" });
  gl.debug.checkShaderErrors = false; gl.toneMapping = T.NeutralToneMapping; gl.toneMappingExposure = 1.05; gl.shadowMap.enabled = !light; gl.shadowMap.type = T.PCFShadowMap;
  let ratio = Math.min(devicePixelRatio || 1, light ? 1.5 : 1.75);

  const scene = new T.Scene(), camera = new T.PerspectiveCamera(30, 1, 2, 420); scene.fog = new T.Fog(0, 30, 62);
  { // a photo studio for the reflections: two soft boxes and a bright ceiling
    const room = new T.Scene(), box = (w, h, x, y, z, v) => { const m = new T.Mesh(new T.PlaneGeometry(w, h), new T.MeshBasicMaterial({ color: new T.Color(v, v, v), side: T.DoubleSide })); m.position.set(x, y, z); m.lookAt(0, 0, 0); room.add(m); };
    room.background = new T.Color(0.30, 0.36, 0.34); box(9, 9, 0, 9, 0, 3.6); box(3, 9, -9, 3, 5, 5.5); box(2, 8, 9, 2, 3, 3.2); box(12, 2, 0, -8, 2, 0.12); box(5, 2.5, 1, 4, 10, 2.2);
    const pmrem = new T.PMREMGenerator(gl); scene.environment = pmrem.fromScene(room, 0.03).texture; scene.environmentIntensity = 0.62; pmrem.dispose();
  }
  const sun = new T.DirectionalLight(0xffffff, 2.1); sun.position.set(-7, 16, 9); scene.add(sun, new T.HemisphereLight(0xffffff, 0x0a3a2e, 0.35));
  if (!light) { sun.castShadow = true; sun.shadow.mapSize.set(1536, 1536); const c = sun.shadow.camera; c.left = -14; c.right = 14; c.top = 14; c.bottom = -14; c.near = 2; c.far = 44; sun.shadow.bias = -0.0006; sun.shadow.normalBias = 0.03; sun.shadow.radius = 3; }

  // ---- the pieces
  const texture = new T.DataTexture(sound, BANDS, ROWS_OF_SAMPLE, T.RGFormat, T.UnsignedByteType); texture.needsUpdate = true; texture.unpackAlignment = 1;
  const colours = [...Array(6)].map(() => new T.Color()), V = (x = 0) => ({ value: x });
  const U = { uTime: V(), uRow: V(), uOn: V(), uMix: V(), uFlow0: V(1), uFlow1: V(1), uSplit: V(), uIntro: V(still.matches ? 1 : 0), uCalm: V(1), uRows: V(rows), uPush: V(), uWave: V(), uWild: V(still.matches ? 0 : 1), uSound: V(texture),
    uAll: V(new Float32Array(BANDS)), uVoice: V(new Float32Array(BANDS)), uTurn0: V(new T.Matrix3()), uTurn1: V(new T.Matrix3()), uFrom: V(new T.Vector3()), uRay: V(new T.Vector3(0, 0, -1)), uColour: V(colours) };
  const box = roundedBox(!light), g = new T.InstancedBufferGeometry(); g.instanceCount = count; g.setIndex(box.index);
  g.setAttribute("position", new T.BufferAttribute(box.corner, 3)); g.setAttribute("normal", new T.BufferAttribute(box.normal, 3)); g.setAttribute("corner", new T.BufferAttribute(box.corner, 3));
  g.setAttribute("id", new T.InstancedBufferAttribute(Float32Array.from({ length: count }, (_, i) => i), 1));
  const shapes = forms(count, light).map((f) => Object.fromEntries(["P", "S", "Q", "E"].map((k) => [k, new T.InstancedBufferAttribute(f[k], 4)])));
  const slot = [-1, -1], use = (n, i) => { if (slot[n] === i) return; slot[n] = i; const f = shapes[Math.max(0, i)]; for (const k in f) g.setAttribute(k + n, f[k]); U["uFlow" + n].value = i < 0 ? 1 : 0; };
  slot[0] = slot[1] = null; use(0, -1); use(1, -1);
  const patch = (m, tint) => { m.onBeforeCompile = (s) => {
    Object.assign(s.uniforms, U);
    s.vertexShader = s.vertexShader.replace("#include <common>", "#include <common>\n" + HEAD).replace("#include <beginnormal_vertex>", "vec3 at, objectNormal; place(at, objectNormal);").replace("#include <begin_vertex>", tint ? "vec3 transformed = at;" : "vec3 at, nn; place(at, nn); vec3 transformed = at;");
    if (tint) s.fragmentShader = s.fragmentShader.replace("#include <common>", "#include <common>\nvarying vec3 vTint; varying float vGlow;").replace("#include <color_fragment>", "diffuseColor.rgb = vTint;").replace("#include <emissivemap_fragment>", "totalEmissiveRadiance += vTint * vGlow;");
  }; return m; };
  const pieces = new T.Mesh(g, patch(new T.MeshStandardMaterial({ roughness: 0.3, metalness: 0 }), true)); pieces.frustumCulled = false; pieces.castShadow = pieces.receiveShadow = !light;
  pieces.customDepthMaterial = patch(new T.MeshDepthMaterial({ depthPacking: T.RGBADepthPacking }), false); scene.add(pieces);

  // ---- the letter of the logo, as a gate
  const gate = new T.Group(), R = 5.6, tube = 1.3, u = letter(R, 6.2, 0.2), path = new (class extends T.Curve { getPoint(t) { return u.at(t); } })();
  const mint = new T.MeshPhysicalMaterial({ roughness: 0.22, clearcoat: 1, clearcoatRoughness: 0.12 }), gold = mint.clone(), ball = new T.SphereGeometry(tube, 48, 32), add = (geometry, m, x, y) => { const o = new T.Mesh(geometry, m); o.position.set(x, y, 0); o.castShadow = o.receiveShadow = !light; gate.add(o); return o; };
  add(new T.TubeGeometry(path, light ? 90 : 160, tube, light ? 28 : 48), mint, 0, 0); add(ball, mint, -R, 6.2); add(ball, mint, R, 0.2);
  const loose = add(new T.CapsuleGeometry(PIECE.radius, PIECE.length, 16, light ? 28 : 48), gold, PIECE.x, PIECE.y); scene.add(gate);
  const floor = new T.Mesh(new T.PlaneGeometry(120, 120), new T.ShadowMaterial({ opacity: 0.3 })); floor.rotation.x = -Math.PI / 2; floor.position.y = -7.4; floor.receiveShadow = true; floor.visible = !light; scene.add(floor);

  // the ball of the globe; its land is made of pieces
  const ocean = new T.Mesh(new T.SphereGeometry(5.12, light ? 48 : 80, light ? 32 : 56), new T.MeshStandardMaterial({ roughness: 0.35 })); ocean.castShadow = ocean.receiveShadow = !light; ocean.visible = false; scene.add(ocean);

  function paint() {
    const css = getComputedStyle(document.documentElement), c = (n) => css.getPropertyValue(n).trim();
    ["--p-mint", "--p-gold", "--p-shell", "--p-glass", "--p-paper", "--p-dim"].forEach((n, i) => colours[i].set(c(n)));
    scene.fog.color.set(c("--ground")); mint.color.set(c("--p-mint")); gold.color.set(c("--p-gold")); ocean.material.color.set(c("--p-ocean")); floor.material.opacity = +c("--p-shadow") || 0.3; scene.environmentIntensity = +c("--p-room") || 0.62;
  }
  paint(); new MutationObserver(paint).observe(document.documentElement, { attributes: true, attributeFilter: ["data-theme", "data-shown"] }); matchMedia("(prefers-color-scheme: dark)").addEventListener("change", paint);

  // ---- where the camera stands in each part of the page: side (of the picture, part of the width), distance, turn, height
  //            flow       two layers  Windows    extension  Android    web        questions  end
  const VIEW = [
    { shape: -1, split: 0, side: 0.222, far: 38, yaw: 0.5, pitch: 0.24, y: 1.5 }, { shape: -1, split: 1, side: 0.215, far: 35, yaw: 1.12, pitch: 0.2, y: 1.4 },
    { shape: 0, side: 0.205, far: 34, yaw: 6.28, pitch: 0.2, y: -1.3, a: -0.5, b: 0.45 }, { shape: 1, side: -0.222, far: 34, yaw: 6.28, pitch: 0.1, y: -0.8, a: 0.62, b: -0.5 },
    { shape: 2, side: 0.205, far: 34, yaw: 6.28, pitch: 0.1, y: -0.6, a: -0.6, b: 0.55 }, { shape: 3, side: -0.222, far: 32.5, yaw: 6.28, pitch: 0.14, y: -0.5, a: -2.6, b: -1.0 },
    { shape: 4, side: -0.3, far: 36, yaw: 6.28, pitch: 0.08, y: -0.4, a: 0.5, b: -0.35 }, { shape: 5, side: 0, far: 37, yaw: 6.28, pitch: 0.1, y: 0.7, a: -0.55, b: 0.2 } ];
  const LOGO = 33; // distance at which the logo fills the height of the window
  let W = 0, H = 0, tall = false;
  function size() { const w = canvas.clientWidth, h = canvas.clientHeight; if (w === W && h === H) return; W = w; H = h; tall = W / H < 0.9; gl.setPixelRatio(ratio); gl.setSize(W, H, false); camera.aspect = W / H; }
  addEventListener("resize", size); size();

  // ---- pointer
  const pointer = new T.Vector2(9, 9), follow = new T.Vector2(0, 0), ray = new T.Raycaster(); let push = 0, wave = 0, seen = 0;
  if (!still.matches) {
    addEventListener("pointermove", (e) => { if (e.pointerType === "touch") return; pointer.set((e.clientX / W) * 2 - 1, 1 - (e.clientY / H) * 2); seen = performance.now(); }, { passive: true });
    addEventListener("pointerdown", (e) => { pointer.set((e.clientX / W) * 2 - 1, 1 - (e.clientY / H) * 2); seen = performance.now(); wave = 0.001; }, { passive: true });
    document.documentElement.addEventListener("pointerleave", () => { seen = 0; });
  }

  // ---- every frame
  const turn4 = new T.Matrix4(), eul = new T.Euler(), aim = new T.Vector3(), now = { all: U.uAll.value, voice: U.uVoice.value }, tags = link.tags || [], spot = new T.Vector3();
  let at = link.place(), row = 30, on = link.on ? 1 : 0, time = 0, last = 0, slow = 0, frames = 0, running = true, first = true, begun = 0;
  function level(dt) {
    const r = ((row % ROWS_OF_SAMPLE) + ROWS_OF_SAMPLE) % ROWS_OF_SAMPLE, i = Math.floor(r), k = r - i, a = i * BANDS * 2, b = ((i + 1) % ROWS_OF_SAMPLE) * BANDS * 2, f = 1 - Math.exp(-dt * 16);
    for (let n = 0; n < BANDS; n++) { now.all[n] += (lerp(sound[a + n * 2], sound[b + n * 2], k) / 255 - now.all[n]) * f; now.voice[n] += (lerp(sound[a + n * 2 + 1], sound[b + n * 2 + 1], k) / 255 - now.voice[n]) * f; }
  }
  function frame(ms) {
    if (!running) return; requestAnimationFrame(frame);
    const dt = Math.min(0.05, (ms - last) / 1000 || 0.016), real = ms - last; last = ms; const calm = still.matches; if (!begun) begun = ms;
    // sound: in step with the sample while it plays, slowly on its own otherwise
    const heard = link.row(); if (heard != null) { const k = Math.round((row - heard) / ROWS_OF_SAMPLE) * ROWS_OF_SAMPLE + heard; row += (k - row) * (Math.abs(k - row) > 3 ? 1 : 1 - Math.exp(-dt * 14)) ; } else if (!calm) row += dt * 6.5; link.idle(row);
    if (!calm) time += dt; level(calm ? 1 : dt); on += ((link.on ? 1 : 0) - on) * (1 - Math.exp(-dt * 3.2));
    const intro = calm ? 1 : clamp((ms - begun) / 2300); if (intro === 1 && !link.ready) { link.ready = true; link.arrived(); }
    const to = link.place(); at += (to - at) * (calm ? 1 : 1 - Math.exp(-dt * 5.5)); if (Math.abs(to - at) < 0.0004) at = to;
    const i = Math.min(VIEW.length - 2, Math.floor(at)), part = at - i, a = VIEW[i], b = VIEW[i + 1], k = smooth(clamp((part - 0.2) / 0.6));
    use(0, a.shape); use(1, b.shape);
    // the shapes turn while they are passed
    const turnOf = (v, p, m) => { if (v.a == null) return m.identity(); const s = lerp(v.a, v.b, smooth(clamp(p))) + (calm ? 0 : Math.sin(time * 0.5) * 0.07) + (v.shape === 3 && !calm ? Math.sin(time * 0.11) * 0.5 : 0); return m.setFromMatrix4(turn4.makeRotationFromEuler(eul.set(calm ? 0 : Math.sin(time * 0.37) * 0.035 - follow.y * 0.1, s + follow.x * 0.22, 0))); };
    turnOf(a, 0.5 + part, U.uTurn0.value); turnOf(b, part - 0.5, U.uTurn1.value);
    const see = seen && ms - seen < 2600 ? 1 : 0; push += (see - push) * (1 - Math.exp(-dt * 6)); follow.x += (clamp(pointer.x, -1, 1) * see - follow.x) * (1 - Math.exp(-dt * 3)); follow.y += (clamp(pointer.y, -1, 1) * see - follow.y) * (1 - Math.exp(-dt * 3));
    if (wave > 0) { wave += dt * 0.95; if (wave >= 1) wave = 0; }
    const split = lerp(a.split || 0, b.split || 0, k) * (1 - (a.split && !b.split ? k : 0)), away = clamp(at * 1.7) + 0; Object.assign(U.uMix, { value: a.shape === b.shape ? 0 : k }); U.uTime.value = time; U.uRow.value = row; U.uOn.value = on; U.uSplit.value = split; U.uIntro.value = intro; U.uPush.value = push; U.uWave.value = wave;
    // camera
    const hero = a === VIEW[0] ? 1 - k : 0;                                                                       // on a tall screen the logo stays above the headline
    const swing = calm ? 0 : Math.sin(time * 0.23) * 0.05, yaw = lerp(a.yaw, b.yaw, k) + swing + follow.x * 0.09, pitch = lerp(a.pitch, b.pitch, k) + (calm ? 0 : Math.sin(time * 0.31) * 0.02) - follow.y * 0.05, far = lerp(a.far, b.far, k) * (tall ? lerp(clamp(0.8 / camera.aspect, 1.5, 1.74), 1.86, hero) : clamp(1.62 / camera.aspect, 1, 1.6)) + Math.sin(k * Math.PI) * (a.shape === b.shape ? 0 : 5) + (1 - smooth(intro)) * 9;
    // the last stop: the logo in the middle, as large as the room between the menu and the words
    const end = b === VIEW[VIEW.length - 1] ? k : 0, room = link.room, high = Math.max(90, room.low - room.top), dist = lerp(far, (LOGO * H) / high, end);
    aim.set(0, lerp(a.y, b.y, k), 0); camera.position.set(Math.sin(yaw) * Math.cos(pitch), Math.sin(pitch), Math.cos(yaw) * Math.cos(pitch)).multiplyScalar(dist).add(aim); camera.lookAt(aim);
    const side = lerp(a.side, b.side, k) * Math.min(W, Math.max(1800, H * 1.6)), up = H / 2 - (room.low + room.top) / 2; if (tall) camera.setViewOffset(W, H, 0, lerp(H * lerp(0.225, 0.264, hero), up, end), W, H); else camera.setViewOffset(W, H, -side, up * end, W, H);
    scene.fog.near = dist + 4; scene.fog.far = dist + 34;
    ray.setFromCamera(pointer, camera); U.uFrom.value.copy(ray.ray.origin); U.uRay.value.copy(ray.ray.direction);
    // the gate drops away when the page moves on
    const g1 = calm ? 1 : smooth(clamp(intro * 1.5 - 0.3)), out1 = smooth(clamp((at - 0.22) / 0.55)); gate.visible = out1 < 1 && g1 > 0; gate.scale.setScalar(Math.max(0.001, g1 * (1 - out1 * 0.5))); gate.position.y = -out1 * 22 + (1 - g1) * -7; gate.rotation.set(out1 * 1.4, (1 - g1) * 3 + out1 * 2.2, 0);
    const world = a.shape === 3 ? 1 - k : b.shape === 3 ? k : 0; ocean.visible = world > 0.45; ocean.scale.setScalar(clamp((world - 0.45) / 0.5) || 0.001);
    let loud = 0; for (let n = 0; n < BANDS; n++) loud += now.all[n] / BANDS; const hop = on * (0.75 + (calm ? 0 : Math.sin(time * 1.7) * 0.22) + loud * 0.9); loose.position.set(lerp(R, PIECE.x, on), lerp(2.86, PIECE.y - 0.75 + hop, on), 0); loose.rotation.set(0, 0, PIECE.turn * on + (calm ? 0 : Math.sin(time * 1.1) * 0.09 * on)); loose.scale.y = lerp(1, 1, on);
    size(); camera.updateMatrixWorld(); gl.render(scene, camera);
    for (const t of tags) { const v = clamp(split * 2.2 - 1.2) * (a.shape === b.shape ? 1 : 1 - k * 3); if (v > 0.01) { spot.set(...t.at).project(camera); t.el.style.transform = `translate(${clamp(((spot.x + 1) / 2) * W, 44, W - 170).toFixed(1)}px, ${Math.max(((1 - spot.y) / 2) * H, 84).toFixed(1)}px)`; } t.el.style.opacity = clamp(v).toFixed(3); }
    if (first) { first = false; canvas.classList.add("on"); }
    // too slow: fewer pixels first, then no shadows
    if (real < 200 && ms - begun > 4500 && ++frames > 10) { slow = lerp(slow || real, real, 0.04); if (slow > 25 && frames > 110) { frames = 0; slow = 0; if (ratio > 1) { ratio = Math.max(1, ratio - 0.35); W = 0; } else if (gl.shadowMap.enabled) { gl.shadowMap.enabled = false; sun.castShadow = false; floor.visible = false; scene.traverse((o) => { if (o.material) o.material.needsUpdate = true; }); } else if (ratio > 0.7) { ratio = 0.7; W = 0; } } }
    link.stats = { ms: slow, ratio, pieces: count, at, calls: gl.info.render.calls, triangles: gl.info.render.triangles };
  }
  document.addEventListener("visibilitychange", () => { const r = !document.hidden; if (r && !running) { running = true; last = performance.now(); frames = 0; requestAnimationFrame(frame); } running = r; });
  canvas.addEventListener("webglcontextlost", (e) => { e.preventDefault(); running = false; link.lost(); });
  await gl.compileAsync(scene, camera).catch(() => {}); last = performance.now(); requestAnimationFrame(frame);
  return { paint };
}
