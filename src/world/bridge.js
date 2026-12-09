// src/world/bridge.js — DETAILNÁ MOSTNÁ INFRAŠTRUKTÚRA.
//
// Predtým bol most len plochý pás asfaltu, dve modré steny (buildWall) a päť
// betónových kváder pod mostovkou. Tento modul stavia to, čo na moste reálne
// je, a to s minimom draw callov:
//   • zvodidlá New Jersey (profil so skosenou pätou) po oboch stranách — 1 mesh
//   • zábradlie: oceľové rúry + podporné stĺpy (InstancedMesh) — 2 meshe
//   • pozdĺžne oceľové nosníky + priečne vzpery POD mostovkou — 1 mesh
//   • dilatačné škáry v asfalte (InstancedMesh) — 1 mesh
//   • piliere s pätkou, driekom a hlavicou, až na dno koryta — 1 mesh
//   • zakrivené pouličné lampy s ramenom a telesom (InstancedMesh) + šošovky
//     (InstancedMesh s emissívnym materiálom, chytí ich bloom) — 2 meshe
// Spolu 7 draw callov namiesto 7 mesheov, ale s rádovo viac geometriou.
//
// Všetko je statické a MERGED po materiáli (BufferGeometryUtils) alebo
// instancované — žiadny per-frame CPU náklad. Svetlá, tiene, hmla ani fyzika
// sa nedotýkajú: mostovka, jej výška (S.DECK_Y) aj kolízie zostávajú v roads.js.
import * as THREE from 'three';
import { S } from './shared.js';
import { routePose } from './roads.js';
import { driveY, riverBedY } from './height.js';
import { mergeGeometries } from 'three/addons/utils/BufferGeometryUtils.js';
import { RoundedBoxGeometry } from 'three/addons/geometries/RoundedBoxGeometry.js';

const _v = new THREE.Vector3(), _h = { v: 0 };

// ---------- MATERIÁLY (vlastnené týmto modulom, zdieľané všetkými dielmi) ----------
// Pozinkovaná oceľ: svetlá, mierne lesklá — nie zrkadlový chróm.
const steelMat = new THREE.MeshStandardMaterial({ color: 0x9aa2a8, roughness: 0.42, metalness: 0.72, envMapIntensity: 0.95 });
steelMat.userData.shared = true;
// Tmavá konštrukčná oceľ pod mostovkou (nosníky, vzpery).
const beamMat = new THREE.MeshStandardMaterial({ color: 0x4d545a, roughness: 0.55, metalness: 0.62, envMapIntensity: 0.70 });
beamMat.userData.shared = true;
// Dilatačné škáry: čierna guma/ocel s matným povrchom.
const jointMat = new THREE.MeshStandardMaterial({ color: 0x2b2e31, roughness: 0.68, metalness: 0.35 });
jointMat.userData.shared = true;

// ---------- POMOCNÉ ----------
// Bočný smer trasy v danom bode (rovnaká konvencia ako buildStrip v roads.js).
function sideDir(h) { return [-Math.cos(h), Math.sin(h)]; }

// Yaw, pri ktorom lokálna os +X smeruje pozdĺž bočného smeru trasy.
function lateralYaw(h) { return Math.atan2(-Math.sin(h), -Math.cos(h)); }

// Zlúči zoznam geometrií bez ohľadu na to, či sú indexované. RoundedBoxGeometry
// (hlavice pilierov, telesá lámp) je NEindexovaná, kým valce/boxy indexované —
// mergeGeometries také dve geometrie odmietne. Preto sa všetko najprv zjednotí
// na non-indexed (statické diely, nárast vrcholov je zanedbateľný).
function mergeAll(list) {
  const norm = list.map((g) => (g.index ? g.toNonIndexed() : g));
  const merged = mergeGeometries(norm);
  for (let i = 0; i < norm.length; i++) {
    if (norm[i] !== list[i]) norm[i].dispose();
    list[i].dispose();
  }
  if (!merged) console.warn('[most] merge geometrií zlyhal — diel sa nevykreslí');
  return merged;
}

// Zloží kus geometrie na svetovú pozíciu (statické diely pred merge).
function place(geo, x, y, z, ry) {
  geo.rotateY(ry || 0);
  geo.translate(x, y, z);
  return geo;
}

// Sweep uzavretého profilu pozdĺž trasy. `profile` je pole [bočnýPosun, y]
// v poradí proti smeru hodinových ručičiek (v rovine bočnica/výška).
// `lat` posunie celý profil nabok, `yFn(s,x,z)` vráti výšku mostovky.
// Výsledok je uzavretý (s čelnými viečkami), takže sa dá overiť znamienko
// objemu a pri potrebe prehodiť winding — žiadne čierne plochy zvnútra.
function sweep(s0, s1, step, lat, profile, yFn) {
  const n = Math.max(2, Math.ceil((s1 - s0) / step) + 1);
  const P = profile.length;
  const pos = [];
  const uv = [];
  const idx = [];
  // obvod profilu v metroch (V-koordináta textúry betónu)
  const perim = [0];
  for (let p = 1; p <= P; p++) {
    const a = profile[p - 1], b = profile[p % P];
    perim.push(perim[p - 1] + Math.hypot(b[0] - a[0], b[1] - a[1]));
  }
  let along = 0, prevX = 0, prevZ = 0;
  for (let i = 0; i < n; i++) {
    const s = s0 + (s1 - s0) * (i / (n - 1));
    routePose(s, _v, _h, 0);
    const h = _h.v;
    const d = sideDir(h);
    const y = yFn(s, _v.x, _v.z);
    if (i > 0) along += Math.hypot(_v.x - prevX, _v.z - prevZ);
    prevX = _v.x; prevZ = _v.z;
    for (let p = 0; p < P; p++) {
      const off = lat + profile[p][0];
      pos.push(_v.x + d[0] * off, y + profile[p][1], _v.z + d[1] * off);
      // UV v metroch ×0,25 (dlažba 4 m) — rovnaké meradlo ako betón inde.
      uv.push(along * 0.25, perim[p] * 0.25);
    }
  }
  for (let i = 0; i < n - 1; i++) {
    const a0 = i * P, b0 = (i + 1) * P;
    for (let p = 0; p < P; p++) {
      const p2 = (p + 1) % P;
      const a = a0 + p, b = a0 + p2, c = b0 + p, e = b0 + p2;
      idx.push(a, b, c, b, e, c);
    }
  }
  // Viečka (stred profilu) — konce barrieru nesmú byť otvorené.
  const base = n * P;
  let cx = 0, cy = 0, cz = 0;
  for (let p = 0; p < P; p++) {
    cx += pos[p * 3]; cy += pos[p * 3 + 1]; cz += pos[p * 3 + 2];
  }
  pos.push(cx / P, cy / P, cz / P);
  uv.push(along * 0.25, 0);
  const base2 = base + 1;
  let ex = 0, ey2 = 0, ez = 0;
  const lastRing = (n - 1) * P;
  for (let p = 0; p < P; p++) {
    ex += pos[(lastRing + p) * 3];
    ey2 += pos[(lastRing + p) * 3 + 1];
    ez += pos[(lastRing + p) * 3 + 2];
  }
  pos.push(ex / P, ey2 / P, ez / P);
  uv.push(along * 0.25, 0);
  for (let p = 0; p < P; p++) {
    const p2 = (p + 1) % P;
    idx.push(base, p2, p);                    // zadné viečko (proti smeru)
    idx.push(base2, lastRing + p, lastRing + p2); // predné viečko
  }
  // Orientácia: znamienko objemu uzavretej siete. Ak je záporné, sú všetky
  // trojuholníky obrátené a treba prehodiť poradie.
  let vol = 0;
  for (let t = 0; t < idx.length; t += 3) {
    const a = idx[t] * 3, b = idx[t + 1] * 3, c = idx[t + 2] * 3;
    vol += pos[a] * (pos[b + 1] * pos[c + 2] - pos[b + 2] * pos[c + 1])
         - pos[a + 1] * (pos[b] * pos[c + 2] - pos[b + 2] * pos[c])
         + pos[a + 2] * (pos[b] * pos[c + 1] - pos[b + 1] * pos[c]);
  }
  if (vol < 0) {
    for (let t = 0; t < idx.length; t += 3) {
      const q = idx[t + 1]; idx[t + 1] = idx[t + 2]; idx[t + 2] = q;
    }
  }
  const g = new THREE.BufferGeometry();
  g.setAttribute('position', new THREE.Float32BufferAttribute(pos, 3));
  g.setAttribute('uv', new THREE.Float32BufferAttribute(uv, 2));
  g.setIndex(idx);
  g.computeVertexNormals();
  return g;
}

// ---------- PROFILY ----------
// New Jersey zvodidlo: 0,86 m vysoké, päta 0,62 m, hore sa zužuje na 0,22 m.
// (Slovenské mosty majú presne tento profil — nie hladkú stenu.)
const JERSEY = [
  [-0.31, 0.00], [0.31, 0.00], [0.31, 0.10], [0.18, 0.30],
  [0.11, 0.55], [0.11, 0.86], [-0.11, 0.86], [-0.11, 0.55],
  [-0.18, 0.30], [-0.31, 0.10],
];
// Kruhový profil zábradlia (8 uhlov stačí — rúra je 10 cm).
function circleProfile(r, cy) {
  const p = [];
  for (let k = 0; k < 8; k++) {
    const a = k / 8 * Math.PI * 2;
    p.push([Math.cos(a) * r, cy + Math.sin(a) * r]);
  }
  return p;
}
// Obdĺžnikový profil nosníka (bočnica × výška).
function rectProfile(w, y0, y1) {
  return [[-w / 2, y0], [w / 2, y0], [w / 2, y1], [-w / 2, y1]];
}

// ---------- HLAVNÝ BUILDER ----------
export function buildBridgeDetails(scene) {
  if (!scene || S.bridgeS1 <= S.bridgeS0) return null;
  const s0 = S.bridgeS0, s1 = S.bridgeS1;
  const span = s1 - s0;
  const railS0 = Math.max(0, s0 - S.RAMP_LEN);
  const railS1 = Math.min(S.routeLen, s1 + S.RAMP_LEN);
  const deckY = (s, x, z) => driveY(x, z, s, 0);
  const bridgeY = () => S.DECK_Y;
  const out = new THREE.Group();
  out.name = 'bridgeDetails';
  let draws = 0;

  // 1) ZVODIDLÁ NEW JERSEY — po oboch stranách celého mosta aj nájazdov.
  //    Na moste sedia na chodníku (+6 cm), na rampách na vozovke.
  const barriers = [];
  for (const side of [-1, 1]) {
    const g = sweep(railS0, railS1, 3, side * 4.18, JERSEY,
      (s, x, z) => deckY(s, x, z) + 0.06);
    barriers.push(g);
  }
  const barrierGeo = mergeAll(barriers);
  const barrierMesh = new THREE.Mesh(barrierGeo, S.MAT.pillar);
  barrierMesh.castShadow = true;
  barrierMesh.receiveShadow = true;
  out.add(barrierMesh); draws++;

  // 2) ZÁBALDRLIE: dve oceľové rúry + nosníky pod mostovkou + priečne vzpery
  //    → jeden steel mesh.
  const steelParts = [];
  for (const side of [-1, 1]) {
    // horná rúčka a stredná rúra (GTA mostné zábradlie má dve línie)
    steelParts.push(sweep(s0, s1, 4, side * 4.28, circleProfile(0.05, 1.10), bridgeY));
    steelParts.push(sweep(s0, s1, 4, side * 4.28, circleProfile(0.032, 0.62), bridgeY));
    // pozdĺžny nosník pod mostovkou pri okraji
    steelParts.push(sweep(s0, s1, 4, side * 3.55, rectProfile(0.30, -1.20, -0.62), bridgeY));
  }
  // priečne vzpery medzi nosníkmi (každých 12 m) — pod mostovkou
  const braceCount = Math.max(2, Math.round(span / 12));
  for (let k = 0; k <= braceCount; k++) {
    const s = s0 + span * (k / braceCount);
    routePose(s, _v, _h, 0);
    const h = _h.v;
    const yaw = lateralYaw(h);
    const w = new THREE.BoxGeometry(7.0, 0.22, 0.16);
    steelParts.push(place(w, _v.x, S.DECK_Y - 0.90, _v.z, yaw));
  }
  const steelGeo = mergeAll(steelParts);
  const steelMesh = new THREE.Mesh(steelGeo, beamMat);
  steelMesh.castShadow = true;
  out.add(steelMesh); draws++;

  // 3) PODPORNÉ STĹPY zábradlia — instancované (rovnaký diel ~120×).
  const postParts = [
    place(new THREE.BoxGeometry(0.075, 1.06, 0.075), 0, 0.55, 0),
    place(new THREE.BoxGeometry(0.24, 0.045, 0.16), 0, 0.03, 0),
    // výstužný klin pod rúčkou
    place(new THREE.BoxGeometry(0.10, 0.20, 0.055), 0, 1.05, 0),
  ];
  const postGeo = mergeAll(postParts);
  const postStep = 4;
  const postPerSide = Math.floor(span / postStep) + 1;
  const posts = new THREE.InstancedMesh(postGeo, steelMat, postPerSide * 2);
  posts.castShadow = true;
  const m4 = new THREE.Matrix4(), q = new THREE.Quaternion(), pv = new THREE.Vector3();
  const sv = new THREE.Vector3(1, 1, 1);
  let pi = 0;
  for (const side of [-1, 1]) {
    for (let k = 0; k < postPerSide; k++) {
      const s = s0 + (span * k) / Math.max(1, postPerSide - 1);
      routePose(s, _v, _h, 0);
      const h = _h.v, d = sideDir(h);
      const x = _v.x + d[0] * (4.28 * side), z = _v.z + d[1] * (4.28 * side);
      q.setFromAxisAngle(new THREE.Vector3(0, 1, 0), lateralYaw(h));
      pv.set(x, S.DECK_Y + 0.06, z);
      m4.compose(pv, q, sv);
      posts.setMatrixAt(pi++, m4);
    }
  }
  posts.instanceMatrix.needsUpdate = true;
  posts.computeBoundingSphere();
  out.add(posts); draws++;

  // 4) DILATAČNÉ ŠKÁRY — oceľové pásy cez celú šírku mostovky.
  const jointStep = Math.max(18, span / 9);
  const joints = [];
  const jointPositions = [];
  for (let s = s0 + jointStep * 0.5; s < s1; s += jointStep) {
    routePose(s, _v, _h, 0);
    const h = _h.v;
    joints.push(place(new THREE.BoxGeometry(8.4, 0.03, 0.16),
      _v.x, S.DECK_Y + 0.006, _v.z, lateralYaw(h)));
    // drobné skrutky po okrajoch (škára je vidieť zblízka)
    for (const off of [-3.2, -1.6, 0, 1.6, 3.2]) {
      const d = sideDir(h);
      joints.push(place(new THREE.CylinderGeometry(0.035, 0.035, 0.05, 6),
        _v.x + d[0] * off, S.DECK_Y + 0.025, _v.z + d[1] * off, 0));
    }
    jointPositions.push(s);
  }
  const jointGeo = mergeAll(joints);
  const jointMesh = new THREE.Mesh(jointGeo, jointMat);
  out.add(jointMesh); draws++;

  // 5) PILIERE + ABUTMENTY (betón, 1 mesh). Driek sa smerom dole rozširuje,
  //    hlavica prenáša zaťaženie do mostovky, pätka sedí na dne koryta.
  const pierParts = [];
  const pierN = 5;
  for (let k = 0; k < pierN; k++) {
    const s = s0 + span * (0.10 + k * 0.19);
    routePose(s, _v, _h, 0);
    const h = _h.v, d = sideDir(h);
    const yaw = lateralYaw(h);
    const bed = riverBedY(_v.x, _v.z) - 1.2;
    const top = S.DECK_Y - 0.62;
    const capTop = S.DECK_Y - 0.06;
    // hlavica
    pierParts.push(place(new RoundedBoxGeometry(7.6, 0.55, 2.3, 2, 0.12),
      _v.x, (capTop + top) * 0.5, _v.z, yaw));
    // dva drieky (nie jeden monolit — most má dve nohy)
    for (const side of [-1, 1]) {
      const cx = _v.x + d[0] * side * 2.5, cz = _v.z + d[1] * side * 2.5;
      const hgt = Math.max(1.0, top - bed);
      const col = new THREE.CylinderGeometry(0.72, 0.98, hgt, 10);
      pierParts.push(place(col, cx, (top + bed) * 0.5, cz, 0));
      // pätka
      pierParts.push(place(new THREE.BoxGeometry(2.6, 0.7, 2.6), cx, bed + 0.35, cz, yaw));
    }
  }
  // Abutmenty (konce mosta): šikmé krídla zapustené do brehu.
  for (const end of [s0, s1]) {
    routePose(end, _v, _h, 0);
    const h = _h.v, d = sideDir(h);
    const yaw = lateralYaw(h);
    const abY = driveY(_v.x, _v.z, end, 0) - 1.5;
    for (const side of [-1, 1]) {
      const x = _v.x + d[0] * side * 5.2, z = _v.z + d[1] * side * 5.2;
      const wing = new THREE.BoxGeometry(6.5, 3.2, 1.1);
      wing.rotateY(yaw + side * 0.42);
      wing.translate(x, abY + 1.6, z);
      pierParts.push(wing);
    }
  }
  const pierGeo = mergeAll(pierParts);
  const pierMesh = new THREE.Mesh(pierGeo, S.MAT.pillar);
  pierMesh.castShadow = true;
  pierMesh.receiveShadow = true;
  out.add(pierMesh); draws++;

  // 6) POULIČNÉ LAMPY: zvislý stĺp, zakrivené rameno nad vozovku, teleso.
  //    Jedna geometria → InstancedMesh; lokalná +X mieri do stredu cesty.
  const lampParts = [];
  lampParts.push(place(new THREE.CylinderGeometry(0.20, 0.26, 0.34, 10), 0, 0.17, 0));
  lampParts.push(place(new THREE.CylinderGeometry(0.075, 0.12, 6.4, 10), 0, 3.55, 0));
  const armCurve = new THREE.QuadraticBezierCurve3(
    new THREE.Vector3(0, 6.72, 0),
    new THREE.Vector3(0.15, 7.55, 0),
    new THREE.Vector3(1.85, 7.30, 0));
  lampParts.push(new THREE.TubeGeometry(armCurve, 10, 0.055, 6, false));
  lampParts.push(place(new RoundedBoxGeometry(0.62, 0.17, 0.30, 2, 0.05), 1.92, 7.23, 0));
  const lampGeo = mergeAll(lampParts);

  // rozostup 34 m, strany sa striedajú
  const lampList = [];
  for (let s = s0 + 16; s < s1 - 4; s += 34) lampList.push(s);
  const lampMesh = new THREE.InstancedMesh(lampGeo, steelMat, lampList.length);
  lampMesh.castShadow = true;
  // Šošovka je dieťa telesa lampy: geometriu posunieme do lokálneho stredu
  // hlavice (rovnaká matica inštancie ako stĺp), takže netreba druhý buffer.
  const lensGeo = new THREE.BoxGeometry(0.44, 0.045, 0.22);
  lensGeo.translate(1.92, 7.125, 0);
  const lensMesh = new THREE.InstancedMesh(lensGeo, S.MAT.lampOn, lampList.length);
  let li = 0;
  for (const s of lampList) {
    routePose(s, _v, _h, 0);
    const h = _h.v, d = sideDir(h);
    const side = (li & 1) ? 1 : -1;
    const x = _v.x + d[0] * side * 3.50;
    const z = _v.z + d[1] * side * 3.50;
    // +X rámu musí mieriť k osi cesty: pre stranu + je to −bočný smer, pre − je +bočný.
    const yaw = side > 0 ? h : h + Math.PI;
    q.setFromAxisAngle(new THREE.Vector3(0, 1, 0), yaw);
    pv.set(x, S.DECK_Y + 0.06, z);
    m4.compose(pv, q, sv);
    lampMesh.setMatrixAt(li, m4);
    // šošovka sedí pod telesom (lokálne +X = 1.92 m nad vozovkou)
    lensMesh.setMatrixAt(li, m4);
    li++;
  }
  lampMesh.instanceMatrix.needsUpdate = true;
  lampMesh.computeBoundingSphere();
  lensMesh.instanceMatrix.needsUpdate = true;
  lensMesh.computeBoundingSphere();
  out.add(lampMesh); draws++;
  out.add(lensMesh); draws++;

  scene.add(out);
  console.info('[most] infraštruktúra: ' + draws + ' meshov · zvodidlá, zábradlie '
    + (postPerSide * 2) + ' stĺpov, ' + pierN + ' pilierov, ' + lampList.length
    + ' lámp, škáry ' + jointPositions.length);
  return out;
}
