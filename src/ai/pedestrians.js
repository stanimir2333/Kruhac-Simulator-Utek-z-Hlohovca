import * as THREE from 'three';
import { RoundedBoxGeometry } from 'three/addons/geometries/RoundedBoxGeometry.js';
import { mergeGeometries } from 'three/addons/utils/BufferGeometryUtils.js';
import { S } from '../world/shared.js';
import { getTerrainHeight } from '../world/height.js';
import { gridQuery, GQ_MAX } from '../world/ground.js';

const PED_COUNT = S.LOW_END ? 20 : 46;
const RELOCATE_D2 = 280 * 280;
const FLEE_RADIUS = 68;
const VEHICLE_KNOCKDOWN_RADIUS2 = 1.35 * 1.35;
const PED_GQ = new Int32Array(GQ_MAX);

const SHIRTS = [0x2b4c7e, 0x7e2b2b, 0x3f6b3a, 0x6b5b3a, 0x444444, 0x8a6d3b, 0x294f52, 0x6d3f72, 0xb0b0aa];
const PANTS = [0x25324a, 0x1f1f22, 0x3b3328, 0x2f3a2f, 0x4a3a2a, 0x333842];
const SKINS = [0xe6b98f, 0xd6a06f, 0xbd8359, 0x8f5f3f, 0xf1c7a5];
const HAIRS = [0x1b1511, 0x2b1c12, 0x4a3020, 0x6b4b2a, 0x191919];
const EYES = [0x241a12, 0x1b2a33, 0x2c3a29, 0x33241a];
const SHOES = [0x1d1d20, 0x2b2320, 0x33302a, 0x14161a];

// ---------- KOSTRA (metry) ----------
// Celý model je jeden zdieľaný instancovaný set; každý diel sa skladá maticou
// z "body" matice chodca, takže končatiny majú skutočné kĺby (koleno, lakeť)
// a dajú sa animovať aj pri páde. Predtým boli nohy aj ruky jedným kapsuľovým
// kusom bez kolena/lakťa — odtiaľ "gumový" vzhľad.
const HIP_Y = 0.90;        // výška bedrového kĺbu
const HIP_X = 0.088;       // polovica rozchodu nôh
const THIGH_LEN = 0.42;
const SHIN_LEN = 0.37;
const SHOULDER_Y = 1.40;
const SHOULDER_X = 0.172;
const NECK_Y = 1.525;      // pivot hlavy (hore pozerá krkom)
const UPPER_ARM = 0.30;
const FORE_ARM = 0.285;
const HALF_PI = Math.PI / 2;
// Hranice LOD animácie (druhá mocnina vzdialenosti od hráča).
const LOD_NEAR2 = 55 * 55;
const LOD_MID2 = 130 * 130;
const LOD_FAR2 = 120 * 120;   // za týmto sa chodec kreslí ako jedna silueta

// ---------- DIELY ----------
// Trup: lathe s elipsovitým prierezom (hrudník širší než pás, mierne zúžený
// chrbát). Kruhový valec z pôvodnej verzie vyzeral ako panák.
const torsoGeo = new THREE.LatheGeometry([
  new THREE.Vector2(0.120, -0.30),
  new THREE.Vector2(0.145, -0.24),
  new THREE.Vector2(0.158, -0.12),
  new THREE.Vector2(0.180, 0.00),
  new THREE.Vector2(0.196, 0.12),
  new THREE.Vector2(0.198, 0.20),
  new THREE.Vector2(0.184, 0.255),
  new THREE.Vector2(0.146, 0.295),
  new THREE.Vector2(0.095, 0.315),
], 14);
torsoGeo.scale(0.84, 1, 0.62);
const pelvisGeo = new THREE.CylinderGeometry(0.145, 0.152, 0.22, 14);
pelvisGeo.scale(1, 1, 0.68);
const beltGeo = new THREE.CylinderGeometry(0.156, 0.156, 0.05, 14);
beltGeo.scale(1, 1, 0.68);
const neckGeo = new THREE.CylinderGeometry(0.056, 0.064, 0.145, 10);
const headGeo = new THREE.SphereGeometry(0.098, 14, 10);
headGeo.scale(1, 1.12, 1.06);
const hairGeo = new THREE.SphereGeometry(0.102, 12, 7, 0, Math.PI * 2, 0, Math.PI * 0.44);
const eyeGeo = new THREE.SphereGeometry(0.0135, 6, 5);
// Uši a nos s rovnakou farbou aj transformom ako hlava → zliate do jednej
// geometrie (jedna matica, jeden draw call menej na diel). Offsety sú už
// prepečené voči stredu hlavy (hlava je v _mH posunutá o +0,05).
const headParts = [headGeo];
for (const sgn of [-1, 1]) {
  const ear = new THREE.SphereGeometry(0.021, 6, 4);
  ear.scale(0.75, 1, 1.3);
  ear.translate(sgn * 0.092, -0.017, -0.004);
  headParts.push(ear);
}
const nose = new THREE.ConeGeometry(0.019, 0.052, 6);
nose.rotateX(HALF_PI * 0.82);
nose.translate(0, -0.015, 0.096);
headParts.push(nose);
const headMergedGeo = mergeGeometries(headParts);
for (const gp of headParts) gp.dispose();
const deltGeo = new THREE.SphereGeometry(0.062, 9, 7);
deltGeo.scale(1, 0.9, 1);
const upperArmGeo = new THREE.CapsuleGeometry(0.050, 0.20, 3, 8);
upperArmGeo.translate(0, -0.15, 0);
// Predlaktie a holeň začínajú pár cm NAD kĺbom (prekryv do nadradeného dielu),
// inak pri ohnutom kolene/lakti presvitá klin medzi dvoma kapsulami.
const foreArmGeo = new THREE.CapsuleGeometry(0.044, 0.21, 3, 8);
foreArmGeo.translate(0, -0.138, 0);
const handGeo = new THREE.SphereGeometry(0.048, 7, 6);
handGeo.scale(0.85, 1.1, 0.7);
const thighGeo = new THREE.CapsuleGeometry(0.068, 0.28, 3, 8);
thighGeo.translate(0, -0.208, 0);
const shinGeo = new THREE.CapsuleGeometry(0.056, 0.28, 3, 8);
shinGeo.translate(0, -0.175, 0);
const shoeGeo = new RoundedBoxGeometry(0.105, 0.10, 0.255, 1, 0.035);
shoeGeo.translate(0, -0.055, 0.05);

// Zoznam dielov: [kľúč, geometria, inštancií na chodca]
const PARTS = [
  ['torso', torsoGeo, 1],
  ['pelvis', pelvisGeo, 1],
  ['belt', beltGeo, 1],
  ['neck', neckGeo, 1],
  ['head', headMergedGeo, 1],
  ['hair', hairGeo, 1],
  ['eyes', eyeGeo, 2],
  ['delt', deltGeo, 2],
  ['armUpper', upperArmGeo, 2],
  ['armLower', foreArmGeo, 2],
  ['hand', handGeo, 2],
  ['thigh', thighGeo, 2],
  ['shin', shinGeo, 2],
  ['shoe', shoeGeo, 2],
];
const SHADOW_PARTS = new Set(['torso', 'head', 'thigh', 'shin', 'armUpper']);

// ---------- LOD: vzdialená silueta ----------
// Jeden zliaty mesh s hrubými segmentmi (8/6 namiesto 16/18). Za 120 m z neho
// ostane pár pixelov, takže kĺby a animácia nemajú zmysel — šetrí to 13 draw
// callov a celý blok skladania matíc na chodca.
function buildFarBodyGeo() {
  const parts = [];
  const _q = new THREE.Quaternion();
  const _e = new THREE.Euler();
  const _v = new THREE.Vector3();
  const _one = new THREE.Vector3(1, 1, 1);
  const M = (tx, ty, tz, rx = 0, ry = 0, rz = 0) => new THREE.Matrix4()
    .compose(_v.set(tx, ty, tz), _q.setFromEuler(_e.set(rx, ry, rz, 'XYZ')), _one);
  const put = (geo, m) => {
    const g = geo.clone();
    g.applyMatrix4(m);
    parts.push(g);
    geo.dispose();
  };
  // trup, panva, hlava
  put(new THREE.CylinderGeometry(0.168, 0.135, 0.62, 8), M(0, 1.155, 0));
  put(new THREE.CylinderGeometry(0.148, 0.152, 0.24, 8), M(0, 0.895, 0));
  put(new THREE.SphereGeometry(0.10, 8, 6), M(0, NECK_Y + 0.05, 0));
  for (const sgn of [-1, 1]) {
    const sh = M(sgn * SHOULDER_X, SHOULDER_Y, 0, 0, 0, sgn * 0.09);
    put(new THREE.CapsuleGeometry(0.055, 0.52, 2, 6), sh.clone().multiply(M(0, -0.27, 0)));
    const hip = M(sgn * HIP_X, HIP_Y, 0, 0, 0, sgn * 0.02);
    put(new THREE.CapsuleGeometry(0.072, 0.76, 2, 6), hip.clone().multiply(M(0, -0.40, 0)));
    put(new THREE.BoxGeometry(0.10, 0.09, 0.25), hip.clone().multiply(M(0, -0.80, 0.05)));
  }
  const geo = mergeGeometries(parts);
  for (const g of parts) g.dispose();
  return geo;
}
const farBodyGeo = buildFarBodyGeo();

let seed = 73129;
function rnd() {
  seed = (seed * 1103515245 + 12345) & 0x7fffffff;
  return seed / 0x7fffffff;
}

function pointOnRoad(R, t, out) {
  if (!R || R.n < 2) return false;
  let s = out.seg | 0;
  if (s < 0) s = 0; else if (s > R.n - 2) s = R.n - 2;
  while (s < R.n - 2 && t > R.cum[s + 1]) s++;
  while (s > 0 && t < R.cum[s]) s--;
  const x0 = R.pts[s * 2], z0 = R.pts[s * 2 + 1];
  const x1 = R.pts[s * 2 + 2], z1 = R.pts[s * 2 + 3];
  let dx = x1 - x0, dz = z1 - z0;
  const len = Math.sqrt(dx * dx + dz * dz) || 1;
  dx /= len; dz /= len;
  const f = Math.max(0, Math.min(1, (t - R.cum[s]) / len));
  out.seg = s;
  out.cx = x0 + dx * len * f;
  out.cz = z0 + dz * len * f;
  out.dx = dx;
  out.dz = dz;
  out.h = Math.atan2(dx, dz);
  return true;
}

function insideBuilding(x, z) {
  const n = gridQuery(S.BGRID, x, z, 1, PED_GQ);
  for (let i = 0; i < n; i++) {
    const b = PED_GQ[i];
    const dx = x - S.BX.x[b], dz = z - S.BX.z[b];
    const c = Math.cos(S.BX.rot[b]), s = Math.sin(S.BX.rot[b]);
    const lf = dx * s + dz * c;
    const lr = -dx * c + dz * s;
    if (Math.abs(lf) < S.BX.hl[b] + 0.35 && Math.abs(lr) < S.BX.hw[b] + 0.35) return true;
  }
  return false;
}

export function createPedestrianSystem(opts = {}) {
  const scene = opts.scene || S.scene;
  const count = opts.count ?? PED_COUNT;
  const peds = [];
  let meshes = null;
  const _col = new THREE.Color();
  const _pt = { seg: 0, cx: 0, cz: 0, dx: 0, dz: 0, h: 0 };
  const _ray = { hit: false, index: -1, dist: 0, x: 0, y: 0, z: 0 };

  // Matice: skladanie kĺbov bez Object3D hierarchie (46 chodcov × 16 dielov).
  const _q = new THREE.Quaternion();
  const _e = new THREE.Euler();
  const _v = new THREE.Vector3();
  const _vs = new THREE.Vector3();
  const _body = new THREE.Matrix4();
  const _mA = new THREE.Matrix4();
  const _mB = new THREE.Matrix4();
  const _mC = new THREE.Matrix4();
  const _mH = new THREE.Matrix4();
  const _tmpM = new THREE.Matrix4();
  let drewNear = false;   // zapísal sa v tomto snímku detail aspoň raz?
  let drewFar = false;    // …alebo silueta?

  // Bez Quaternion.compose: rotácia priamo z Eulera + pozícia. Na kĺbových
  // maticiach (16 dielov × 46 chodcov × 60 fps) je to citeľne lacnejšie ako
  // setFromEuler + compose(scale 1).
  function local(out, tx, ty, tz, rx, ry, rz) {
    out.makeRotationFromEuler(_e.set(rx, ry, rz, 'XYZ'));
    out.setPosition(tx, ty, tz);
    return out;
  }
  function child(out, parent, tx, ty, tz, rx, ry, rz) {
    local(_tmpM, tx, ty, tz, rx, ry, rz);
    out.multiplyMatrices(parent, _tmpM);
    return out;
  }
  function bodyMatrix(x, y, z, pitch, yaw, roll, sx, sy, sz) {
    _q.setFromEuler(_e.set(pitch, yaw, roll, 'YXZ'));
    _body.compose(_v.set(x, y, z), _q, _vs.set(sx, sy, sz));
  }

  const mat = new THREE.MeshStandardMaterial({ color: 0xffffff, roughness: 0.82, metalness: 0.02 });

  function buildMeshes() {
    if (!scene) return;
    meshes = {};
    for (const [key, geo, mult] of PARTS) {
      const m = new THREE.InstancedMesh(geo, mat, count * mult);
      m.instanceMatrix.setUsage(THREE.DynamicDrawUsage);
      m.frustumCulled = false;
      m.castShadow = SHADOW_PARTS.has(key);
      scene.add(m);
      meshes[key] = m;
      hideInstance(m, 0, m.count);
      // Prázdna inštancia musí mať aj farbu, inak instanceColor neexistuje.
      for (let i = 0; i < m.count; i++) m.setColorAt(i, _col.setHex(0xffffff));
      m.instanceMatrix.needsUpdate = true;
      m.count = 0;   // naplní až LOD slot priradenie
    }
    // Vzdialená silueta: 1 draw call namiesto 14 dielov.
    const far = new THREE.InstancedMesh(farBodyGeo, mat, count);
    far.instanceMatrix.setUsage(THREE.DynamicDrawUsage);
    far.frustumCulled = false;
    far.count = 0;
    scene.add(far);
    meshes.far = far;
    for (let i = 0; i < count; i++) far.setColorAt(i, _col.setHex(0xffffff));
    hideInstance(far, 0, count);
    far.instanceMatrix.needsUpdate = true;
  }

  // ---------- LOD SLOTY ----------
  // Detailné mesh-e aj silueta majú vlastný kompaktný rozsah inštancií
  // (`mesh.count`), takže vzdialení chodci v detailných mesh-och vôbec nie sú —
  // inak by sa kreslili prázdne sloty a LOD by neušetril ani draw calls, ani
  // vrcholy. Slot sa prideľuje len pri prechode medzi pásmami.
  const nearSlotOf = new Int32Array(count).fill(-1);
  const nearFree = [];
  let nearTop = 0;
  const farSlotOf = new Int32Array(count).fill(-1);
  const farFree = [];
  let farTop = 0;
  let colorsDirty = false;

  function acquireNear(pi) {
    const s = nearFree.length ? nearFree.pop() : nearTop++;
    nearSlotOf[pi] = s;
    setColors(s, peds[pi]);
    colorsDirty = true;
    return s;
  }

  function releaseNear(pi) {
    const s = nearSlotOf[pi];
    if (s < 0) return;
    nearSlotOf[pi] = -1;
    for (const [key, , mult] of PARTS) hideInstance(meshes[key], s * mult, s * mult + mult);
    nearFree.push(s);
    drewNear = true;
  }

  function acquireFar(pi) {
    const s = farFree.length ? farFree.pop() : farTop++;
    farSlotOf[pi] = s;
    meshes.far.setColorAt(s, _col.setHex(SHIRTS[peds[pi].shirt % SHIRTS.length]));
    meshes.far.instanceColor.needsUpdate = true;
    return s;
  }

  function releaseFar(pi) {
    const s = farSlotOf[pi];
    if (s < 0) return;
    farSlotOf[pi] = -1;
    hideInstance(meshes.far, s, s + 1);
    farFree.push(s);
    drewFar = true;
  }

  function hideInstance(m, from, to) {
    _tmpM.makeScale(0, 0, 0);
    _tmpM.setPosition(0, -999, 0);
    for (let i = from; i < to; i++) m.setMatrixAt(i, _tmpM);
  }

  function setColors(i, p) {
    if (!meshes) return;
    const shirt = SHIRTS[p.shirt % SHIRTS.length];
    const pants = PANTS[p.pants % PANTS.length];
    const skin = SKINS[p.skin % SKINS.length];
    _col.setHex(shirt);
    meshes.torso.setColorAt(i, _col);
    meshes.delt.setColorAt(i * 2, _col);
    meshes.delt.setColorAt(i * 2 + 1, _col);
    meshes.armUpper.setColorAt(i * 2, _col);
    meshes.armUpper.setColorAt(i * 2 + 1, _col);
    _col.setHex(p.sleeves ? shirt : skin);
    meshes.armLower.setColorAt(i * 2, _col);
    meshes.armLower.setColorAt(i * 2 + 1, _col);
    _col.setHex(pants);
    meshes.pelvis.setColorAt(i, _col);
    meshes.thigh.setColorAt(i * 2, _col);
    meshes.thigh.setColorAt(i * 2 + 1, _col);
    _col.setHex(p.shorts ? skin : pants);
    meshes.shin.setColorAt(i * 2, _col);
    meshes.shin.setColorAt(i * 2 + 1, _col);
    _col.setHex(0x2a2823);
    meshes.belt.setColorAt(i, _col);
    _col.setHex(SHOES[p.shoe % SHOES.length]);
    meshes.shoe.setColorAt(i * 2, _col);
    meshes.shoe.setColorAt(i * 2 + 1, _col);
    _col.setHex(skin);
    meshes.neck.setColorAt(i, _col);
    meshes.head.setColorAt(i, _col);
    meshes.hand.setColorAt(i * 2, _col);
    meshes.hand.setColorAt(i * 2 + 1, _col);
    _col.setHex(HAIRS[p.hair % HAIRS.length]);
    meshes.hair.setColorAt(i, _col);
    _col.setHex(EYES[p.eye % EYES.length]);
    meshes.eyes.setColorAt(i * 2, _col);
    meshes.eyes.setColorAt(i * 2 + 1, _col);
  }

  function newPed(i, px, pz) {
    const p = {
      i, x: 0, y: 0, z: 0, h: 0, fx: 0, fz: 1,
      road: -1, t: 0, seg: 0, dir: 1, side: 1, off: 1,
      speed: 0, baseSpeed: 1.05 + rnd() * 0.65,
      gait: rnd() * 6.28, waitT: rnd() * 2.5, clock: rnd() * 20,
      walkBlend: 0,
      mode: 'walk', fleeT: 0, hp: 100, downT: 0, hidden: true,
      animTick: (rnd() * 4) | 0,
      fallT: 0, fallDur: 0.5, downYaw: 0, downRoll: 0, downSpin: 0,
      headTurn: 0, armSpread: 1, legSpread: 0.2,
      slide: 0, slideX: 0, slideZ: 1, hopH: 0,
      shirt: (rnd() * 100) | 0, pants: (rnd() * 100) | 0,
      skin: (rnd() * 100) | 0, hair: (rnd() * 100) | 0,
      eye: (rnd() * 100) | 0, shoe: (rnd() * 100) | 0,
      sleeves: rnd() < 0.45, shorts: rnd() < 0.18,
      sx: 0.95 + rnd() * 0.10, sy: 0.94 + rnd() * 0.12,
      hairScale: 0.92 + rnd() * 0.26, seedPhase: rnd() * 6.28,
    };
    peds.push(p);
    spawn(p, px, pz, true);
    setColors(i, p);
    return p;
  }

  function spawn(p, px, pz, first) {
    const roads = S.townRoads;
    if (!roads.length) { p.hidden = true; return false; }
    let chosen = -1, tg = 0, sg = 1;
    let best = 1e18, bestRoad = -1, bestT = 0, bestSide = 1;
    const tries = first ? 28 : 18;
    for (let k = 0; k < tries; k++) {
      const ri = (rnd() * roads.length) | 0;
      const R = roads[ri];
      if (!R || R.n < 2 || R.len < 6) continue;
      sg = rnd() < 0.5 ? -1 : 1;
      tg = 0.5 + rnd() * (R.len - 1);
      _pt.seg = 0;
      if (!pointOnRoad(R, tg, _pt)) continue;
      const off = R.hw + 1.0 + rnd() * 1.2;
      const h = _pt.h;
      const x = _pt.cx + (-Math.cos(h)) * off * sg;
      const z = _pt.cz + Math.sin(h) * off * sg;
      const dx = x - px, dz = z - pz;
      const d2 = dx * dx + dz * dz;
      if (first ? d2 > 180 * 180 : d2 > 240 * 240) continue;
      if (insideBuilding(x, z)) continue;
      chosen = ri; p.t = tg; p.dir = rnd() < 0.5 ? -1 : 1;
      break;
    }
    if (chosen < 0) {
      for (let k = 0; k < roads.length; k++) {
        const R = roads[(p.i * 17 + k * 13) % roads.length];
        if (!R || R.n < 2 || R.len < 6) continue;
        const ri = (p.i * 17 + k * 13) % roads.length;
        const t = 0.5 + rnd() * (R.len - 1);
        _pt.seg = 0;
        if (!pointOnRoad(R, t, _pt)) continue;
        const off = R.hw + 1.0 + rnd() * 1.2;
        const h = _pt.h;
        const x = _pt.cx + (-Math.cos(h)) * off * sg;
        const z = _pt.cz + Math.sin(h) * off * sg;
        const dx = x - px, dz = z - pz;
        const d2 = dx * dx + dz * dz;
        if (d2 < best) {
          best = d2; bestRoad = ri; bestT = t; bestSide = sg;
        }
      }
      if (bestRoad < 0) { p.hidden = true; return false; }
      chosen = bestRoad; p.t = bestT; sg = bestSide;
    }
    p.road = chosen;
    p.side = sg;
    p.seg = 0;
    p.mode = 'walk';
    p.fleeT = 0;
    p.hp = 100;
    p.downT = 0;
    p.fallT = 0;
    p.slide = 0;
    p.hopH = 0;
    p.walkBlend = 0;
    p.hidden = false;
    p.off = S.townRoads[chosen].hw + 1.0 + rnd() * 1.2;
    return placePed(p);
  }

  function placePed(p) {
    const R = S.townRoads[p.road];
    if (!R) return false;
    _pt.seg = p.seg;
    if (!pointOnRoad(R, p.t, _pt)) return false;
    p.seg = _pt.seg;
    p.fx = _pt.dx; p.fz = _pt.dz;
    const h = Math.atan2(_pt.dx * p.dir, _pt.dz * p.dir);
    p.h = h;
    p.x = _pt.cx + (-Math.cos(h)) * p.off * p.side;
    p.z = _pt.cz + Math.sin(h) * p.off * p.side;
    p.y = getTerrainHeight(p.x, p.z) + 0.03;
    return true;
  }

  function alert(sx, sz, radius = FLEE_RADIUS) {
    const r2 = radius * radius;
    for (let i = 0; i < peds.length; i++) {
      const p = peds[i];
      if (p.hidden || p.mode === 'down' || p.mode === 'flee') continue;
      const dx = p.x - sx, dz = p.z - sz;
      if (dx * dx + dz * dz > r2) continue;
      p.mode = 'flee';
      p.fleeT = 4.0 + rnd() * 3.5;
      p.dir = (p.fx * dx + p.fz * dz) >= 0 ? 1 : -1;
    }
  }

  // Zvalenie: telo sa otáča okolo pätového pivotu (pitch +90°), takže hlava
  // letí v smere zásahu; potom sa šmýka po zemi. Odporúčaný `speed` (m/s) určí
  // dĺžku šmyku aj výšku nadhodu — pri aute to vyzerá ako zrazenie, pri guli
  // ako pád na mieste.
  function knockDown(p, awayX, awayZ, respawnMin, respawnRange, speed = 2.2) {
    const len = Math.sqrt(awayX * awayX + awayZ * awayZ);
    const dx = len > 1e-4 ? awayX / len : Math.sin(p.h);
    const dz = len > 1e-4 ? awayZ / len : Math.cos(p.h);
    p.x += dx * 0.35;
    p.z += dz * 0.35;
    p.y = getTerrainHeight(p.x, p.z) + 0.03;
    p.mode = 'down';
    p.fleeT = 0;
    p.downT = respawnMin + rnd() * respawnRange;
    p.speed = 0;
    p.walkBlend = 0;
    // Pád: smerom od zásahu, s malým bočným odvalením a náhodným švihom.
    p.downYaw = Math.atan2(dx, dz);
    p.downRoll = (rnd() - 0.5) * 0.5;
    p.downSpin = (rnd() - 0.5) * 0.9;
    p.headTurn = (rnd() - 0.5) * 2.0;
    p.armSpread = 0.65 + rnd() * 0.7;
    p.legSpread = 0.10 + rnd() * 0.30;
    p.fallT = 0;
    p.fallDur = 0.42 + rnd() * 0.18;
    p.slide = Math.min(9, Math.max(1.2, speed * 0.7)) * (0.75 + rnd() * 0.5);
    p.slideX = dx;
    p.slideZ = dz;
    p.hopH = Math.min(0.55, 0.10 + speed * 0.055) * (0.8 + rnd() * 0.5);
  }

  function damage(index, dmg, sx, sz) {
    const p = peds[index];
    if (!p || p.hidden || p.mode === 'down') return false;
    p.hp -= dmg;
    alert(sx ?? p.x, sz ?? p.z, 80);
    if (p.hp <= 0) {
      knockDown(p, p.x - (sx ?? p.x), p.z - (sz ?? p.z), 8, 5, 2.4);
      return true;
    }
    p.mode = 'flee';
    p.fleeT = Math.max(p.fleeT, 3.5);
    return false;
  }

  function reactToVehicle(p, vehicle) {
    if (!vehicle || vehicle.hidden || p.hidden || p.mode === 'down') return;
    const sx = Number.isFinite(vehicle.prevX) ? vehicle.prevX : vehicle.x;
    const sz = Number.isFinite(vehicle.prevZ) ? vehicle.prevZ : vehicle.z;
    const dx = vehicle.x - sx, dz = vehicle.z - sz;
    const len2 = dx * dx + dz * dz;
    const speed = Math.sqrt((vehicle.vx || 0) ** 2 + (vehicle.vz || 0) ** 2);
    const t = len2 > 1e-6
      ? Math.max(0, Math.min(1, ((p.x - sx) * dx + (p.z - sz) * dz) / len2)) : 1;
    const nearX = sx + dx * t, nearZ = sz + dz * t;
    const awayX = p.x - nearX, awayZ = p.z - nearZ;
    const d2 = awayX * awayX + awayZ * awayZ;
    if (d2 <= VEHICLE_KNOCKDOWN_RADIUS2 && speed > 1.5) {
      const sp = vehicle.speedAbs ?? speed;
      knockDown(p, awayX, awayZ, 3.5, 2.5, Math.max(2.5, Math.min(16, sp)));
      return;
    }
    const alertRadius = 7 + Math.min(14, speed * 0.45);
    if (d2 < alertRadius * alertRadius && p.mode === 'walk') {
      p.mode = 'flee';
      p.fleeT = Math.max(p.fleeT, 2.5 + Math.min(2, speed * 0.12));
      p.dir = (p.fx * awayX + p.fz * awayZ) >= 0 ? 1 : -1;
    }
  }

  function raySphere(ox, oy, oz, dx, dy, dz, cx, cy, cz, r) {
    const lx = ox - cx, ly = oy - cy, lz = oz - cz;
    const b = lx * dx + ly * dy + lz * dz;
    const c = lx * lx + ly * ly + lz * lz - r * r;
    const disc = b * b - c;
    if (disc < 0) return -1;
    const sq = Math.sqrt(disc);
    let t = -b - sq;
    if (t < 0) t = -b + sq;
    return t >= 0 ? t : -1;
  }

  function raycast(ox, oy, oz, dx, dy, dz, maxDist, out = _ray) {
    let best = maxDist, bi = -1;
    for (let i = 0; i < peds.length; i++) {
      const p = peds[i];
      if (p.hidden || p.mode === 'down') continue;
      const t1 = raySphere(ox, oy, oz, dx, dy, dz, p.x, p.y + 0.55, p.z, 0.30);
      if (t1 >= 0 && t1 < best) { best = t1; bi = i; }
      const t2 = raySphere(ox, oy, oz, dx, dy, dz, p.x, p.y + 1.55 * p.sy, p.z, 0.23);
      if (t2 >= 0 && t2 < best) { best = t2; bi = i; }
    }
    out.hit = bi >= 0;
    out.index = bi;
    out.dist = best;
    out.x = ox + dx * best;
    out.y = oy + dy * best;
    out.z = oz + dz * best;
    return out;
  }

  // ---------- KRESLENIE STOJACEHO CHODCA ----------
  function drawStanding(p, i) {
    const w = p.walkBlend;
    const run = p.mode === 'flee' ? 1 : 0;
    const s = Math.sin(p.gait);
    const amp = (0.52 + run * 0.28) * w;
    const bob = Math.abs(Math.cos(p.gait)) * (0.012 + run * 0.026) * w;
    const lean = (0.02 + run * 0.13) * w;
    const yawSway = s * 0.05 * w;
    const roll = s * 0.028 * w;
    const idle = (1 - w) * Math.sin(p.clock * 0.8 + p.seedPhase);

    bodyMatrix(p.x, p.y + bob, p.z, lean, p.h, roll, p.sx, p.sy, p.sx);

    // Trup a panva
    child(_mA, _body, 0, 1.155, 0, 0, yawSway, roll);
    meshes.torso.setMatrixAt(i, _mA);
    child(_mA, _body, 0, 0.90, 0, 0, 0, -roll * 0.5);
    meshes.pelvis.setMatrixAt(i, _mA);
    child(_mA, _body, 0, 0.985, 0, 0, 0, -roll * 0.5);
    meshes.belt.setMatrixAt(i, _mA);
    child(_mA, _body, 0, 1.50, 0, 0, 0, 0);
    meshes.neck.setMatrixAt(i, _mA);

    // Hlava: mierne priklonenie, pri chôdzi sa kýve proti trupu.
    const headYaw = -yawSway * 0.8 + idle * 0.35 + Math.sin(p.clock * 0.31 + p.seedPhase) * 0.08;
    child(_mH, _body, 0, NECK_Y, 0, -lean * 0.4 + Math.sin(p.gait * 2) * 0.015 * w, headYaw, 0);
    child(_mA, _mH, 0, 0.050, 0, 0, 0, 0);
    meshes.head.setMatrixAt(i, _mA);
    child(_mA, _mH, 0, 0.057, -0.004, 0, 0, 0);
    _mA.scale(_vs.set(p.hairScale, p.hairScale, p.hairScale));
    meshes.hair.setMatrixAt(i, _mA);
    for (let k = 0; k < 2; k++) {
      const sgn = k === 0 ? -1 : 1;
      child(_mA, _mH, sgn * 0.035, 0.060, 0.086, 0, 0, 0);
      meshes.eyes.setMatrixAt(i * 2 + k, _mA);
    }

    for (let k = 0; k < 2; k++) {
      const sgn = k === 0 ? -1 : 1;
      const ph = k === 0 ? s : -s;

      // Rameno → lakeť → dlaň
      const armX = ph * amp * 0.85 + (1 - w) * 0.04;
      const armZ = sgn * (0.085 + run * 0.06 + idle * 0.02);
      child(_mA, _body, sgn * SHOULDER_X, SHOULDER_Y, 0, armX, 0, armZ);
      meshes.armUpper.setMatrixAt(i * 2 + k, _mA);
      child(_mC, _body, sgn * 0.152, SHOULDER_Y + 0.005, 0, armX * 0.75, 0, armZ * 0.6);
      meshes.delt.setMatrixAt(i * 2 + k, _mC);
      const elbow = -(0.22 + Math.max(0, ph) * 0.5 * w + run * 0.55 + idle * 0.05);
      child(_mB, _mA, 0, -UPPER_ARM, 0, elbow, 0, 0);
      meshes.armLower.setMatrixAt(i * 2 + k, _mB);
      child(_mC, _mB, 0, -FORE_ARM, 0, 0, 0, 0);
      meshes.hand.setMatrixAt(i * 2 + k, _mC);

      // Bedro → koleno → členok
      const thighX = ph * amp;
      const knee = 0.05 + Math.max(0, -ph) * (0.95 + run * 0.25) * w;
      const footX = -(thighX + knee) * 0.85;
      child(_mA, _body, sgn * HIP_X, HIP_Y, 0, thighX, 0, sgn * 0.018);
      meshes.thigh.setMatrixAt(i * 2 + k, _mA);
      child(_mB, _mA, 0, -THIGH_LEN, 0, knee, 0, 0);
      meshes.shin.setMatrixAt(i * 2 + k, _mB);
      child(_mC, _mB, 0, -SHIN_LEN, 0, footX, 0, 0);
      meshes.shoe.setMatrixAt(i * 2 + k, _mC);
    }
  }

  // ---------- KRESLENIE ZVALENÉHO CHODCA ----------
  // Telo sa otáča okolo pätového pivotu do prone (pitch +90°) — hlava padá
  // v smere zásahu, končatiny sa rozhádžu. Po dopade sa telo ešte šmýka
  // (p.slide, rieši update) a jemne sa dokníše.
  function drawDown(p, i) {
    const f = Math.min(1, p.fallT / p.fallDur);
    const e = 1 - (1 - f) * (1 - f) * (1 - f);   // rýchly začiatok, mäkký dopad
    const landed = Math.max(0, p.fallT - p.fallDur);
    const wob = landed > 0 ? Math.sin(landed * 15) * Math.exp(-landed * 5.5) : 0;
    const hop = p.hopH * Math.sin(f * Math.PI);
    const pitch = HALF_PI * e + wob * 0.22;
    const lift = 0.135 * e;                      // telo leží na hrúbke, nie v zemi
    const yaw = p.downYaw + p.downSpin * e;
    const roll = p.downRoll * e + wob * 0.12;
    const flail = Math.sin(f * 11 + p.seedPhase) * (1 - e) * 0.35;

    bodyMatrix(p.x, p.y + hop + lift, p.z, pitch, yaw, roll, p.sx, p.sy, p.sx);

    child(_mA, _body, 0, 1.16, 0, 0, 0, 0);
    meshes.torso.setMatrixAt(i, _mA);
    child(_mA, _body, 0, 0.90, 0, 0.05 * e, 0, 0);
    meshes.pelvis.setMatrixAt(i, _mA);
    child(_mA, _body, 0, 0.985, 0, 0.05 * e, 0, 0);
    meshes.belt.setMatrixAt(i, _mA);
    child(_mA, _body, 0, 1.50, 0, -0.25 * e, 0, 0);
    meshes.neck.setMatrixAt(i, _mA);

    child(_mH, _body, 0, NECK_Y, 0, -0.35 * e, p.headTurn * e, 0.2 * e + wob * 0.3);
    child(_mA, _mH, 0, 0.050, 0, 0, 0, 0);
    meshes.head.setMatrixAt(i, _mA);
    child(_mA, _mH, 0, 0.057, -0.004, 0, 0, 0);
    _mA.scale(_vs.set(p.hairScale, p.hairScale, p.hairScale));
    meshes.hair.setMatrixAt(i, _mA);
    for (let k = 0; k < 2; k++) {
      const sgn = k === 0 ? -1 : 1;
      child(_mA, _mH, sgn * 0.035, 0.060, 0.086, 0, 0, 0);
      meshes.eyes.setMatrixAt(i * 2 + k, _mA);
    }

    for (let k = 0; k < 2; k++) {
      const sgn = k === 0 ? -1 : 1;
      // Ruky od tela, jedna viac zohnutá — nesymetria robí "mŕtvu" pózu živou.
      const spread = p.armSpread * (k === 0 ? 1.0 : 0.62);
      const armX = -0.30 * e + flail * (k === 0 ? 1 : -1);
      const armZ = sgn * (0.085 + spread * e);
      child(_mA, _body, sgn * SHOULDER_X, SHOULDER_Y, 0, armX, 0, armZ);
      meshes.armUpper.setMatrixAt(i * 2 + k, _mA);
      child(_mC, _body, sgn * 0.152, SHOULDER_Y + 0.005, 0, armX, 0, armZ * 0.6);
      meshes.delt.setMatrixAt(i * 2 + k, _mC);
      const elbow = -(0.22 + (k === 0 ? 1.15 : 0.55) * e + flail * 0.4);
      child(_mB, _mA, 0, -UPPER_ARM, 0, elbow, 0, 0);
      meshes.armLower.setMatrixAt(i * 2 + k, _mB);
      child(_mC, _mB, 0, -FORE_ARM, 0, 0, 0, 0);
      meshes.hand.setMatrixAt(i * 2 + k, _mC);

      // Nohy: mierne rozkročené, jedno koleno viac zohnuté.
      const thighX = (-0.18 + flail * 0.5) * e;
      const knee = 0.05 + (k === 0 ? 0.55 : 0.22) * e;
      const footX = -(thighX + knee) * 0.8;
      child(_mA, _body, sgn * HIP_X, HIP_Y, 0, thighX, 0, sgn * (0.018 + p.legSpread * e));
      meshes.thigh.setMatrixAt(i * 2 + k, _mA);
      child(_mB, _mA, 0, -THIGH_LEN, 0, knee, 0, 0);
      meshes.shin.setMatrixAt(i * 2 + k, _mB);
      child(_mC, _mB, 0, -SHIN_LEN, 0, footX, 0, 0);
      meshes.shoe.setMatrixAt(i * 2 + k, _mC);
    }
  }

  // Vzdialená silueta: len poloha + natočenie (žiadne kĺby, žiadna animácia).
  function drawFar(p, s) {
    bodyMatrix(p.x, p.y, p.z, 0, p.h, 0, p.sx, p.sy, p.sx);
    meshes.far.setMatrixAt(s, _body);
  }

  function drawPed(p, near) {
    if (!meshes) return;
    if (p.hidden) { releaseNear(p.i); releaseFar(p.i); return; }
    if (near) {
      releaseFar(p.i);
      if (nearSlotOf[p.i] < 0) acquireNear(p.i);
      const s = nearSlotOf[p.i];
      if (p.mode === 'down') drawDown(p, s);
      else drawStanding(p, s);
      drewNear = true;
    } else {
      releaseNear(p.i);
      if (farSlotOf[p.i] < 0) acquireFar(p.i);
      drawFar(p, farSlotOf[p.i]);
      drewFar = true;
    }
  }

  function update(dt, px, pz, vehicle = null) {
    if (!meshes) return;
    drewNear = false;
    drewFar = false;
    for (let i = 0; i < peds.length; i++) {
      const p = peds[i];
      p.clock += dt;
      p.animTick = (p.animTick + 1) & 3;
      reactToVehicle(p, vehicle);
      const ddx = p.x - px, ddz = p.z - pz;
      const d2 = ddx * ddx + ddz * ddz;
      // LOD: blízki chodci sa prepočítavajú každý snímok, strední každý 2.,
      // vzdialení každý 4. Matice sa medzitým nezapisujú — na 60+ m to nie je
      // vidieť a šetrí to celý blok compose/multiply aj zápisy do inštancií.
      // Za LOD_FAR2 sa už nekreslí rig vôbec, len zliata nízko-segmentová
      // silueta (1 draw call) — a tá sa aktualizuje každý snímok, je lacná.
      const near = p.mode === 'down' || d2 < LOD_FAR2;
      const stride = d2 < LOD_NEAR2 ? 1 : d2 < LOD_MID2 ? 2 : 4;
      const draw = stride === 1 || (p.animTick & (stride - 1)) === 0;
      if (p.mode === 'down') {
        p.fallT += dt;
        if (p.slide > 0.02) {
          const step = p.slide * dt;
          p.x += p.slideX * step;
          p.z += p.slideZ * step;
          p.slide = Math.max(0, p.slide - dt * (7 + p.slide * 2.4));
          p.y = getTerrainHeight(p.x, p.z) + 0.03;
        }
        p.downT -= dt;
        if (p.downT <= 0) spawn(p, px, pz, false);
        if (draw || p.hidden) drawPed(p, true);
        continue;
      }
      if (p.hidden || d2 > RELOCATE_D2) {
        spawn(p, px, pz, false);
        drawPed(p, true);
        continue;
      }
      p.waitT -= dt;
      if (p.mode === 'flee') {
        p.fleeT -= dt;
        p.speed = 4.4;
        if (p.fleeT <= 0) p.mode = 'walk';
      } else {
        p.speed = p.waitT > 0 ? 0 : p.baseSpeed;
        if (p.waitT <= 0 && rnd() < dt * 0.018) p.waitT = 1.2 + rnd() * 2.4;
      }
      const target = p.speed > 0.05 ? 1 : 0;
      p.walkBlend += (target - p.walkBlend) * Math.min(1, dt * 9);
      if (p.speed > 0) {
        p.t += p.dir * p.speed * dt;
        const R = S.townRoads[p.road];
        if (p.t < 0.5) { p.t = 0.5; p.dir = 1; }
        else if (p.t > R.len - 0.5) { p.t = R.len - 0.5; p.dir = -1; }
        p.gait += p.speed * dt * (p.mode === 'flee' ? 3.1 : 2.7);
        placePed(p);
      }
      if (!near || draw) drawPed(p, near);
    }
    if (drewNear) {
      for (const [key, , mult] of PARTS) {
        const m = meshes[key];
        // mult=2 diely (ruky, nohy, oči) sedia na slotoch s*2 a s*2+1 — count
        // musí byť nearTop*2, inak sa kreslí len prvá polovica slotov a
        // polovica blízkych chodcov ostane bez končatín.
        m.count = nearTop * mult;
        m.instanceMatrix.needsUpdate = true;
      }
    }
    if (drewFar) {
      meshes.far.count = farTop;
      meshes.far.instanceMatrix.needsUpdate = true;
    }
    if (colorsDirty) {
      for (const [key] of PARTS) meshes[key].instanceColor.needsUpdate = true;
      colorsDirty = false;
    }
  }

  buildMeshes();
  const sx = Number.isFinite(opts.startX) ? opts.startX : 0;
  const sz = Number.isFinite(opts.startZ) ? opts.startZ : 0;
  for (let i = 0; i < count; i++) newPed(i, sx, sz);
  if (meshes) {
    for (const key in meshes) {
      if (meshes[key].instanceColor) meshes[key].instanceColor.needsUpdate = true;
    }
  }
  update(0.016, sx, sz);

  return {
    update, raycast, alert, damage, peds, count,
    // diagnostika LOD: koľko chodcov kreslí detail / siluetu
    lodCounts: () => ({ near: nearTop, far: farTop }),
  };
}
