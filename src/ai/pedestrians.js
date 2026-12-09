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

// Palety: viac prirodzených tónov než pôvodných pár farieb. Každý chodec má
// navyše `tone` (0,86..1,12), takže z 9 košieľ je v meste 9× nekonečno odtieňov
// bez textúry a bez ďalšieho draw callu.
const SHIRTS = [
  0x2b4c7e, 0x7e2b2b, 0x3f6b3a, 0x6b5b3a, 0x444444,
  0x8a6d3b, 0x294f52, 0x6d3f72, 0xb0b0aa, 0xc46a35,
  0x395a86, 0x87684f, 0x2f2f33, 0xa8b0b8, 0x6f7f4a,
];
const PANTS = [
  0x25324a, 0x1f1f22, 0x3b3328, 0x2f3a2f, 0x4a3a2a,
  0x333842, 0x2a2d36, 0x55483a, 0x3d4a5a,
];
const SKINS = [0xe6b98f, 0xd6a06f, 0xbd8359, 0x8f5f3f, 0xf1c7a5, 0xc98f66];
const HAIRS = [0x1b1511, 0x2b1c12, 0x4a3020, 0x6b4b2a, 0x191919, 0x8a7a62, 0x5a3b24];
const EYES = [0x241a12, 0x1b2a33, 0x2c3a29, 0x33241a];
const SHOES = [0x1d1d20, 0x2b2320, 0x33302a, 0x14161a, 0x5a4a38];
// Čiapky/beanie: tmavé aj svetlé, aby sa v dave dali rozoznať.
const HATS = [0x1a1b1f, 0x8e2f2f, 0x2e5b8a, 0x3f6b3a, 0xc9b06a, 0x5a4a7a, 0x2a2a30];
const BAGS = [0x2a241f, 0x4a3a2a, 0x22262b, 0x5c5142, 0x3a4a5a];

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

// ---------- IDLE STAVY ----------
const IDLE_LOOK = 0;   // rozhliadanie, váha na jednej nohe
const IDLE_PHONE = 1;  // telefón pri uchu, hlava dolu
const IDLE_SMOKE = 2;  // cigareta/škrkanie pri tvári
const IDLE_CURB = 3;   // čakanie na obrubníku, ruky vbok

// ---------- POMOCNÉ ----------
// Zlúčenie dielov do jednej geometrie = žiadny ďalší draw call. RoundedBox je
// neindexovaný, Sphere/Cylinder indexované — mergeGeometries vyžaduje jednotný
// typ, preto indexované najprv prevedieme na non-indexed a dočasné kópie uvoľníme.
function mergeParts(parts) {
  const flat = [];
  for (let i = 0; i < parts.length; i++) {
    const g = parts[i];
    flat.push(g.index ? g.toNonIndexed() : g);
  }
  const merged = mergeGeometries(flat);
  for (let i = 0; i < flat.length; i++) if (flat[i] !== parts[i]) flat[i].dispose();
  for (let i = 0; i < parts.length; i++) parts[i].dispose();
  return merged;
}

function wrapPi(a) {
  a = (a + Math.PI) % (Math.PI * 2);
  if (a < 0) a += Math.PI * 2;
  return a - Math.PI;
}

// ---------- DIELY ----------
// Trup: lathe s elipsovitým prierezom (hrudník širší než pás, mierne zúžený
// chrbát). Kruhový valec z pôvodnej verzie vyzeral ako panák. Golier je
// pripečený do tej istej geometrie — košeľa tak končí pri krku, nie gumenou
// guľou, a stojí 0 draw callov navyše.
const torsoBaseGeo = new THREE.LatheGeometry([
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
torsoBaseGeo.scale(0.84, 1, 0.62);
const collarGeo = new THREE.CylinderGeometry(0.070, 0.088, 0.055, 12, 1, true);
collarGeo.scale(0.84, 1, 0.62);
collarGeo.translate(0, 0.292, 0);
const torsoGeo = mergeParts([torsoBaseGeo, collarGeo]);
const pelvisGeo = new THREE.CylinderGeometry(0.145, 0.152, 0.22, 14);
pelvisGeo.scale(1, 1, 0.68);
const beltGeo = new THREE.CylinderGeometry(0.156, 0.156, 0.05, 14);
beltGeo.scale(1, 1, 0.68);
const neckGeo = new THREE.CylinderGeometry(0.054, 0.066, 0.145, 10);
const headGeo = new THREE.SphereGeometry(0.098, 14, 10);
headGeo.scale(1, 1.12, 1.06);
const hairGeo = new THREE.SphereGeometry(0.102, 12, 7, 0, Math.PI * 2, 0, Math.PI * 0.44);
const eyeGeo = new THREE.SphereGeometry(0.0135, 6, 5);
// Uši, nos a čeľusť s rovnakou farbou aj transformom ako hlava → zliate do
// jednej geometrie (jedna matica, jeden draw call menej na diel). Offsety sú už
// prepečené voči stredu hlavy (hlava je v _mH posunutá o +0,05). Čeľusť dáva
// hlave briadku a šírku tváre — samotná guľa vyzerala ako bábika.
const headParts = [headGeo];
for (const sgn of [-1, 1]) {
  const ear = new THREE.SphereGeometry(0.021, 6, 4);
  ear.scale(0.75, 1, 1.3);
  ear.translate(sgn * 0.092, -0.017, -0.004);
  headParts.push(ear);
}
const jaw = new THREE.SphereGeometry(0.079, 10, 7);
jaw.scale(0.92, 0.74, 0.92);
jaw.translate(0, -0.047, 0.018);
headParts.push(jaw);
const nose = new THREE.ConeGeometry(0.019, 0.052, 6);
nose.rotateX(HALF_PI * 0.82);
nose.translate(0, -0.015, 0.096);
headParts.push(nose);
const headMergedGeo = mergeParts(headParts);
const deltGeo = new THREE.SphereGeometry(0.062, 9, 7);
deltGeo.scale(1.10, 0.88, 0.96);
const upperArmGeo = new THREE.CapsuleGeometry(0.050, 0.20, 3, 8);
upperArmGeo.translate(0, -0.15, 0);
// Predlaktie a holeň začínajú pár cm NAD kĺbom (prekryv do nadradeného dielu),
// inak pri ohnutom kolene/lakti presvitá klin medzi dvoma kapsulami. Manžeta na
// zápästí je zliata s predlaktím (farba rukáva) — bez nej rukáv končil na
// gumenom zápästí.
const foreBaseGeo = new THREE.CapsuleGeometry(0.044, 0.21, 3, 8);
foreBaseGeo.translate(0, -0.138, 0);
const cuffGeo = new THREE.CylinderGeometry(0.047, 0.050, 0.040, 8);
cuffGeo.translate(0, -0.263, 0);
const foreArmGeo = mergeParts([foreBaseGeo, cuffGeo]);
// Dlaň: namiesto gule má dlhší palm a zopnuté prsty. Pri telefóne je to
// najviac viditeľný diel, preto stojí za pár trojuholníkov.
const handParts = [];
const handBase = new THREE.SphereGeometry(0.044, 8, 6);
handBase.scale(0.90, 1.05, 0.72);
handBase.translate(0, 0.004, 0);
handParts.push(handBase);
const palm = new RoundedBoxGeometry(0.062, 0.085, 0.036, 1, 0.012);
palm.translate(0, -0.050, 0.004);
handParts.push(palm);
const fingers = new THREE.BoxGeometry(0.054, 0.045, 0.032);
fingers.translate(0, -0.095, 0.008);
handParts.push(fingers);
const handGeo = mergeParts(handParts);
const thighGeo = new THREE.CapsuleGeometry(0.068, 0.28, 3, 8);
thighGeo.translate(0, -0.208, 0);
const shinGeo = new THREE.CapsuleGeometry(0.056, 0.28, 3, 8);
shinGeo.translate(0, -0.175, 0);
// Topánka: podošva + špica. Pôvodný zaoblený box mal z predu aj zozadu rovnaký
// profil, takže nohy vyzerali ako dve kocky.
const shoeParts = [];
const shoeMain = new RoundedBoxGeometry(0.100, 0.085, 0.240, 1, 0.028);
shoeMain.translate(0, -0.050, 0.045);
shoeParts.push(shoeMain);
const shoeSole = new THREE.BoxGeometry(0.108, 0.024, 0.255);
shoeSole.translate(0, -0.096, 0.048);
shoeParts.push(shoeSole);
const shoeToe = new THREE.SphereGeometry(0.055, 7, 5);
shoeToe.scale(0.88, 0.55, 1.05);
shoeToe.translate(0, -0.062, 0.155);
shoeParts.push(shoeToe);
const shoeGeo = mergeParts(shoeParts);

// Batoh/taška: telo + chlopňa + popruh vpredu aj vzadu. Je to samostatný diel
// (iná farba než oblečenie), ale iba jeden draw call pre všetkých.
const bagParts = [];
const bagBody = new RoundedBoxGeometry(0.145, 0.165, 0.065, 1, 0.018);
bagBody.translate(-0.158, -0.105, 0.008);
bagParts.push(bagBody);
const bagFlap = new THREE.BoxGeometry(0.150, 0.050, 0.070);
bagFlap.translate(-0.158, -0.030, 0.008);
bagParts.push(bagFlap);
for (const zs of [1, -1]) {
  const strap = new THREE.BoxGeometry(0.030, 0.470, 0.014);
  strap.rotateZ(-0.78);
  strap.translate(-0.010, 0.048, zs * 0.106);
  bagParts.push(strap);
}
const bagGeo = mergeParts(bagParts);

// Čiapka: kupola + šilt + gombík. Beanie sa nerieši novým dielom — vlasová
// škrupina sa prefarbí na farbu čiapky a mierne zväčší (viď setColors).
const capParts = [];
const capCrown = new THREE.SphereGeometry(0.105, 12, 6, 0, Math.PI * 2, 0, Math.PI * 0.52);
capCrown.scale(1.02, 0.80, 1.06);
capCrown.translate(0, 0.058, 0.002);
capParts.push(capCrown);
const capBrim = new THREE.BoxGeometry(0.148, 0.012, 0.086);
capBrim.translate(0, 0.074, 0.104);
capParts.push(capBrim);
const capButton = new THREE.SphereGeometry(0.014, 6, 4);
capButton.translate(0, 0.142, 0.002);
capParts.push(capButton);
const capGeo = mergeParts(capParts);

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
  ['cap', capGeo, 1],
  ['bag', bagGeo, 1],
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

  // Každý diel má vlastný materiál (látka/koža/vlasy/obuv), ale stále je to
  // jeden InstancedMesh na diel — draw calls sa nemení. Predtým všetko vrátane
  // topánok a vlasov zdieľalo jednu "gumovú" roughness 0,82.
  const matCloth = new THREE.MeshStandardMaterial({ color: 0xffffff, roughness: 0.90, metalness: 0.01 });
  const matSkin = new THREE.MeshStandardMaterial({ color: 0xffffff, roughness: 0.74, metalness: 0.0 });
  const matHair = new THREE.MeshStandardMaterial({ color: 0xffffff, roughness: 0.97, metalness: 0.0 });
  const matShoe = new THREE.MeshStandardMaterial({ color: 0xffffff, roughness: 0.62, metalness: 0.04 });
  const matBag = new THREE.MeshStandardMaterial({ color: 0xffffff, roughness: 0.58, metalness: 0.03 });
  const matEye = new THREE.MeshStandardMaterial({ color: 0xffffff, roughness: 0.35, metalness: 0.0 });
  const PART_MAT = {
    torso: matCloth, pelvis: matCloth, belt: matCloth, neck: matSkin,
    head: matSkin, hair: matHair, eyes: matEye, delt: matCloth,
    armUpper: matCloth, armLower: matCloth, hand: matSkin,
    thigh: matCloth, shin: matCloth, shoe: matShoe, cap: matCloth, bag: matBag,
  };

  function buildMeshes() {
    if (!scene) return;
    meshes = {};
    for (const [key, geo, mult] of PARTS) {
      const m = new THREE.InstancedMesh(geo, PART_MAT[key] || matCloth, count * mult);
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
    // Vzdialená silueta: 1 draw call namiesto 16 dielov.
    const far = new THREE.InstancedMesh(farBodyGeo, matCloth, count);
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
    const tone = p.tone;
    const shirt = SHIRTS[p.shirt % SHIRTS.length];
    const pants = PANTS[p.pants % PANTS.length];
    const skin = SKINS[p.skin % SKINS.length];
    // Bunda = tmavší odtieň košele, ale rovnaká paleta; dlhý rukáv = farba
    // bundy/košele, krátky = koža. Bez textúry tak vznikne bunda vs. tričko.
    if (p.jacket) _col.setHex(shirt).multiplyScalar(0.74 * tone);
    else _col.setHex(shirt).multiplyScalar(tone);
    meshes.torso.setColorAt(i, _col);
    meshes.delt.setColorAt(i * 2, _col);
    meshes.delt.setColorAt(i * 2 + 1, _col);
    meshes.armUpper.setColorAt(i * 2, _col);
    meshes.armUpper.setColorAt(i * 2 + 1, _col);
    if (p.sleeves || p.jacket) {
      meshes.armLower.setColorAt(i * 2, _col);
      meshes.armLower.setColorAt(i * 2 + 1, _col);
    } else {
      _col.setHex(skin);
      meshes.armLower.setColorAt(i * 2, _col);
      meshes.armLower.setColorAt(i * 2 + 1, _col);
    }
    _col.setHex(pants).multiplyScalar(tone);
    meshes.pelvis.setColorAt(i, _col);
    meshes.thigh.setColorAt(i * 2, _col);
    meshes.thigh.setColorAt(i * 2 + 1, _col);
    _col.setHex(p.shorts ? skin : pants).multiplyScalar(p.shorts ? 1 : tone);
    meshes.shin.setColorAt(i * 2, _col);
    meshes.shin.setColorAt(i * 2 + 1, _col);
    _col.setHex(0x2a2823).multiplyScalar(tone);
    meshes.belt.setColorAt(i, _col);
    _col.setHex(SHOES[p.shoe % SHOES.length]).multiplyScalar(tone);
    meshes.shoe.setColorAt(i * 2, _col);
    meshes.shoe.setColorAt(i * 2 + 1, _col);
    _col.setHex(skin);
    meshes.neck.setColorAt(i, _col);
    meshes.head.setColorAt(i, _col);
    meshes.hand.setColorAt(i * 2, _col);
    meshes.hand.setColorAt(i * 2 + 1, _col);
    // Beanie = vlasová škrupina prefarbená na farbu čiapky.
    _col.setHex(p.hat === 1 ? HATS[p.hatColor % HATS.length] : HAIRS[p.hair % HAIRS.length])
      .multiplyScalar(tone);
    meshes.hair.setColorAt(i, _col);
    _col.setHex(EYES[p.eye % EYES.length]);
    meshes.eyes.setColorAt(i * 2, _col);
    meshes.eyes.setColorAt(i * 2 + 1, _col);
    _col.setHex(HATS[p.hatColor % HATS.length]).multiplyScalar(tone);
    meshes.cap.setColorAt(i, _col);
    _col.setHex(BAGS[p.bagColor % BAGS.length]).multiplyScalar(tone);
    meshes.bag.setColorAt(i, _col);
  }

  function newPed(i, px, pz) {
    const p = {
      i, x: 0, y: 0, z: 0, h: 0, fx: 0, fz: 1,
      road: -1, t: 0, seg: 0, dir: 1, side: 1, off: 1,
      speed: 0, baseSpeed: 0.95 + rnd() * 0.75,
      gait: rnd() * 6.28, clock: rnd() * 20,
      walkBlend: 0, idleCooldown: 2 + rnd() * 10,
      mode: 'walk', fleeT: 0, hp: 100, downT: 0, hidden: true,
      animTick: (rnd() * 4) | 0,
      fallT: 0, fallDur: 0.5, downYaw: 0, downRoll: 0, downSpin: 0,
      headTurn: 0, armSpread: 1, legSpread: 0.2,
      slide: 0, slideX: 0, slideZ: 1, hopH: 0,
      // správanie
      idleKind: -1, idleT: 0,
      chat: -1,
      turnT: 0, targetH: 0,
      attnKind: 0, attnT: 0, attnX: 0, attnZ: 0, attnStopT: 0,
      torsoYaw: 0,
      armBlend: 0, headYaw: 0, headPitch: 0,
      limbPhase: rnd() * 6.28,
      // vzhľad
      shirt: (rnd() * 100) | 0, pants: (rnd() * 100) | 0,
      skin: (rnd() * 100) | 0, hair: (rnd() * 100) | 0,
      eye: (rnd() * 100) | 0, shoe: (rnd() * 100) | 0,
      hat: rnd() < 0.34 ? (rnd() < 0.42 ? 1 : 2) : 0,
      hatColor: (rnd() * 100) | 0,
      bag: rnd() < 0.34 ? 1 : 0,
      bagColor: (rnd() * 100) | 0,
      tone: 0.86 + rnd() * 0.26,
      jacket: rnd() < 0.30,
      sleeves: rnd() < 0.45, shorts: rnd() < 0.18,
      limp: rnd() < 0.16 ? 0.03 + rnd() * 0.04 : 0,
      sx: 0.95 + rnd() * 0.10, sy: 0.94 + rnd() * 0.12,
      hairScale: 0.92 + rnd() * 0.26, seedPhase: rnd() * 6.28,
    };
    if (p.jacket) p.sleeves = true;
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
    p.idleKind = -1;
    p.idleT = 0;
    p.idleCooldown = 1.5 + rnd() * 8;
    p.chat = -1;
    p.turnT = 0;
    p.attnKind = 0;
    p.attnT = 0;
    p.attnStopT = 0;
    p.torsoYaw = 0;
    p.armBlend = 0;
    p.headYaw = 0;
    p.headPitch = 0;
    p.hidden = false;
    p.off = S.townRoads[chosen].hw + 1.0 + rnd() * 1.2;
    const ok = placePed(p);
    // Pri relokácii sa nesmie otáčať z posledného smeru — chodec má stáť
    // okamžite čelom po ceste, inak by sa pri každom respawne otočil o 90°.
    p.h = p.targetH;
    return ok;
  }

  function placePed(p) {
    const R = S.townRoads[p.road];
    if (!R) return false;
    _pt.seg = p.seg;
    if (!pointOnRoad(R, p.t, _pt)) return false;
    p.seg = _pt.seg;
    p.fx = _pt.dx; p.fz = _pt.dz;
    // Target heading je smer chôdze (dir), ale laterálny offset sa počíta
    // z NEsmerového tangentu. Pôvodne sa pri otočení na konci cesty otočil aj
    // offset a chodec "teleportoval" na druhý chodník.
    const h0 = Math.atan2(_pt.dx, _pt.dz);
    p.targetH = Math.atan2(_pt.dx * p.dir, _pt.dz * p.dir);
    p.x = _pt.cx - Math.cos(h0) * p.off * p.side;
    p.z = _pt.cz + Math.sin(h0) * p.off * p.side;
    p.y = getTerrainHeight(p.x, p.z) + 0.03;
    return true;
  }

  // ---------- SOCIAL ----------
  // `chat` je index partnera v `peds`; obaja sa otáčajú jeden na druhého.
  // Kadencia je 1 scan na začiatok idle, nie O(n²) každý snímok.
  function breakChat(p) {
    if (p.chat < 0) return;
    const q = peds[p.chat];
    if (q && q.chat === p.i) q.chat = -1;
    p.chat = -1;
  }

  function tryChat(p) {
    if (p.mode !== 'idle' || p.idleKind === IDLE_PHONE) return;
    let best = -1, bestD2 = 0;
    for (let j = 0; j < peds.length; j++) {
      const q = peds[j];
      if (q === p || q.hidden || q.mode !== 'idle' || q.chat >= 0) continue;
      if (q.idleKind === IDLE_PHONE) continue;
      const dx = p.x - q.x, dz = p.z - q.z;
      const d2 = dx * dx + dz * dz;
      // Príliš blízko = prekryv, príliš ďaleko = nevyzerá ako rozhovor.
      if (d2 < 1.15 * 1.15 || d2 > 3.6 * 3.6) continue;
      if (best < 0 || d2 < bestD2) { best = j; bestD2 = d2; }
    }
    if (best < 0) return;
    p.chat = best;
    peds[best].chat = p.i;
  }

  function updateChat(p) {
    if (p.chat < 0) return;
    const q = peds[p.chat];
    if (!q || q.chat !== p.i || q.mode !== 'idle' || q.hidden) { p.chat = -1; return; }
    const dx = p.x - q.x, dz = p.z - q.z;
    const d2 = dx * dx + dz * dz;
    if (d2 > 4.4 * 4.4) { p.chat = -1; q.chat = -1; return; }
    // Osobnostný priestor: ak sa dvaja idle chodci predsa len zídu, jemne ich
    // odtlačíme (len keď stoja; pri chôdzi pozíciu riadi cesta).
    if (d2 < 0.72 * 0.72) {
      const d = Math.sqrt(d2) || 1;
      const push = (0.72 - d) * 0.5;
      const nx = dx / d, nz = dz / d;
      p.x += nx * push; p.z += nz * push;
      q.x -= nx * push; q.z -= nz * push;
    }
  }

  // ---------- SPRÁVANIE ----------
  function crowded(p) {
    for (let j = 0; j < peds.length; j++) {
      const q = peds[j];
      if (q === p || q.hidden) continue;
      const dx = p.x - q.x, dz = p.z - q.z;
      if (dx * dx + dz * dz < 0.75 * 0.75) return true;
    }
    return false;
  }

  function startIdle(p, kind, dur, allowChat) {
    breakChat(p);
    p.mode = 'idle';
    p.idleKind = kind;
    p.idleT = Math.max(0.4, dur);
    p.speed = 0;
    p.turnT = 0;
    if (allowChat) tryChat(p);
    return true;
  }

  function endIdle(p) {
    breakChat(p);
    p.mode = 'walk';
    p.idleKind = -1;
    p.idleT = 0;
    p.idleCooldown = 8 + rnd() * 18;
  }

  // Náhodné otočenie uprostred cesty: zastaví, otočí sa na mieste a ide späť.
  // `turnT` drží pohyb na nule, kým sa telo nedotočí (žiadny teleport).
  function randomTurn(p) {
    p.dir = -p.dir;
    p.targetH = Math.atan2(p.fx * p.dir, p.fz * p.dir);
    startIdle(p, IDLE_LOOK, 1.0 + rnd() * 0.9, false);
    p.turnT = 0.55 + rnd() * 0.15;
  }

  // Koniec cesty: chodec sa zastaví na obrubníku, otočí sa a chvíľu počká.
  function endTurn(p, kind) {
    p.dir = -p.dir;
    p.targetH = Math.atan2(p.fx * p.dir, p.fz * p.dir);
    startIdle(p, kind, 1.4 + rnd() * 1.8, false);
    p.turnT = 0.55;
  }

  function fleeTurn(p) {
    p.dir = -p.dir;
    p.targetH = Math.atan2(p.fx * p.dir, p.fz * p.dir);
    p.turnT = 0.34;
  }

  function updateSenses(p, dt, px, pz, vehicle, onFoot) {
    if (p.attnT > 0) p.attnT -= dt;
    if (p.attnStopT > 0) p.attnStopT -= dt;
    p.attnBody = 0;
    if (p.mode === 'down' || p.mode === 'flee') return;
    let kind = 0, ax = 0, az = 0, has = false;
    if (vehicle && !vehicle.hidden) {
      const dx = vehicle.x - p.x, dz = vehicle.z - p.z;
      const d2 = dx * dx + dz * dz;
      const sp = vehicle.speedAbs
        ?? Math.sqrt((vehicle.vx || 0) * (vehicle.vx || 0) + (vehicle.vz || 0) * (vehicle.vz || 0));
      if (d2 < 18 * 18 && sp < 4.2) {
        kind = 1; ax = vehicle.x; az = vehicle.z; has = true;
        p.attnT = Math.max(p.attnT, 0.55);
        // Občas zastaví a pozrie sa na auto (GTA IV: pomalé auto = zvedavosť,
        // rýchle = panika v reactToVehicle).
        if (p.mode === 'walk' && p.turnT <= 0 && d2 < 10 * 10
          && p.attnStopT <= 0 && rnd() < dt * 0.9) {
          p.attnStopT = 12 + rnd() * 10;
          if (!crowded(p)) startIdle(p, IDLE_LOOK, 1.3 + rnd() * 1.6, false);
        }
      } else if (d2 < 12 * 12 && sp < 9) {
        kind = 1; ax = vehicle.x; az = vehicle.z; has = true;
        p.attnT = Math.max(p.attnT, 0.22);
      }
    } else if (onFoot) {
      // Pešo hráč nemá vozidlo — chodci naňho len krátko pozrú (nie celým
      // telom), aby sa mesto netočilo za hráčom ako radar.
      const dx = px - p.x, dz = pz - p.z;
      if (dx * dx + dz * dz < 8 * 8) {
        kind = 2; ax = px; az = pz; has = true;
        p.attnT = Math.max(p.attnT, 1.1);
      }
    }
    if (has) { p.attnKind = kind; p.attnX = ax; p.attnZ = az; }
    if (p.attnT > 0 && p.mode === 'idle' && p.attnKind === 1) p.attnBody = 1;
  }

  function updateHeading(p, dt) {
    let want = Math.atan2(p.fx * p.dir, p.fz * p.dir);
    if (p.chat >= 0 && p.mode === 'idle') {
      const q = peds[p.chat];
      if (q) want = Math.atan2(q.x - p.x, q.z - p.z);
    } else if (p.attnBody && p.attnT > 0) {
      want = Math.atan2(p.attnX - p.x, p.attnZ - p.z);
    }
    const rate = p.turnT > 0 ? 9.0 : 3.4;
    const d = wrapPi(want - p.h);
    const step = rate * dt;
    if (d > step) p.h += step;
    else if (d < -step) p.h -= step;
    else p.h = want;
    // Horná časť trupu sa pri chôdzi môže mierne prikloniť k autu; nohy idú
    // stále po ceste. Pri idle sa otáča celé telo (vyššie).
    let twist = 0;
    if (p.mode === 'walk' && p.attnT > 0 && p.attnKind > 0) {
      const dx = p.attnX - p.x, dz = p.attnZ - p.z;
      const la = wrapPi(Math.atan2(dx, dz) - p.h);
      twist = Math.max(-0.32, Math.min(0.32, la * 0.25));
    }
    p.torsoYaw += (twist - p.torsoYaw) * Math.min(1, dt * 6);
  }

  function updatePose(p, dt) {
    // Ruky: pózy idle sa zapínajú plynule, aby prechod nevyzeral ako vypnutie.
    let armTarget = 0;
    if (p.mode === 'idle' && p.turnT <= 0.25) {
      if (p.idleKind === IDLE_PHONE || p.idleKind === IDLE_SMOKE
        || p.idleKind === IDLE_CURB || p.chat >= 0) armTarget = 1;
    }
    p.armBlend += (armTarget - p.armBlend) * Math.min(1, dt * 5);

    let wantYaw = 0, wantPitch = 0;
    const ph = p.clock + p.seedPhase;
    if (p.mode === 'idle') {
      if (p.idleKind === IDLE_PHONE) {
        wantYaw = -0.10;
        // kladný pitch = hlava dolu (nos sa sklopí k displeju)
        wantPitch = 0.38 + Math.sin(ph * 0.9) * 0.03;
      } else if (p.idleKind === IDLE_SMOKE) {
        wantYaw = 0.18 + Math.sin(ph * 0.5) * 0.12;
        wantPitch = 0.06;
      } else if (p.idleKind === IDLE_CURB) {
        wantYaw = Math.sin(ph * 0.85) * 0.95;
        wantPitch = -0.02;
      } else {
        wantYaw = Math.sin(ph * 0.62) * 0.62 + Math.sin(ph * 0.21) * 0.25;
        wantPitch = Math.sin(ph * 0.4) * 0.05;
      }
      if (p.chat >= 0) {
        wantYaw = Math.sin(ph * 0.35) * 0.12;
        wantPitch = Math.sin(ph * 2.2) * 0.10;   // prikyvovanie
      }
    } else if (p.mode === 'walk' || p.mode === 'flee') {
      wantYaw = Math.sin(p.clock * 0.31 + p.seedPhase) * 0.10;
      wantPitch = -0.02;
    }
    // Pozornosť prepíše idle skenovanie: hlava ide za autom/hrdinom.
    if (p.attnT > 0 && p.attnKind > 0) {
      const la = wrapPi(Math.atan2(p.attnX - p.x, p.attnZ - p.z) - p.h);
      wantYaw = Math.max(-1.15, Math.min(1.15, la));
      wantPitch = -0.02;
    }
    p.headYaw += wrapPi(wantYaw - p.headYaw) * Math.min(1, dt * 7);
    p.headPitch += (wantPitch - p.headPitch) * Math.min(1, dt * 5);
  }

  function alert(sx, sz, radius = FLEE_RADIUS) {
    const r2 = radius * radius;
    for (let i = 0; i < peds.length; i++) {
      const p = peds[i];
      if (p.hidden || p.mode === 'down' || p.mode === 'flee') continue;
      const dx = p.x - sx, dz = p.z - sz;
      if (dx * dx + dz * dz > r2) continue;
      breakChat(p);
      p.mode = 'flee';
      p.fleeT = 4.0 + rnd() * 3.5;
      p.idleKind = -1;
      p.idleT = 0;
      p.turnT = 0;
      p.attnT = 0;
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
    breakChat(p);
    p.x += dx * 0.35;
    p.z += dz * 0.35;
    p.y = getTerrainHeight(p.x, p.z) + 0.03;
    p.mode = 'down';
    p.fleeT = 0;
    p.idleKind = -1;
    p.idleT = 0;
    p.turnT = 0;
    p.attnT = 0;
    p.armBlend = 0;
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
    if (d2 < alertRadius * alertRadius && (p.mode === 'walk' || p.mode === 'idle')) {
      breakChat(p);
      p.mode = 'flee';
      p.fleeT = Math.max(p.fleeT, 2.5 + Math.min(2, speed * 0.12));
      p.idleKind = -1;
      p.idleT = 0;
      p.turnT = 0;
      p.attnT = 0;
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
  // Chôdza: päta dopadne vpredu, koleno sa ohne vo švihovej fáze, členok sa
  // prevalí (päta→špica), telo sa pohupuje a nakláňa. Staré pravidlo
  // `knee = max(0, -sin)` ohýnalo koleno presne v prednom maxime — odtiaľ
  // bábkový "nožnicový" krok.
  function drawStanding(p, i) {
    const w = p.walkBlend;
    const run = p.mode === 'flee' ? 1 : 0;
    const th = p.gait;
    const phL = Math.sin(th);
    const phR = -phL;
    const cosL = Math.cos(th);
    const breath = Math.sin(p.clock * 1.45 + p.seedPhase) * 0.006;
    const amp = (0.50 + run * 0.30) * w;
    const bob = (0.5 + 0.5 * Math.cos(th * 2)) * (0.016 + run * 0.032) * w
      + breath * (1 - w) + p.limp * Math.abs(phL) * w * 0.5;
    const sway = Math.sin(th) * (0.016 + run * 0.010) * w;
    const lean = (0.030 + run * 0.16) * w;
    const roll = Math.sin(th) * (0.030 + run * 0.010) * w
      + (1 - w) * Math.sin(p.clock * 0.9 + p.seedPhase) * 0.012;
    const yawSway = Math.sin(th) * 0.055 * w + p.torsoYaw * (1 - w * 0.5);
    const bodyX = p.x + Math.cos(p.h) * sway;
    const bodyZ = p.z - Math.sin(p.h) * sway;

    bodyMatrix(bodyX, p.y + bob, bodyZ, lean, p.h, roll, p.sx, p.sy, p.sx);

    // Trup a panva
    child(_mA, _body, 0, 1.155 + breath * (1 - w) * 0.5, 0, 0, yawSway, roll * 0.35);
    meshes.torso.setMatrixAt(i, _mA);
    child(_mA, _body, 0, 0.90, 0, 0, -yawSway * 0.35, -roll * 0.5);
    meshes.pelvis.setMatrixAt(i, _mA);
    child(_mA, _body, 0, 0.985, 0, 0, -yawSway * 0.35, -roll * 0.5);
    meshes.belt.setMatrixAt(i, _mA);
    child(_mA, _body, 0, 1.50 + breath * (1 - w) * 0.35, 0, 0, 0, 0);
    meshes.neck.setMatrixAt(i, _mA);

    // Taška: rovnaký transform ako trup, aby sa pri predklone neodlepila.
    child(_mA, _body, 0, 1.155, 0, 0, yawSway, roll * 0.35);
    const bs = p.bag ? 1 : 0;
    _mA.scale(_vs.set(bs, bs, bs));
    meshes.bag.setMatrixAt(i, _mA);

    // Hlava: mierne priklonenie, pri chôdzi sa kýve proti trupu; idle pridáva
    // dýchanie a pomalé otáčanie (p.headYaw rieši updatePose).
    const nod = Math.sin(th * 2) * 0.018 * w + Math.sin(p.clock * 1.45 + p.seedPhase) * 0.008 * (1 - w);
    const headPitch = p.headPitch - lean * 0.42 + nod;
    child(_mH, _body, 0, NECK_Y, 0, headPitch, p.headYaw - yawSway * 0.55, -roll * 0.3);
    child(_mA, _mH, 0, 0.050, 0, 0, 0, 0);
    meshes.head.setMatrixAt(i, _mA);
    child(_mA, _mH, 0, 0.057, -0.004, 0, 0, 0);
    const hs = p.hairScale * (p.hat === 1 ? 1.09 : 1);
    _mA.scale(_vs.set(hs, hs, hs));
    meshes.hair.setMatrixAt(i, _mA);
    for (let k = 0; k < 2; k++) {
      const sgn = k === 0 ? -1 : 1;
      child(_mA, _mH, sgn * 0.035, 0.060, 0.086, 0, 0, 0);
      meshes.eyes.setMatrixAt(i * 2 + k, _mA);
    }
    // Čiapka (beanie je prefarbená vlasová škrupina, viď setColors).
    child(_mA, _mH, 0, 0.045, 0.003, -0.05, 0, 0);
    const cs = p.hat === 2 ? 1 : 0;
    _mA.scale(_vs.set(cs, cs, cs));
    meshes.cap.setMatrixAt(i, _mA);

    for (let k = 0; k < 2; k++) {
      const sgn = k === 0 ? -1 : 1;
      const legSwing = k === 0 ? phL : phR;
      const legCos = k === 0 ? cosL : -cosL;

      // Rameno → lakeť → dlaň. Ruka ide proti nohe.
      let armX = -legSwing * amp * 0.85 + (1 - w) * 0.025;
      let armZ = sgn * (0.090 + run * 0.07 + (1 - w) * 0.015);
      let elbow = -(0.20 + Math.max(0, legSwing) * 0.55 * w + run * 0.50 + (1 - w) * 0.03);
      const ab = p.armBlend;
      if (ab > 0.001) {
        const ph = p.clock + p.seedPhase;
        let tx, tz, te;
        if (p.chat >= 0 && p.mode === 'idle') {
          if (k === 1) {
            tx = -0.55 + Math.sin(ph * 1.7) * 0.22;
            tz = sgn * (0.18 + Math.sin(ph * 1.1) * 0.12);
            te = -(1.15 + Math.sin(ph * 1.9) * 0.25);
          } else {
            tx = -0.05; tz = sgn * 0.10; te = -0.22;
          }
        } else if (p.idleKind === IDLE_PHONE && k === 1) {
          // telefón pri uchu: lakeť hore, dlaň pri hlave
          tx = -1.15; tz = -0.42; te = -1.95;
        } else if (p.idleKind === IDLE_SMOKE && k === 1) {
          // cigareta/škrabanie pri tvári
          tx = -0.85 + Math.sin(ph * 0.8) * 0.05; tz = -0.25; te = -1.90;
        } else if (p.idleKind === IDLE_CURB) {
          // ruky vbok
          tx = 0.05; tz = sgn * 0.62; te = -1.15;
        } else {
          tx = 0.02; tz = sgn * 0.06; te = -0.18;
        }
        armX += (tx - armX) * ab;
        armZ += (tz - armZ) * ab;
        elbow += (te - elbow) * ab;
      }
      child(_mA, _body, sgn * SHOULDER_X, SHOULDER_Y, 0, armX, 0, armZ);
      meshes.armUpper.setMatrixAt(i * 2 + k, _mA);
      child(_mC, _body, sgn * 0.152, SHOULDER_Y + 0.005, 0, armX, 0, armZ * 0.6);
      meshes.delt.setMatrixAt(i * 2 + k, _mC);
      child(_mB, _mA, 0, -UPPER_ARM, 0, elbow, 0, 0);
      meshes.armLower.setMatrixAt(i * 2 + k, _mB);
      child(_mC, _mB, 0, -FORE_ARM, 0, 0, 0, 0);
      meshes.hand.setMatrixAt(i * 2 + k, _mC);

      // Bedro → koleno → členok. Švihová fáza = kosínus < 0 (noha ide vpred);
      // koleno sa ohne vtedy, nie v prednom maxime.
      const swingPhase = Math.max(0, -legCos);
      const thighX = legSwing * amp;
      const knee = 0.03 + swingPhase * (0.78 + run * 0.42) * w;
      const footRoll = (legSwing * 0.28 + swingPhase * 0.18) * w;
      const footX = -(thighX + knee) * 0.90 + footRoll;
      child(_mA, _body, sgn * HIP_X, HIP_Y, 0, thighX, 0, sgn * (0.018 + p.limp * w));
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
    child(_mA, _body, 0, 1.16, 0, 0, 0, 0);
    const bs = p.bag ? 1 : 0;
    _mA.scale(_vs.set(bs, bs, bs));
    meshes.bag.setMatrixAt(i, _mA);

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
    child(_mA, _mH, 0, 0.045, 0.003, -0.05, 0, 0);
    const cs = p.hat === 2 ? 1 : 0;
    _mA.scale(_vs.set(cs, cs, cs));
    meshes.cap.setMatrixAt(i, _mA);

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

  function stepWalk(p, dt) {
    // Variabilná rýchlosť: každý má iný základ a mierne kolíše (turista vs.
    // niekto, kto sa ponáhľa). Pri otáčaní stojí.
    p.speed = p.baseSpeed * (1 + 0.07 * Math.sin(p.clock * 0.37 + p.seedPhase));
    if (p.turnT > 0) { p.speed = 0; return; }
    p.t += p.dir * p.speed * dt;
    const R = S.townRoads[p.road];
    if (!R) { p.speed = 0; return; }
    if (p.t < 0.5) {
      p.t = 0.5;
      placePed(p);
      endTurn(p, IDLE_CURB);
      return;
    }
    if (p.t > R.len - 0.5) {
      p.t = R.len - 0.5;
      placePed(p);
      endTurn(p, IDLE_CURB);
      return;
    }
    p.gait += p.speed * dt * 2.7;
    placePed(p);
  }

  function stepIdle(p, dt) {
    p.speed = 0;
    p.idleT -= dt;
    if (p.idleT <= 0) endIdle(p);
  }

  function stepFlee(p, dt) {
    p.speed = 4.4;
    if (p.turnT > 0) { p.speed = 0; return; }
    p.t += p.dir * p.speed * dt;
    const R = S.townRoads[p.road];
    if (!R) { p.speed = 0; return; }
    if (p.t < 0.5) {
      p.t = 0.5;
      placePed(p);
      fleeTurn(p);
      return;
    }
    if (p.t > R.len - 0.5) {
      p.t = R.len - 0.5;
      placePed(p);
      fleeTurn(p);
      return;
    }
    p.gait += p.speed * dt * 3.1;
    placePed(p);
  }

  function update(dt, px, pz, vehicle = null) {
    if (!meshes) return;
    drewNear = false;
    drewFar = false;
    // onfoot.js volá update BEZ vozidla, keď ide hráč pešo. Netreba meniť
    // signatúru ani nič dopĺňať do main.js — chýbajúce auto = hráč je pešo.
    const onFoot = !vehicle;
    for (let i = 0; i < peds.length; i++) {
      const p = peds[i];
      p.clock += dt;
      p.animTick = (p.animTick + 1) & 3;
      reactToVehicle(p, vehicle);
      updateChat(p);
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
      updateSenses(p, dt, px, pz, vehicle, onFoot);
      if (p.mode === 'flee') {
        p.fleeT -= dt;
        if (p.fleeT <= 0) p.mode = 'walk';
        else stepFlee(p, dt);
      } else if (p.mode === 'idle') {
        stepIdle(p, dt);
      } else {
        if (p.idleCooldown > 0) p.idleCooldown -= dt;
        // Náhodná pauza uprostred chôdze — telefón, cigareta, rozhliadnutie.
        if (p.idleCooldown <= 0 && p.turnT <= 0 && rnd() < dt * 0.28) {
          if (crowded(p)) p.idleCooldown = 1.5 + rnd() * 2;
          else {
            const r = rnd();
            const kind = r < 0.38 ? IDLE_LOOK : r < 0.64 ? IDLE_PHONE
              : r < 0.84 ? IDLE_SMOKE : IDLE_CURB;
            const dur = kind === IDLE_PHONE ? 3.5 + rnd() * 3.5
              : kind === IDLE_LOOK ? 2.0 + rnd() * 3.0
                : kind === IDLE_SMOKE ? 3.0 + rnd() * 3.0 : 2.0 + rnd() * 2.5;
            startIdle(p, kind, dur, true);
          }
        } else if (rnd() < dt * 0.005 && p.turnT <= 0) {
          // vzácne otočenie na mieste — nie teleport, ale viditeľná otočka
          randomTurn(p);
        }
        if (p.mode === 'walk') stepWalk(p, dt);
      }
      if (p.turnT > 0) p.turnT = Math.max(0, p.turnT - dt);
      updateHeading(p, dt);
      updatePose(p, dt);
      const target = p.speed > 0.05 && p.turnT <= 0 ? 1 : 0;
      p.walkBlend += (target - p.walkBlend) * Math.min(1, dt * 9);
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
