// One shape of the scene as a still picture on a clear ground. thumbs.mjs opens this for each app, dark and light.
import * as T from "three";
import { RoundedBoxGeometry } from "three/addons/geometries/RoundedBoxGeometry.js";
import { forms } from "../src/forms.js";
const q = new URLSearchParams(location.search), n = +q.get("shape"), day = q.has("light"), W = 960, H = 760;
const C = (day ? ["#12b878", "#ff9d0a", "#0d4a3a", "#06271e", "#ffffff", "#8cc4ab", "#0d5a45"] : ["#4fe8a4", "#ffab1f", "#dff5ea", "#06271e", "#f4fff9", "#2c7a63", "#cfeadd"]).map((c) => new T.Color(c));
const gl = new T.WebGLRenderer({ antialias: true, alpha: true, preserveDrawingBuffer: true }); gl.setSize(W * 2, H * 2, false); gl.setClearColor(0, 0); gl.toneMapping = T.NeutralToneMapping; gl.toneMappingExposure = 1.05; gl.shadowMap.enabled = true; gl.shadowMap.type = T.PCFShadowMap; document.body.append(gl.domElement);
const scene = new T.Scene(), room = new T.Scene(), box = (w, h, x, y, z, v) => { const m = new T.Mesh(new T.PlaneGeometry(w, h), new T.MeshBasicMaterial({ color: new T.Color(v, v, v), side: T.DoubleSide })); m.position.set(x, y, z); m.lookAt(0, 0, 0); room.add(m); };
room.background = new T.Color(0.3, 0.36, 0.34); box(9, 9, 0, 9, 0, 3.6); box(3, 9, -9, 3, 5, 5.5); box(2, 8, 9, 2, 3, 3.2); box(5, 2.5, 1, 4, 10, 2.2);
scene.environment = new T.PMREMGenerator(gl).fromScene(room, 0.03).texture; scene.environmentIntensity = day ? 0.8 : 0.62;
const sun = new T.DirectionalLight(0xffffff, 2.1); sun.position.set(-7, 16, 14); sun.castShadow = true; sun.shadow.mapSize.set(2048, 2048); Object.assign(sun.shadow.camera, { left: -11, right: 11, top: 11, bottom: -11, near: 2, far: 44 }); sun.shadow.normalBias = 0.03; scene.add(sun);
const art = new T.Group(), f = forms(2912, false)[n]; scene.add(art);
const loud = (b) => 0.3 + 0.62 * Math.abs(Math.sin(b * 0.42 + 0.6) * Math.cos(b * 0.17)), voice = (b) => loud(b) * (0.55 + 0.4 * Math.sin(b * 0.5 + 1));     // a sound for the screens
for (let i = 0; i < f.count; i++) {
  const [x, y, z, c] = f.P.slice(i * 4, i * 4 + 4), [w, h, d, r] = f.S.slice(i * 4, i * 4 + 4), [band, at, mode] = f.E.slice(i * 4, i * 4 + 3); if (mode > 2.5 || !w) continue;
  let colour = C[c], glow = 0; if (mode === 1) { const v = at < voice(band), m = !v && at < loud(band); colour = v ? C[0] : m ? C[1] : C[5].clone().multiplyScalar(0.55); glow = v || m ? 0.5 : 0; }
  const o = new T.Mesh(new RoundedBoxGeometry(w, h, d, 4, Math.min(r, w / 2, h / 2, d / 2) * 0.999), new T.MeshStandardMaterial({ color: colour, roughness: 0.3, emissive: colour, emissiveIntensity: glow }));
  o.position.set(x, y, z); o.quaternion.fromArray(f.Q, i * 4); o.castShadow = o.receiveShadow = true; art.add(o);
}
if (n === 3) { const o = new T.Mesh(new T.SphereGeometry(5.12, 96, 64), new T.MeshStandardMaterial({ color: C[6], roughness: 0.35 })); o.receiveShadow = true; art.add(o); }
art.rotation.set([0.2, 0.12, 0.08, 0.2][n], [-0.42, 0.42, -0.42, -1.75][n], 0);
const camera = new T.PerspectiveCamera(20, W / H, 1, 100), b = new T.Box3().setFromObject(art), m = b.getCenter(new T.Vector3()), s = b.getSize(new T.Vector3()); camera.position.set(m.x, m.y, Math.max(s.y, (s.x * H) / W) / 2 / Math.tan(0.1745) * 1.03 + s.z / 2); camera.lookAt(m); gl.render(scene, camera); document.title = "done";
