// The logo as an object. render.mjs takes the picture.
import * as T from "three";
const R = 1, r = 0.46, S = 1024, q = new URLSearchParams(location.search), bare = q.has("bare");
const gl = new T.WebGLRenderer({ antialias: true, alpha: true, preserveDrawingBuffer: true }); gl.setPixelRatio(1); gl.setSize(S * 2, S * 2, false); document.body.append(gl.domElement);
gl.toneMapping = T.NeutralToneMapping; gl.toneMappingExposure = 1.12; gl.shadowMap.enabled = true; gl.shadowMap.type = T.VSMShadowMap; gl.setClearColor(0, 0);
const scene = new T.Scene(), room = new T.Scene(), box = (w, h, x, y, z, v) => { const m = new T.Mesh(new T.PlaneGeometry(w, h), new T.MeshBasicMaterial({ color: new T.Color(v, v, v), side: T.DoubleSide })); m.position.set(x, y, z); m.lookAt(0, 0, 0); room.add(m); };
room.background = new T.Color(0.34, 0.4, 0.38); box(10, 5, -2, 9, 5, 4.2); box(2, 9, -9, 1, 5, 3.4); box(2, 8, 9, -1, 4, 1.6); box(12, 3, 0, -8, 3, 0.15);
scene.environment = new T.PMREMGenerator(gl).fromScene(room, 0.04).texture; scene.environmentIntensity = 0.7;
const sun = new T.DirectionalLight(0xffffff, 2.0); sun.position.set(-3, 5, 6); sun.castShadow = true; sun.shadow.mapSize.set(2048, 2048); Object.assign(sun.shadow.camera, { left: -3.4, right: 3.4, top: 3.4, bottom: -3.4, near: 1, far: 16 }); sun.shadow.radius = 9; sun.shadow.blurSamples = 25; scene.add(sun);
const gloss = (c) => new T.MeshPhysicalMaterial({ color: c, roughness: 0.24, clearcoat: 1, clearcoatRoughness: 0.1 }), mint = gloss("#3fe39d"), gold = gloss("#ffa41c"), art = new T.Group(); scene.add(art);
const add = (g, m, x = 0, y = 0, a = 0) => { const o = new T.Mesh(g, m); o.position.set(x, y, r * 0.8); o.rotation.z = a; o.castShadow = true; o.receiveShadow = true; art.add(o); return o; };
const up = 1.36 * R, low = 0.06 * R, path = new (class extends T.Curve { getPoint(t) { const L = up + Math.PI * R + low, s = t * L; if (s < up) return new T.Vector3(-R, up - s, 0); if (s < up + Math.PI * R) { const a = Math.PI + (s - up) / R; return new T.Vector3(Math.cos(a) * R, Math.sin(a) * R, 0); } return new T.Vector3(R, s - up - Math.PI * R, 0); } })();
add(new T.TubeGeometry(path, 300, r, 96), mint); add(new T.SphereGeometry(r, 96, 64), mint, -R, up); add(new T.SphereGeometry(r, 96, 64), mint, R, low); add(new T.CapsuleGeometry(r, 0.36, 48, 96), gold, 1.52, 1.54, -0.42);
art.scale.setScalar(bare ? 1 : 1.1); art.position.set(-0.26 * (bare ? 1 : 1.1), -0.27 * (bare ? 1 : 1.1), 0);
if (!bare) { // the plate
  const a = 2.56, c = 1.18, s = new T.Shape(); s.moveTo(-a + c, -a); s.lineTo(a - c, -a); s.bezierCurveTo(a - c * 0.36, -a, a, -a + c * 0.36, a, -a + c); s.lineTo(a, a - c); s.bezierCurveTo(a, a - c * 0.36, a - c * 0.36, a, a - c, a); s.lineTo(-a + c, a); s.bezierCurveTo(-a + c * 0.36, a, -a, a - c * 0.36, -a, a - c); s.lineTo(-a, -a + c); s.bezierCurveTo(-a, -a + c * 0.36, -a + c * 0.36, -a, -a + c, -a);
  const plate = new T.Mesh(new T.ExtrudeGeometry(s, { depth: 0.3, bevelEnabled: true, bevelSize: 0.09, bevelThickness: 0.09, bevelSegments: 12, curveSegments: 48 }), new T.MeshPhysicalMaterial({ color: "#0c4a3a", roughness: 0.42, clearcoat: 0.6, clearcoatRoughness: 0.3 })); plate.position.z = -0.45; plate.receiveShadow = true; scene.add(plate);
}
const half = bare ? 2.35 : 2.66, camera = new T.OrthographicCamera(-half, half, half, -half, 0.1, 30); camera.position.set(0, 0, 12); camera.lookAt(0, 0, 0); gl.render(scene, camera); document.title = "done";
