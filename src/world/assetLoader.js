// src/world/assetLoader.js — GLB pipeline pre 3D modely (autá, stromy, mobiliár).
// Náhrada primitívov (box/guľa/valec) reálnymi modelmi z public/models/.
//
// Pravidlá (zámerne rovnaké ako pri textúrach a dátach):
//   1) Šesť kandidátskych URL — hra musí nabehnúť z Vite dev, z dist/, z
//      `python3 -m http.server` v koreni, z Pages (koreň repa → /public/…) aj
//      z file://. Absolútna cesta `/models/…` na projektovej Pages stránke 404.
//   2) Chýbajúci model NIKDY nespadne na primitív — vykreslí sa drôtený
//      bounding box presne v cieľových rozmeroch (vidno, čo chýba).
//   3) Model sa normalizuje pri načítaní: stred v XZ na 0, päta na y = 0,
//      výška (alebo dĺžka) presne podľa hitboxu, ktorý už kód používa.
//      Inak by každý slot potreboval vlastné magické škálovanie na mieste.
import * as THREE from 'three';
import { GLTFLoader } from 'three/addons/loaders/GLTFLoader.js';
import { DRACOLoader } from 'three/addons/loaders/DRACOLoader.js';
import { MeshoptDecoder } from 'three/addons/libs/meshopt_decoder.module.js';
import { mergeGeometries } from 'three/addons/utils/BufferGeometryUtils.js';
import { S } from './shared.js';

// ---------- SLOTY ----------
// `height` = cieľová svetová výška po normalizácii (metry).
// `length` = ak je uvedené, škáluje sa podľa najdlhšej osi Z (autá: dĺžka je
// to, čo musí sedieť s kolíznym OBB, výška je len dôsledok).
// `yaw` = otočenie modelu, ak jeho predok nie je na +Z.
export const SLOTS = {
  car:        { file: 'car.glb',        height: 1.45, length: 4.30, yaw: 0 },
  tree:       { file: 'tree.glb',       height: 6.50 },
  streetlamp: { file: 'streetlamp.glb', height: 6.10 },
  bench:      { file: 'bench.glb',      height: 0.86 },
  bin:        { file: 'bin.glb',        height: 0.86 },
};

// Rovnaké poradie ako mapData.js/radio.js — nič iné sa nepoužíva.
const DIRS = ['models/', './models/', '/models/', 'public/models/', './public/models/', '/public/models/'];
const DIRS_ALT = ['assets/models/', './assets/models/', '/assets/models/', 'public/assets/models/', './public/assets/models/', '/public/assets/models/'];

function candidates(file) {
  const out = [];
  for (const d of DIRS) out.push(d + file);
  for (const d of DIRS_ALT) out.push(d + file);
  return out;
}

// ---------- NAČÍTANIE ----------
function makeGltfLoader() {
  const loader = new GLTFLoader();
  // Modely v repozitári sú nekomprimované (gltf-transform bez draco/meshopt),
  // ale dekodéry sú nastavené: ak niekto nahodí komprimovaný .glb, funguje.
  try {
    const draco = new DRACOLoader();
    draco.setDecoderPath('https://unpkg.com/three@0.160.0/examples/jsm/libs/draco/gltf/');
    loader.setDRACOLoader(draco);
  } catch (_e) { /* bez draco dekodéra sa načítajú len nekomprimované modely */ }
  try { loader.setMeshoptDecoder(MeshoptDecoder); } catch (_e) { /* noop */ }
  return loader;
}

async function fetchGlb(loader, file) {
  let lastErr = null;
  for (const url of candidates(file)) {
    try {
      const res = await fetch(url);
      if (!res.ok) continue;
      const buf = await res.arrayBuffer();
      // GLB začína "glTF"; ak server vráti index.html (SPA fallback), parse zlyhá.
      if (buf.byteLength < 20) continue;
      const gltf = await loader.parseAsync(buf, url.slice(0, url.lastIndexOf('/') + 1));
      return gltf;
    } catch (e) { lastErr = e; }
  }
  if (lastErr) console.warn('[MODEL] ' + file + ': ' + lastErr.message);
  return null;
}

// Slová v mene nodu, ktoré určujú diel modelu. Sú to obyčajné stringy, nie
// regulárne výrazy — `tools/leak-check.py` skenuje aj vnútro regex literálov
// a nahlásil by ich ako nedefinované identifikátory (baseline sa nesmie meniť).
const LEAF_WORDS = ['leaf', 'leav', 'list', 'corona', 'canopy'];
const TRUNK_WORDS = ['trunk', 'bark', 'tree', 'stem', 'kmen'];
const WHEEL_WORDS = ['wheel', 'tyre', 'tire', 'kolo', 'rim', 'disk'];

function nameHas(name, words) {
  const s = String(name || '').toLowerCase();
  for (let i = 0; i < words.length; i++) if (s.indexOf(words[i]) >= 0) return true;
  return false;
}

function pickPart(slot, words) {
  for (const p of slot.parts) if (nameHas(p.name, words)) return p;
  return null;
}

// ---------- NORMALIZÁCIA ----------
// Zlúči všetky meshe scény do zoznamu dielov { name, geometry, material }.
// Geometria je už v svetových súradniciach (applyMatrix4), takže relatívne
// pozície dielov (kmeň/koruna, teleso/kolesá) zostávajú zachované.
function collectParts(root) {
  root.updateMatrixWorld(true);
  const parts = [];
  root.traverse((o) => {
    if (!o.isMesh || !o.geometry) return;
    const g = o.geometry.clone();
    g.applyMatrix4(o.matrixWorld);
    if (!g.attributes.uv) g.setAttribute('uv', new THREE.BufferAttribute(new Float32Array(g.attributes.position.count * 2), 2));
    const mat = Array.isArray(o.material) ? o.material[0] : o.material;
    parts.push({ name: o.name || 'part', geometry: g, material: mat });
    o.geometry.dispose?.();
  });
  return parts;
}

function bboxOf(parts) {
  const box = new THREE.Box3();
  for (const p of parts) {
    p.geometry.computeBoundingBox();
    box.union(p.geometry.boundingBox);
  }
  return box;
}

// Škálovanie + usadenie na y = 0 + vycentrovanie v XZ. Diely sa transformujú
// tou istou maticou, takže zostava drží pokope.
function normalize(parts, def) {
  const box = bboxOf(parts);
  const size = box.getSize(new THREE.Vector3());
  if (!isFinite(size.y) || size.y < 1e-6) return { box, scale: 1 };
  const scale = def.length ? def.length / Math.max(size.x, size.z, 1e-6) : def.height / size.y;
  const cx = (box.min.x + box.max.x) / 2;
  const cz = (box.min.z + box.max.z) / 2;
  const m = new THREE.Matrix4()
    .makeTranslation(-cx, -box.min.y, -cz)
    .premultiply(new THREE.Matrix4().makeScale(scale, scale, scale));
  if (def.yaw) m.premultiply(new THREE.Matrix4().makeRotationY(def.yaw));
  for (const p of parts) {
    p.geometry.applyMatrix4(m);
    p.geometry.computeBoundingBox();
    p.geometry.computeBoundingSphere();
  }
  const out = bboxOf(parts);
  return { box: out, scale };
}

function tuneMaterial(mat) {
  if (!mat) return null;
  const m = mat.clone();
  // GlTF PBR má štandardne envMapIntensity 1 — vo svete s PMREM oblohou by
  // mobiliár svietil. Držíme sa profilu zvyšku scény (surface.js).
  m.envMapIntensity = 0.35;
  if (m.map) m.map.anisotropy = 4;
  // Dvojstranné materiály z exportu (listy, sklo) nechajme tak — vypnutie
  // by pri listoch vyzeralo ako diery v korune.
  m.needsUpdate = true;
  return m;
}

// ---------- VEREJNÉ API ----------
export function createAssetLoader() {
  const cache = new Map();   // slot -> { parts, box, ready }
  const loader = makeGltfLoader();

  async function loadSlot(key) {
    const def = SLOTS[key];
    const gltf = await fetchGlb(loader, def.file);
    if (!gltf) return null;
    const parts = collectParts(gltf.scene);
    if (!parts.length) return null;
    const { box } = normalize(parts, def);
    for (const p of parts) p.material = tuneMaterial(p.material);
    const slot = { key, parts, box, ready: true, placeholder: false };
    // Menované diely (strom: leaves/tree; lampa: telo/sklo) — vďaka nim
    // vegetácia nemusí hádať, ktorá geometria je koruna.
    slot.byName = {};
    for (const p of parts) slot.byName[p.name.toLowerCase()] = p;
    // Strom: ktorá geometria je koruna a ktorá kmeň. Robí sa tu, aby vegetation
    // nemusela hádať a aby sa názvy riešili na jednom mieste.
    if (key === 'tree') {
      slot.leaf = pickPart(slot, LEAF_WORDS) || parts[0];
      slot.trunk = pickPart(slot, TRUNK_WORDS.filter((w) => slot.leaf.name.toLowerCase().indexOf(w) < 0)) ||
        parts.find((p) => p !== slot.leaf) || slot.leaf;
    }
    cache.set(key, slot);
    const tris = parts.reduce((n, p) => n + (p.geometry.index ? p.geometry.index.count : p.geometry.attributes.position.count) / 3, 0);
    console.log('[MODEL] ' + def.file + ': ' + parts.length + ' dielov, ' +
      Math.round(tris) + ' trojuholníkov, ' + (Math.round(box.max.y * 100) / 100) + ' m vysoký');
    return slot;
  }

  async function preload(keys) {
    const list = keys || Object.keys(SLOTS);
    const res = await Promise.all(list.map((k) => loadSlot(k).catch(() => null)));
    // Chýbajúci slot = drôtený bounding box, NIKDY primitívny model.
    // (Výnimka: auto má procedurálny loftovaný trup v cars.js — škatulový
    // placeholder by hru rozbil, kým nepríde car.glb.)
    res.forEach((slot, i) => { if (!slot) console.warn('[MODEL] chýba ' + SLOTS[list[i]].file + ' → fallback'); });
    return cache;
  }
  function get(key) { return cache.get(key) || null; }
  function has(key) { const s = cache.get(key); return !!(s && s.ready); }
  // Drôtený bounding box v cieľových rozmeroch — jediný povolený fallback.
  function placeholder(key) {
    const def = SLOTS[key] || { height: 1 };
    const size = new THREE.Vector3(def.length ? def.length * 0.45 : 1, def.height, def.length ? def.length : 1);
    const g = new THREE.Group();
    const box = new THREE.BoxGeometry(size.x, size.y, size.z);
    box.translate(0, size.y / 2, 0);
    const line = new THREE.LineSegments(new THREE.EdgesGeometry(box),
      new THREE.LineBasicMaterial({ color: 0xff2f6d }));
    box.dispose();
    g.add(line);
    g.userData.placeholder = true;
    return g;
  }
  // Metódy sú pomenované funkcie (nie skratky v objektovom literáli):
  // leak-check skenuje aj kľúče literálov a hlásil by ich ako nedefinované.
  return { slots: cache, preload: preload, get: get, has: has, placeholder: placeholder };
}

// ---------- JEDINÁČIK ----------
// Modul drží jednu inštanciu (ako S), lebo modely sú stav, nie konfigurácia:
// main.js ich načíta raz a všetky buildery ich už len čítajú cez S.MODELS.
export const assetLoader = createAssetLoader();

export function preloadModels() {
  return assetLoader.preload().then(function () {
    S.MODELS = assetLoader;
    return assetLoader;
  });
}

// ---------- INŠTANCOVANIE ----------
// Jeden InstancedMesh na diel modelu (strom = 2: kmeň + koruna) — draw calls
// nezávisia od počtu kusov. `list` = [{ x, y, z, rot, s }] alebo
// [{ x, y, z, rot, sx, sy, sz }].
export function instanceSlot(slot, list, opts) {
  const o = opts || {};
  const g = new THREE.Group();
  if (!slot || !list.length) return g;
  const M = new THREE.Matrix4(), Q = new THREE.Quaternion(), E = new THREE.Euler(),
        P = new THREE.Vector3(), SV = new THREE.Vector3();
  for (const part of slot.parts) {
    const im = new THREE.InstancedMesh(part.geometry, o.materialFor ? o.materialFor(part) : part.material, list.length);
    for (let i = 0; i < list.length; i++) {
      const t = list[i];
      E.set(0, t.rot || 0, 0); Q.setFromEuler(E);
      P.set(t.x, t.y || 0, t.z);
      const s = t.s === undefined ? 1 : t.s;
      SV.set(t.sx === undefined ? s : t.sx, t.sy === undefined ? s : t.sy, t.sz === undefined ? s : t.sz);
      M.compose(P, Q, SV);
      im.setMatrixAt(i, M);
    }
    im.instanceMatrix.needsUpdate = true;
    im.castShadow = o.castShadow !== false;
    im.receiveShadow = true;
    im.computeBoundingSphere?.();
    im.updateMatrix();
    im.matrixAutoUpdate = false;
    g.add(im);
  }
  return g;
}

// ---------- AUTO: ROZPOZNANIE KOLIES ----------
// Nájde nody s menom wheel/tyre/tire/kolo, zoradí ich do 4 rohov podľa
// znamienka X/Z a vráti { body:[parts], wheels:[{ parts, front, x, z }] }.
export function splitCarWheels(parts) {
  const isWheel = (n) => nameHas(n, WHEEL_WORDS);
  const wheels = [];
  const body = [];
  for (const p of parts) {
    if (!isWheel(p.name)) { body.push(p); continue; }
    p.geometry.computeBoundingBox();
    const c = p.geometry.boundingBox.getCenter(new THREE.Vector3());
    let w = wheels.find((x) => Math.sign(x.x) === Math.sign(c.x) && Math.sign(x.z) === Math.sign(c.z));
    if (!w) { w = { x: c.x, z: c.z, front: c.z > 0, parts: [] }; wheels.push(w); }
    w.parts.push(p);
  }
  return { body, wheels };
}

// Zlúči diely do jednej geometrie (multi-material by inak znamenal DC na diel).
// Používa sa, keď model nemá menované časti a stačí mu jedna textúra.
export function mergeParts(parts) {
  const geos = parts.map((p) => p.geometry);
  if (geos.length === 1) return geos[0];
  const merged = mergeGeometries(geos, false);
  return merged || geos[0];
}
