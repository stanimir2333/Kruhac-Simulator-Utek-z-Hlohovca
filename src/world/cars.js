// src/world/cars.js — meše auta hráča (src/ai/traffic.js instancuje civilistov).
// (buildTrafficMesh/buildPoliceMesh/flashBars odstránené: nikto ich nevolal;
//  civilisti idú cez InstancedMesh v traffic.js, polícia je mŕtva.)
// B29: druhé auto — RX-7 FD. buildPlayerMesh(color, carId) si vyberie detail
// podľa katalógu CARS (src/core/config.js); kolízny obdĺžnik zostáva zdieľaný
// (CAR_HW/CAR_HL vo vehicle.js) — obidve autá sú kompaktnej rovnakej stopy.
import * as THREE from 'three';
import { S } from './shared.js';
// B31: RoundedBoxGeometry = BoxGeometry s hoblovanými hranami (bevel). Hlavné
// hmoty karosérie (spodok, kapota, Hatchback, strecha) mali podľa PBR oster
// tvrdé 90° hrany — odraz PMREM okolia sa na nich lámal čiarovo a profil auta
// pôsobil "kartónovo". Zaoblene hraná hmota drží EXAKTNE rovnaké rozmery aj
// pozicie (kolidéry a usadenie dielov sa nemenia), len hrany dostane 6–12 cm polomer.
import { RoundedBoxGeometry } from 'three/addons/geometries/RoundedBoxGeometry.js';
import { mergeGeometries } from 'three/addons/utils/BufferGeometryUtils.js';
import { OBJLoader } from 'three/addons/loaders/OBJLoader.js';
// B32: karoséria nie je zložená z kváder — je to loftovaný trup (priečne rezy
// sa plynule menia v šírke/výške), takže blatníky sa vydúvajú nad kolesá a nos
// aj chvost sa zvažujú. Jeden BufferGeometry = 1 draw call.
import { buildBodyGeo, buildWheelArches, OCTAVIA_BODY, RX7_BODY } from './carbody.js';

// B31: RoundedBoxGeometry = BoxGeometry s hoblinami na hranách (bevel).
// Hlavné hmoty karosérie (spodok, kapota, hatch, strecha) mali tvrdé 90° hrany
// — odraz PMREM okolia sa na nich lámal čiarovo a auto pôsobilo "kartónovo".
// Zaoblená hmota drží EXAKTNE rovnaké rozmery aj pozície (kolízne OBB a usad-
// zovanie dielov sa nemení), mení sa len polomer hrany. Poistenie: polomer je
// vždy ≤ polovica najmenšieho rozmeru, inak by RoundedBoxGeometry protrhla sieť.
function rbox(w, h, d, r, seg = 3) {
  const rr = Math.max(0.005, Math.min(r, w / 2 - 0.01, h / 2 - 0.01, d / 2 - 0.01));
  return new RoundedBoxGeometry(w, h, d, seg, rr);
}

// Octavia I je skladaná z jednoduchých dielov. Pravidlo usadenia: ozdobný diel je
// vždy 1–3 cm zapustený do nosného (drží bez medzery) a 2–4 cm trčí von (je vidieť).
// Žiadne dve líce nesmú byť koplanárne (z-fighting) a dutiny (vidieť skrz auto).
const roofGeo = rbox(1.62, 0.13, 1.5, 0.05);
const sideGlassGeo = rbox(0.035, 0.63, 1.42, 0.016, 2);
const screenGeo = rbox(1.5, 0.055, 0.7, 0.024, 2);
const rearScreenGeo = rbox(1.45, 0.055, 0.8, 0.024, 2);
const windowPillarGeo = rbox(0.05, 0.57, 0.07, 0.018, 2);
const doorSeamGeo = new THREE.BoxGeometry(0.012, 0.22, 0.012);
const sideSillGeo = rbox(0.04, 0.08, 1.68, 0.015, 2);
const grilleBarGeo = rbox(0.40, 0.018, 0.02, 0.007, 2);
const cowlFGeo = rbox(1.6, 0.08, 0.3, 0.03, 2);
const cowlRGeo = rbox(1.5, 0.07, 0.44, 0.03, 2);
const bumperGeo = rbox(1.84, 0.14, 0.12, 0.045, 2);
const grilleGeo = new THREE.BoxGeometry(0.5, 0.22, 0.08);
const trimGeo = new THREE.BoxGeometry(0.04, 0.055, 3.4);
const plateGeo = new THREE.BoxGeometry(0.48, 0.12, 0.025);
const badgeGeo = new THREE.BoxGeometry(0.12, 0.12, 0.035);
const tdiGeo = new THREE.BoxGeometry(0.34, 0.065, 0.025);
const mirrorStalkGeo = new THREE.BoxGeometry(0.12, 0.04, 0.1);
const mirrorHeadGeo = rbox(0.07, 0.14, 0.16, 0.025, 2);
const handleGeo = new THREE.BoxGeometry(0.03, 0.035, 0.18);
const seatBaseGeo = rbox(0.58, 0.20, 0.62, 0.07, 3);
const seatBackGeo = rbox(0.58, 0.62, 0.16, 0.06, 3);
// RX-7 má omnoho nižšiu kabínu (strecha 1,26 vs 1,53 u Octavie) — pôvodná
// opierka z Octavie (výška 0,62) jej trčala von strechou do 1,57. Športová
// opierka je kratšia, aby sedadlá zostali vo vnútri kabíny.
const seatBackSportGeo = rbox(0.58, 0.34, 0.16, 0.05, 3);
const dashGeo = rbox(1.34, 0.22, 0.28, 0.04, 2);
const steeringGeo = new THREE.TorusGeometry(0.16, 0.018, 8, 18);
// Kolesá: viac segmentov valca (32/24 namiesto 24/20) — okraj pneu aj ráfika
// pri pohľade zblízka nepôsobi ako oholený mnohouholník. Totočenie (syncMesh:
// spin) sa segmentmi nijako nemení.
// GTA IV pneu: valcový behúň + dva torusy na bokoch (zaoblená bočnica — pneu
// nie je ostrý valec, ale plná bučka). Všetko zlíšené do JEDNEJ geometrie:
// koleso ostáva 1 meshe/1 draw call a točí sa tou istou maticou.
const wheelParts = [new THREE.CylinderGeometry(0.33, 0.33, 0.26, 32)];
for (const sy of [-0.085, 0.085]) {
  const tw = new THREE.TorusGeometry(0.305, 0.045, 8, 28);
  tw.rotateX(Math.PI / 2);   // okruh okolo osi kolesa (Y)
  tw.translate(0, sy, 0);
  wheelParts.push(tw);
}
// B32: priečne zárezy behúňa — bez nich je pneu z blízka hladký čierny valec.
// 30 klinov mierne nad polomerom (6 mm) vytvorí vzor, ktorý sa pri točení
// striedavo chytá svetla; sú súčasťou tej istej geometrie (0 draw callov).
const treadGeo = new THREE.BoxGeometry(0.020, 0.250, 0.070);
for (let k = 0; k < 30; k++) {
  const tr = treadGeo.clone();
  tr.translate(0.328, 0, 0);
  tr.rotateY(k * Math.PI * 2 / 30);
  wheelParts.push(tr);
}
treadGeo.dispose();
const wheelGeo = mergeGeometries(wheelParts);
for (const gp of wheelParts) gp.dispose();
// Ráfik = zliatok: valec + 5 lúčov + stredový poklop v JEDNEJ geometrii
// (lúče sa točia spolu s kolesom — rovnaká matica, nula ďalších draw callov).
const rimParts = [new THREE.CylinderGeometry(0.19, 0.19, 0.24, 24)];
for (let s5 = 0; s5 < 5; s5++) {
  const sp = new THREE.BoxGeometry(0.20, 0.20, 0.035); // (radiálne, axiálne, tenké)
  sp.translate(0.09, 0, 0);                            // lúč vyrastá z huba
  sp.rotateY(s5 * Math.PI * 2 / 5);                    // ventilátor okolo osi Y
  rimParts.push(sp);
}
rimParts.push(new THREE.CylinderGeometry(0.055, 0.055, 0.27, 10));
// Brzdový kotúč (viditeľný cez lúče) + vonkajší okraj ráfika
rimParts.push(new THREE.CylinderGeometry(0.17, 0.17, 0.04, 20));
const rimLip = new THREE.TorusGeometry(0.19, 0.012, 8, 24);
rimLip.rotateX(Math.PI / 2);
rimLip.translate(0, 0.11, 0);
rimParts.push(rimLip);
const rimLip2 = rimLip.clone();
rimLip2.translate(0, -0.22, 0);
rimParts.push(rimLip2);
const rimGeo = mergeGeometries(rimParts);
for (const gp of rimParts) gp.dispose();
const exhaustGeo = new THREE.CylinderGeometry(0.045, 0.045, 0.16, 16);
const antennaGeo = new THREE.CylinderGeometry(0.012, 0.012, 0.34, 8);
// Svetlá: jemne zaoblená šošovka — tvrdý kváder lámal odraz okolia po jednej
// hrane na každej ploche; emissive jas (bloom) zostáva rovnaký.
const headGeo = rbox(0.34, 0.2, 0.12, 0.03, 2);
const tailGeo = rbox(0.3, 0.16, 0.12, 0.03, 2);
// 3D kryty svetiel (GTA IV): tmavá bezla za šošovkou + sériové svetlá v jednom
// bloku — smerovka (amber) a spätné svetlo (biele). Materiály sú SHARED.
const headBezelGeo = rbox(0.40, 0.26, 0.07, 0.02, 1);
const tailBezelGeo = rbox(0.38, 0.24, 0.07, 0.02, 1);
const turnGeo = new THREE.BoxGeometry(0.13, 0.075, 0.06);
const revGeo = new THREE.BoxGeometry(0.12, 0.065, 0.06);
// Tlmič brzdy (kliešta): statická súčiastka — netočí sa s kolesom.
const caliperGeo = rbox(0.09, 0.17, 0.10, 0.02, 1);
// Lip spojlera na hrane kufru (Octavia RS).
const spoilerGeo = rbox(1.44, 0.05, 0.17, 0.02, 1);
// Emisívne svetlá: HDR jas (intensity > 1) → chytí ich prahový bloom. Predok = +z.
// Materiály sú SHARED cez obidve autá (dispose ich neprepaľuje — pozri disposeCarMesh).
const headMat = new THREE.MeshStandardMaterial({ color: 0x222222, emissive: 0xffe3b0, emissiveIntensity: 4.0 });
headMat.userData.shared = true;
const tailMat = new THREE.MeshStandardMaterial({ color: 0x220000, emissive: 0xff2418, emissiveIntensity: 2.5 });
tailMat.userData.shared = true;
// Sériové svetlá + kryty — SHARED (dispose ich neprepaľuje).
const turnMat = new THREE.MeshStandardMaterial({ color: 0x3a2008, emissive: 0xff9a1e, emissiveIntensity: 1.3, roughness: 0.3, metalness: 0.1 });
turnMat.userData.shared = true;
const revMat = new THREE.MeshStandardMaterial({ color: 0xc9c9c2, emissive: 0xffffff, emissiveIntensity: 0.22, roughness: 0.3, metalness: 0.05 });
revMat.userData.shared = true;
const bezelMat = new THREE.MeshStandardMaterial({ color: 0x0d0f11, roughness: 0.55, metalness: 0.35 });
bezelMat.userData.shared = true;
const caliperMat = new THREE.MeshStandardMaterial({ color: 0x8a1f1f, roughness: 0.5, metalness: 0.35 });
caliperMat.userData.shared = true;

// ---------- RX-7 FD: šírka 1,85 m, dĺžka 4,30 m, výška 1,23 m ----------
// Nosné hmoty taktiež s hoblovanou hranou (rovnaký vzor ako Octavia vyššie).
const rxRoofGeo = rbox(1.42, 0.09, 1.05, 0.03, 2);
const rxGlassGeo = rbox(1.40, 0.05, 0.78, 0.022, 2);
const rxHatchGlassGeo = rbox(1.36, 0.05, 0.85, 0.022, 2);
const rxSideGlassGeo = rbox(0.035, 0.36, 1.05, 0.016, 2);
const rxWindowPillarGeo = rbox(0.05, 0.32, 0.06, 0.016, 2);
const rxDoorSeamGeo = new THREE.BoxGeometry(0.012, 0.18, 0.012);
const rxSillGeo = rbox(0.04, 0.08, 1.68, 0.015, 2);
const rxWingGeo = rbox(1.58, 0.05, 0.34, 0.02, 2);
const rxStalkGeo = new THREE.BoxGeometry(0.06, 0.18, 0.10);
const rxPopGeo = rbox(0.40, 0.06, 0.26, 0.018, 2);
const rxHeadGeo = rbox(0.24, 0.05, 0.18, 0.016, 2);
const rxTailGeo = rbox(0.40, 0.14, 0.08, 0.022, 2);
const rxExhaustGeo = new THREE.CylinderGeometry(0.05, 0.05, 0.14, 14);
const rxMirrorStGeo = new THREE.BoxGeometry(0.10, 0.035, 0.08);
const rxMirrorHGeo = new THREE.BoxGeometry(0.065, 0.10, 0.13);

function lights(parent, y, frontZ) {
  for (const sx of [-1, 1]) {
    // Svetlo je chrbtom v karosérii (2,05 < 2,08) a čelom 3 cm pred nárazníkom (2,18).
    // 3D kryt: tmavá bezla za šošovkou + smerovka/spätné svetlo v bloku vedla.
    box(parent, headBezelGeo, bezelMat, sx * 0.71, y, frontZ - 0.045);
    const h = new THREE.Mesh(headGeo, headMat);
    h.position.set(sx * 0.71, y, frontZ);
    parent.add(h);
    box(parent, turnGeo, turnMat, sx * 0.44, y - 0.02, frontZ);
    box(parent, tailBezelGeo, bezelMat, sx * 0.71, y + 0.02, -frontZ + 0.045);
    const t = new THREE.Mesh(tailGeo, tailMat);
    t.position.set(sx * 0.71, y + 0.02, -frontZ);
    parent.add(t);
    box(parent, turnGeo, turnMat, sx * 0.44, y, -frontZ);
    box(parent, revGeo, revMat, sx * 0.30, y - 0.01, -frontZ);
  }
}

function std(color, rough = 0.55, metal = 0.3) {
  return new THREE.MeshStandardMaterial({ color, roughness: rough, metalness: metal });
}

// B31: LAK hráča = MeshPhysicalMaterial s clearcoat. Obyčajný Standard
// (roughness 0.55) pôsobil matne — odraz okolia sa strácal pod difúziou.
// Dve vrstvy (farba + transparentný lak s vlastnou drsnosťou) dávajú
// auto-panelu reálnu logiku: ostré odrazy oblohy na poliach plus mäkká
// difúzia navyše. Náklad je per-fragment na 2 hráčových autách; AI (instan-
// covaná) jazdi ďalej na lacnom Standard.
function carPaint(color) {
  return new THREE.MeshPhysicalMaterial({
    color, roughness: 0.30, metalness: 0.55,
    clearcoat: 1.0, clearcoatRoughness: 0.05, envMapIntensity: 1.3,
  });
}

function carGlass() {
  return new THREE.MeshPhysicalMaterial({
    color: 0x142638, roughness: 0.08, metalness: 0.08, clearcoat: 0.65,
    clearcoatRoughness: 0.04, envMapIntensity: 1.6, transparent: true, opacity: 0.62,
    depthWrite: false,
  });
}

function addInterior(parent, sport = false) {
  // Svetlejšia látka (nielen čierna): cez tónované sklo musí byť vidieť, že
  // kabína má sedadlá — inak je zo zadu len čierna diera.
  const upholstery = std(sport ? 0x1c1f22 : 0x3d3a35, 0.88, 0.02);
  // Kabína nemá vlastné svetlo a cez tónované sklo je v tieni takmer čierna.
  // Slabý emissive na látke (nie na palubovke) udrží sedadlá čitateľné.
  upholstery.emissive.setHex(0x241d17);
  upholstery.emissiveIntensity = 0.45;
  const dash = std(0x15191d, 0.62, 0.08);
  const trim = std(sport ? 0xa9afb6 : 0x777d84, 0.30, 0.60);
  const z = sport ? -0.20 : -0.28;
  // RX-7: podlaha je v 0,80 a strecha už v 1,26 — sedadlá musia byť posadené
  // nižšie, inak opierky prechádzajú strešným panelom. Octavia: podlaha 0,87,
  // strecha 1,53, takže tam sedadlá zostávajú na pôvodných 0,98 / 1,26.
  const baseY = sport ? 0.90 : 0.98;
  const backY = sport ? 0.99 : 1.26;
  const backGeo = sport ? seatBackSportGeo : seatBackGeo;
  for (const sx of [-1, 1]) {
    box(parent, seatBaseGeo, upholstery, sx * 0.38, baseY, z, true);
    box(parent, backGeo, upholstery, sx * 0.38, backY, z - 0.23, true);
  }
  box(parent, dashGeo, dash, 0, 1.17, 0.54, true);
  const wheel = new THREE.Mesh(steeringGeo, trim);
  wheel.position.set(-0.38, 1.24, 0.33);
  wheel.rotation.x = 0.20;
  parent.add(wheel);
}

function wheels(parent, shell, zf = 1.35, zr = -1.35, rimColor = 0xc9cdcb) {
  const list = [];
  const mat = std(0x141414, 0.9, 0.1);
  const rimMat = std(rimColor, 0.38, 0.45);
  rimMat.envMapIntensity = 0.8; // ráfik je leštený kov — odraz oblohy živý
  for (const [sx, sz] of [[-1, 1], [1, 1], [-1, -1], [1, -1]]) {
    const z = sz > 0 ? zf : zr;
    // Každé koleso je skupina: vonkajší Group sa natáča podľa riadenia (A/D),
    // vnútorné meshe sa točia okolo osi X. Bez skupiny by sa yaw a spin
    // miešali v jednej Euler-rotácii a koleso by sa pri zatočení prevrátilo.
    const wg = new THREE.Group();
    wg.position.set(sx * 0.82, 0.33, z);
    const w = new THREE.Mesh(wheelGeo, mat);
    w.rotation.z = Math.PI / 2;   // os valca Y → svetové X (os kolesa)
    w.castShadow = true;
    wg.add(w);
    // Ráfik je užší než pneu (0,24 < 0,26) — netrčí do boku z bočnice.
    const rim = new THREE.Mesh(rimGeo, rimMat);
    rim.rotation.z = Math.PI / 2;
    rim.position.x = sx * 0.005;  // 5 mm von z bočnice
    wg.add(rim);
    parent.add(wg);
    // Tlmič brzdy je STATICKÝ (netočí sa) — patrí do `shell`, takže sa pri
    // merge zlúči do jedného meshu s ostatnými kliešťami (4 → 1 draw call).
    // Sedí za lúčmi ráfika, vidno ho cez rebrá.
    box(shell, caliperGeo, caliperMat, sx * 0.80, 0.33, z + (sz > 0 ? 0.13 : -0.13));
    list.push({ g: wg, spin: [w, rim], front: sz > 0 });
  }
  return list;
}

function box(parent, geo, mat, x, y, z, shadow = false) {
  const mesh = new THREE.Mesh(geo, mat);
  mesh.position.set(x, y, z);
  mesh.castShadow = shadow;
  parent.add(mesh);
  return mesh;
}

// Tmavý podbeh (statický materiál zdieľaný oboma autami).
const wellMat = new THREE.MeshStandardMaterial({ color: 0x07080a, roughness: 0.98, metalness: 0.0 });
wellMat.userData.shared = true;

// Kolesové jamky + lem blatníka. Dve geometrie pre 4 kolesá = 2 meshe namiesto 8.
function addWheelArches(parent, wheelZ, axleY, hw, bodyMat) {
  const { wells, lips } = buildWheelArches(wheelZ, axleY, hw);
  const wg = mergeGeometries(wells);
  const lg = mergeGeometries(lips);
  for (const g of wells) g.dispose();
  for (const g of lips) g.dispose();
  if (wg) parent.add(new THREE.Mesh(wg, wellMat));
  if (lg) parent.add(new THREE.Mesh(lg, bodyMat));
}

// ---------- ZLÚČENIE STATICKÝCH DIELOV KAROSÉRIE ----------
// Procedurálne auto bolo ~60 samostatných Mesh-ov = ~60 draw callov len pre
// hráča. Všetky diely karosérie sú statické (kolesá sú mimo `shell`), takže sa
// dajú zlúčiť PER MATERIÁL do jedného meshu: lak, sklo, čierny plast, chróm,
// svetlá…  Zostane ~8 draw callov a rovnaký vzhľad. Kolesá sa NESMÚ zlučovať
// (točia sa) — sú v samostatnej skupine `g`, nie v `shell`.
function mergeCarMeshes(shell) {
  shell.updateMatrixWorld(true);
  const toLocal = new THREE.Matrix4().copy(shell.matrixWorld).invert();
  const groups = new Map();
  const used = [];
  shell.traverse((o) => {
    if (!o.isMesh) return;
    // Kľúč = materiál. Rozdelenie podľa castShadow by karosériu rozbilo na
    // dve skupiny (strecha castí, lišty nie) — zlúčený mesh ale dedí `some`
    // vlastnosť, takže tiene zostanú len tam, kde ich niektorý diel mal.
    const key = o.material.uuid;
    let gr = groups.get(key);
    if (!gr) {
      gr = { mat: o.material, cast: false, recv: false, list: [] };
      groups.set(key, gr);
    }
    if (o.castShadow) gr.cast = true;
    if (o.receiveShadow) gr.recv = true;
    const local = new THREE.Matrix4().multiplyMatrices(toLocal, o.matrixWorld);
    let geo = o.geometry.clone();
    if (geo.index) geo = geo.toNonIndexed();
    geo.applyMatrix4(local);
    // mergeGeometries potrebuje rovnakú množinu atribútov v celej skupine.
    for (const name in geo.attributes) {
      if (name !== 'position' && name !== 'normal' && name !== 'uv') geo.deleteAttribute(name);
    }
    gr.list.push(geo);
    used.push(o);
  });
  for (const o of used) o.parent.remove(o);
  groups.forEach((gr) => {
    // Materiál bez mapy UV nepotrebuje — niektoré pomocné telesá UV nemajú.
    const hasUV = gr.list.every((g) => !!g.attributes.uv);
    if (!hasUV) for (const g of gr.list) g.deleteAttribute('uv');
    const merged = mergeGeometries(gr.list, false);
    for (const g of gr.list) g.dispose();
    if (!merged) return;
    merged.computeBoundingSphere();
    const mesh = new THREE.Mesh(merged, gr.mat);
    mesh.castShadow = gr.cast;
    mesh.receiveShadow = gr.recv;
    mesh.userData.ownedGeo = true;
    shell.add(mesh);
  });
}

function octaviaDetails(parent, bodyMat) {
  const dark = std(0x11161a, 0.72, 0.12);
  const glass = carGlass();
  glass.envMapIntensity = 1.5; // sklo: živý odraz oblohy (PMREM okolie)
  const bumper = std(0x252a2a, 0.7, 0.15);
  const plate = S.MAT.plate;   // EČV s textúrou (HC 123 AB, modrý pás EÚ)

  // Dlhá kapota, kompaktná kabína a zrezaná zadná časť: Octavia I liftback.
  // Trup = loft (blatníky, nos, chvost), strecha a sklá ostávajú samostatné.
  const shellGeo = buildBodyGeo(OCTAVIA_BODY);
  box(parent, shellGeo, bodyMat, 0, 0, 0, true);
  box(parent, roofGeo, bodyMat, 0, 1.53, -0.22, true);

  // Bočné sklo siaha až 1 cm do karosérie (0,86 < 0,87) — žiadna diera pod oknami.
  // Vrch je schovaný v streche (strecha je širšia než sklá: 1,62 > 2×0,8045).
  for (const sx of [-1, 1]) {
    box(parent, sideGlassGeo, glass, sx * 0.787, 1.175, -0.22);
    // Tri úzke stĺpiky rozdelia bočné sklo; všetky zostávajú v kabíne.
    for (const z of [-0.70, -0.20, 0.30]) {
      box(parent, windowPillarGeo, dark, sx * 0.815, 1.175, z);
    }
    // Jemné škáry dverí na boku, pod existujúcou ozdobnou lištou.
    box(parent, doorSeamGeo, dark, sx * 0.906, 0.69, 0.38);
    box(parent, doorSeamGeo, dark, sx * 0.906, 0.69, -0.82);
    box(parent, sideSillGeo, bumper, sx * 0.88, 0.49, 0);
    // Lišta sedí na boku karosérie (0,885–0,925 vs líce 0,90), nie v nej.
    box(parent, trimGeo, dark, sx * 0.905, 0.83, -0.04);
    // Späťák: stopka siaha do skla, hlava na jej koniec. Kľučky pod lištou.
    box(parent, mirrorStalkGeo, dark, sx * 0.85, 1.12, 0.42);
    box(parent, mirrorHeadGeo, dark, sx * 0.93, 1.14, 0.42);
    box(parent, handleGeo, dark, sx * 0.91, 0.72, 0.45);
    box(parent, handleGeo, dark, sx * 0.91, 0.72, -0.55);
    // Bočné smerovky a prahové lišty (realistickejší profil)
    box(parent, turnGeo, turnMat, sx * 0.91, 0.84, 0.92);
    box(parent, sideSillGeo, bumper, sx * 0.88, 0.45, 0);
  }
  // Strešné pozdĺžne lišty (typické pre Octaviu combi/liftback)
  for (const sx of [-0.52, 0.52]) {
    box(parent, grilleBarGeo, dark, sx, 1.58, -0.18);
  }
  // Sklá sa zdvíhajú k streche (nie od nej): horná hrana je pod strechou,
  // spodná v kryte. Pôvodne bol sklon prevrátený a zadné sklo plávalo vo vzduchu.
  const frontScreen = box(parent, screenGeo, glass, 0, 1.25, 0.7);
  frontScreen.rotation.x = 0.72;
  const rearScreen = box(parent, rearScreenGeo, glass, 0, 1.24, -1.225);
  rearScreen.rotation.x = -0.6;
  addInterior(parent);
  addWheelArches(parent, 1.35, 0.33, 0.905, bodyMat);
  // Kryty pod sklami: čelný leží na kapote, zadný na kufri. Sedia na novom
  // (nižšom) vrchu trupu, inak by pod čelným sklom zostala viditeľná škára.
  box(parent, cowlFGeo, bodyMat, 0, 0.972, 0.85, true);
  box(parent, cowlRGeo, bodyMat, 0, 0.965, -1.36, true);

  // Predok: nárazník trčí 6 cm z karosérie (čelo 2,14 vs 2,08). Maska je chrbtom
  // v karosérii a čelom 0,5 cm pred nárazníkom; svetlá 3 cm. ŠPZ na nárazníku.
  box(parent, bumperGeo, bumper, 0, 0.51, 2.08);
  box(parent, bumperGeo, bumper, 0, 0.51, -2.08);
  // Lip spojlera na hrane kufru (trčí 3 cm za zadkom, päta 1 cm v kufru).
  box(parent, spoilerGeo, dark, 0, 0.952, -1.86, true);
  box(parent, grilleGeo, dark, -0.28, 0.71, 2.105);
  box(parent, grilleGeo, dark, 0.28, 0.71, 2.105);
  const grilleTrim = std(0x596168, 0.42, 0.48);
  for (const sx of [-0.28, 0.28]) {
    for (const y of [0.65, 0.71, 0.77]) {
      box(parent, grilleBarGeo, grilleTrim, sx, y, 2.15);
    }
  }
  box(parent, badgeGeo, std(0x8cb9a3, 0.3, 0.4), 0, 0.94, 2.09);
  box(parent, plateGeo, plate, 0, 0.51, 2.15);
  box(parent, plateGeo, plate, 0, 0.51, -2.15);

  // Štítok TDI sedí na čele kufra (líce −2,08), mimo zadných svetiel.
  box(parent, tdiGeo, dark, 0.3, 0.8, -2.09);

  // Výfuk pod nárazníkom, anténa na streche (päta 1 cm v streche).
  const exhaust = new THREE.Mesh(exhaustGeo, dark);
  exhaust.rotation.x = Math.PI / 2;
  exhaust.position.set(0.55, 0.32, -2.1);
  parent.add(exhaust);
  box(parent, antennaGeo, dark, 0.45, 1.755, -0.75);
}

// ---------- 3D model (Skoda Octavia) z assets/models ----------
// Nacita sa async v main.js (preloadCarModels) pred prvym buildPlayerMesh.
// Ak model nie je dostupny (file://, chybajuci subor), fallback na proceduralny.
let carModelCache = null;
const MODEL_SCALE_XZ = 0.0368;
const MODEL_SCALE_Y = 0.0308;

const MODEL_FILES = ['skoda_body.obj', 'skoda_tyre.obj', 'skoda_wheel.obj'];

function modelCandidates(file) {
  return [
    `assets/models/${file}`,
    `./assets/models/${file}`,
    `/assets/models/${file}`,
    `models/${file}`,
    `./models/${file}`,
    `/models/${file}`,
    `public/models/${file}`,
    `./public/models/${file}`,
    `/public/models/${file}`,
    `public/assets/models/${file}`,
    `./public/assets/models/${file}`,
    `/public/assets/models/${file}`,
  ];
}

async function fetchModelText(file) {
  for (const url of modelCandidates(file)) {
    try {
      const res = await fetch(url);
      if (res.ok) return await res.text();
    } catch (_e) { /* try next */ }
  }
  throw new Error('model not found: ' + file);
}

function geomFromObj(obj) {
  let geo = null;
  obj.traverse((o) => {
    if (o.isMesh && !geo) geo = o.geometry;
  });
  return geo;
}

export async function preloadCarModels() {
  if (carModelCache) return carModelCache;
  try {
    const loader = new OBJLoader();
    const geos = await Promise.all(MODEL_FILES.map(async (f) => {
      const txt = await fetchModelText(f);
      const obj = loader.parse(txt);
      return geomFromObj(obj);
    }));
    if (!geos[0] || !geos[1] || !geos[2]) throw new Error('empty geometry');
    // Orientácia OBJ: X = výška (hore je −X), Y = šírka, Z = dĺžka (predok v −Z).
    // three.js potrebuje +Y hore a predok v +Z (svetlá sú na z = +2.11).
    // Otočíme len karosériu: −90° okolo Z (výška → +Y), potom 180° okolo Y
    // (predok → +Z). Zloženie je čistá rotácia (det = +1), nie zrkadlenie.
    // Kolesá necháme: ich os je v modelovom Y a buildSkodaMesh ich otočí o +90°
    // okolo Z, takže os nakoniec sedí na svetovom X.
    geos[0].rotateZ(-Math.PI / 2);
    geos[0].rotateY(Math.PI);
    carModelCache = { body: geos[0], tyre: geos[1], wheel: geos[2] };
  } catch (e) {
    carModelCache = null;
  }
  return carModelCache;
}

// Karoséria sa pri náklone otáča okolo ťažiska (0,45 m nad zemou), kolesá
// ostávajú v skupine bez rotácie — tie sa dotýkajú vozovky a nesmú sa do nej
// zarezať. Vnútorná skupina kompenzuje posun pivotu, takže detaily karosérie
// si držia pôvodné y-ové súradnice z modelárov.
const BODY_PIVOT_Y = 0.45;
function bodyRig(g) {
  const body = new THREE.Group();
  body.position.y = BODY_PIVOT_Y;
  const shell = new THREE.Group();
  shell.position.y = -BODY_PIVOT_Y;
  body.add(shell);
  g.add(body);
  return { body, shell };
}

function buildSkodaMesh(color) {
  const g = new THREE.Group();
  const rig = bodyRig(g);
  const bodyMat = carPaint(color);
  const bodyGeo = carModelCache.body;
  const bodyMesh = new THREE.Mesh(bodyGeo, bodyMat);
  bodyMesh.scale.set(MODEL_SCALE_XZ, MODEL_SCALE_Y, MODEL_SCALE_XZ);
  bodyMesh.castShadow = true;
  bodyGeo.computeBoundingBox();
  const bb = bodyGeo.boundingBox.clone();
  bb.min.multiply(bodyMesh.scale);
  bb.max.multiply(bodyMesh.scale);
  const cx = (bb.min.x + bb.max.x) / 2;
  const cz = (bb.min.z + bb.max.z) / 2;
  bodyMesh.position.set(-cx, -bb.min.y + 0.45, -cz);
  rig.shell.add(bodyMesh);

  const dark = std(0x11161a, 0.72, 0.12);
  const rimMat = std(0xc9cdcb, 0.38, 0.45);
  rimMat.envMapIntensity = 0.8;
  const tyreGeo = carModelCache.tyre;
  const wheelGeo = carModelCache.wheel;
  const wh = [];
  for (const [sx, sz] of [[-1, 1], [1, 1], [-1, -1], [1, -1]]) {
    const z = sz > 0 ? 1.35 : -1.35;
    const wg = new THREE.Group();
    const tyreMesh = new THREE.Mesh(tyreGeo, std(0x141414, 0.9, 0.1));
    const rimMesh = new THREE.Mesh(wheelGeo, rimMat);
    tyreMesh.scale.set(MODEL_SCALE_XZ, MODEL_SCALE_XZ, MODEL_SCALE_XZ);
    rimMesh.scale.set(MODEL_SCALE_XZ, MODEL_SCALE_XZ, MODEL_SCALE_XZ);
    tyreMesh.castShadow = true;
    rimMesh.castShadow = true;
    wg.add(tyreMesh);
    wg.add(rimMesh);
    wg.position.set(sx * 0.82, 0.33, z);
    wg.rotation.z = Math.PI / 2;
    g.add(wg);
    wh.push(wg);
  }

  // svetla (emisivne) z povodneho vzoru
  lights(rig.shell, 0.76, 2.11);
  return { group: g, body: rig.body, bodyMat, wheels: wh, spin: 0 };
}

// ---------- SVETLÁ HRÁČA: reálne kužele + žiarivé šmuhy ----------
// Dva SpotLighty sú dieťaťom skupiny auta (aj s cieľom), takže sa pohybujú
// s autom bez jediného zápisu v ticku. Cieľ je 15 m pred nárazníkom, kužeľ
// 0,52 rad a penumbra 0,6 = mäkký okraj ako u reflektora. Tiene sa nepočítajú
// (drahé a v noci ich nahradí žiara na vozovke).
function addPlayerEffects(g){
  const spots = [];
  for (const sx of [-1, 1]) {
    // 0,52 rad = širší kužeľ (osvetlí aj krajnicu), 1,25 = mäkký fyzikálny
    // útlm. 2400 cd dá na asfalt 10 m pred autom čitateľnú škvrnu — pri 550
    // bola vozovka v noci takmer čierna.
    const sp = new THREE.SpotLight(0xfff0cc, 0, 48, 0.52, 0.62, 1.25);
    sp.position.set(sx * 0.70, 0.79, 2.02);
    sp.target.position.set(sx * 0.48, -1.2, 15);
    sp.castShadow = false;
    g.add(sp);
    g.add(sp.target);
    spots.push(sp);
  }
  // Body so žiarou: 2 brzdové (červené) + 2 spätné (biele) + 2 reflektory.
  // Jeden draw call, aditívna textúra S.TEX.glow; farby sa menia podľa stavu
  // v updatePlayerLights. Reflektory svietia aj cez deň (denné svietenie).
  const N = 6;
  const pos = new Float32Array(N * 3), col = new Float32Array(N * 3);
  pos[0] = -0.71; pos[1] = 0.80; pos[2] = -2.14;
  pos[3] =  0.71; pos[4] = 0.80; pos[5] = -2.14;
  pos[6] = -0.30; pos[7] = 0.74; pos[8] = -2.14;
  pos[9] =  0.30; pos[10] = 0.74; pos[11] = -2.14;
  pos[12] = -0.71; pos[13] = 0.78; pos[14] = 2.15;
  pos[15] =  0.71; pos[16] = 0.78; pos[17] = 2.15;
  const geo = new THREE.BufferGeometry();
  geo.setAttribute('position', new THREE.BufferAttribute(pos, 3).setUsage(THREE.DynamicDrawUsage));
  geo.setAttribute('color', new THREE.BufferAttribute(col, 3).setUsage(THREE.DynamicDrawUsage));
  const mat = new THREE.PointsMaterial({
    map: S.TEX.glow, size: 0.68, sizeAttenuation: true, vertexColors: true,
    transparent: true, depthWrite: false, blending: THREE.AdditiveBlending,
    opacity: 1,
  });
  const glow = new THREE.Points(geo, mat);
  glow.frustumCulled = false;
  glow.renderOrder = 4;
  g.add(glow);
  // Svetelná škvrna na vozovke pred autom: z pohľadu tretej osoby je to
  // najviditeľnejšia časť reflektora (kužele svietia dopredu, kamera je vzadu).
  const hpG = new THREE.PlaneGeometry(1, 1);
  hpG.rotateX(-Math.PI / 2);
  S.DYN_GEO.push(hpG);
  const hpMat = new THREE.MeshBasicMaterial({
    map: S.TEX.glow, color: 0xffe8c0, transparent: true, opacity: 0,
    // depthTest=false: škvrna je len 6 cm nad vozovkou a na stúpaní by sa
    // spodok roviny zahrabal pod asfalt (v noci potom reflektory "nesvietia").
    depthWrite: false, depthTest: false, blending: THREE.AdditiveBlending, fog: false,
  });
  hpMat.userData.shared = true;
  const hp = new THREE.Mesh(hpG, hpMat);
  hp.position.set(0, 0.06, 9.0);
  hp.scale.set(6.4, 1, 14.0);
  hp.frustumCulled = false;
  hp.renderOrder = 3;
  g.add(hp);
  return { headlightSpots: spots, tailGlow: glow, headPool: hp, headPoolMat: hpMat };
}

// Volá main každý snímok. night = 0..1 (fx/night.js); braking/reversing sú
// booly. Cez deň sú šmuhy takmer neviditeľné, v noci brzdy svietia do červena
// a spätné do biela; samotné reflektory svietia len od súmraku.
export function updatePlayerLights(m, night, braking, reversing, camPos){
  if (!m) return;
  const n = night < 0 ? 0 : (night > 1 ? 1 : night);
  const spots = m.headlightSpots;
  if (spots) {
    // Fyzikálne jednotky r160 (candela): 2400 cd dá na asfalt 10 m pred autom
    // jasnú škvrnu, ale neprežiari hmlu ani bielu karosériu v protismere.
    const inten = n * 2400;
    for (let i = 0; i < spots.length; i++) {
      spots[i].intensity = inten;
      spots[i].visible = n > 0.02;
    }
  }
  const pool = m.headPoolMat;
  if (pool) pool.opacity = n * 0.72;
  const glow = m.tailGlow;
  if (!glow) return;
  const col = glow.geometry.attributes.color;
  const br = braking ? 1 : 0.10;
  const rv = reversing ? 1 : 0.06;
  const tail = br * (0.18 + 0.82 * n);
  const rev = rv * (0.25 + 0.75 * n);
  col.setXYZ(0, tail, tail * 0.045, tail * 0.030);
  col.setXYZ(1, tail, tail * 0.045, tail * 0.030);
  col.setXYZ(2, rev, rev * 0.94, rev * 0.78);
  col.setXYZ(3, rev, rev * 0.94, rev * 0.78);
  // Reflektory: v noci plná biela, cez deň jemné denné svietenie. Žiaru
  // zobrazujeme len z prednej polovice — inak ju z kamery za autom vidno
  // cez zadné sklo ako dve veľké žlté škvrny v kabíne.
  let front = 1;
  if (camPos && m.group) {
    const e = m.group.matrixWorld.elements;
    const dot = (camPos.x - e[12]) * e[8] + (camPos.z - e[14]) * e[10];
    if (dot < 0) front = 0;
  }
  const hl = (0.22 + 0.78 * n) * front;
  col.setXYZ(4, hl, hl * 0.95, hl * 0.80);
  col.setXYZ(5, hl, hl * 0.95, hl * 0.80);
  col.needsUpdate = true;
}

export function buildPlayerMesh(color = 0xffb000, carId = 'octavia') {
  const g = new THREE.Group();
  // Kontaktný tieň pod autom: rovnaký blob ako majú AI autá (traffic.js IM.blob)
  // a chodec. Bez neho hráčovo auto pri nízkej intenzite slnka "pláva".
  // Je dieťaťom skupiny (nie karosérie), takže sa nenakláňa s pitch/roll.
  const blob = new THREE.Mesh(S.GEO.blob, S.MAT.blob);
  blob.position.y = 0.035;
  blob.scale.set(0.78, 1, 1.80);
  blob.renderOrder = 2;
  g.add(blob);
  const rig = bodyRig(g);
  const bodyMat = carPaint(color);
  if (carId === 'rx7') {
    rx7Details(rig.shell, bodyMat);
    rx7Lights(rig.shell);
    const wh = wheels(g, rig.shell, 1.38, -1.38, 0x6a6f74); // tmavé športové ráfika
    mergeCarMeshes(rig.shell);
    const fx = addPlayerEffects(g);
    return { group: g, body: rig.body, bodyMat, wheels: wh, spin: 0, ...fx };
  }
  // OBJ model Octavie (skoda_*.obj) mal problémy s orientáciou/škálovaním a
  // blikajúci čierny štvorec — používame stabilný procedurálny model, ktorý
  // je správne zložený a nemá artefakty. (Model-kód ostáva pre prípadnú
  // budúcu opravu, ale momentálne sa nepoužíva.)
  if (false && carModelCache) {
    const m = buildSkodaMesh(color);
    return m;
  }
  octaviaDetails(rig.shell, bodyMat);
  lights(rig.shell, 0.76, 2.11);
  const wh = wheels(g, rig.shell);
  mergeCarMeshes(rig.shell);
  const fx = addPlayerEffects(g);
  return { group: g, body: rig.body, bodyMat, wheels: wh, spin: 0, ...fx };
}

/** RX-7 FD: dlhá nízka kapota, fastback zadok + krídlo — boxový štýl ako Octavia. */
function rx7Details(parent, bodyMat) {
  const dark = std(0x11161a, 0.72, 0.12);
  const glass = carGlass();
  glass.envMapIntensity = 1.5; // sklo: živý odraz oblohy (PMREM okolie)
  const bumper = std(0x232527, 0.68, 0.2);
  const plate = S.MAT.plate;

  // Nosný trup = loft RX-7 FD: dlhá nízka kapota, vypuklé blatníky, fastback.
  const shellGeo = buildBodyGeo(RX7_BODY);
  box(parent, shellGeo, bodyMat, 0, 0, 0, true);
  box(parent, rxRoofGeo, bodyMat, 0, 1.24, -0.12, true);

  // Sklá: čelné veľmi šikmé (0,82 rad), zadný fastback sa klope k chvostu.
  for (const sx of [-1, 1]) {
    box(parent, rxSideGlassGeo, glass, sx * 0.72, 1.02, -0.12);
    for (const z of [-0.44, -0.10, 0.24]) {
      box(parent, rxWindowPillarGeo, dark, sx * 0.74, 1.02, z);
    }
    box(parent, rxDoorSeamGeo, dark, sx * 0.926, 0.57, 0.24);
    box(parent, rxDoorSeamGeo, dark, sx * 0.926, 0.57, -0.48);
    box(parent, rxSillGeo, bumper, sx * 0.90, 0.45, 0);
    // Spätné zrkadlá nižšie a kompaktnejšie ako na Octavii (nízka kabína).
    box(parent, rxMirrorStGeo, dark, sx * 0.90, 1.00, 0.42);
    box(parent, rxMirrorHGeo, dark, sx * 0.97, 1.03, 0.42);
  }
  const screen = box(parent, rxGlassGeo, glass, 0, 1.02, 0.62);
  screen.rotation.x = 0.82;
  const hatch = box(parent, rxHatchGlassGeo, glass, 0, 0.98, -0.86);
  hatch.rotation.x = -0.9;
  addInterior(parent, true);
  addWheelArches(parent, 1.38, 0.33, 0.93, bodyMat);

  // Pop-upky ZDVIHNUTÉ: kryt stojí na kapote (päta 1 cm v nej), šošovka čelom
  // pred ním — svetlá dokresľujú rx7Lights() (emisívne).
  for (const sx of [-1, 1]) {
    box(parent, rxPopGeo, dark, sx * 0.46, 0.855, 1.88);
  }

  // Nárazníky zdieľajú geometriu s Octaviou (bumperGeo), ŠPZ na oboch koncoch,
  // plaketa RE na čele kufra (líca −2,075).
  box(parent, bumperGeo, bumper, 0, 0.48, 2.10);
  box(parent, bumperGeo, bumper, 0, 0.48, -2.10);
  box(parent, plateGeo, plate, 0, 0.50, 2.18);
  box(parent, plateGeo, plate, 0, 0.60, -2.12);
  box(parent, badgeGeo, std(0x8cb9a3, 0.3, 0.4), 0, 0.80, -2.09);

  // Krídlo FD na stonkách nad kufrom (stemky 1 cm vsadou v kufri).
  box(parent, rxStalkGeo, dark, -0.62, 0.95, -1.82);
  box(parent, rxStalkGeo, dark, 0.62, 0.95, -1.82);
  box(parent, rxWingGeo, dark, 0, 1.07, -1.88, true);

  // Dvojvýfuk: dva kruhové tipy pod chvostom, ~7 cm trčia z nárazníka.
  for (const sx of [-1, 1]) {
    const ex = new THREE.Mesh(rxExhaustGeo, dark);
    ex.rotation.x = Math.PI / 2;
    ex.position.set(sx * 0.34, 0.36, -2.16);
    parent.add(ex);
  }
}

/** Svietidlá RX-7: šošovky zdvihnutých pop-upiek + nízke zadné lišty (emisívne). */
function rx7Lights(parent) {
  for (const sx of [-1, 1]) {
    const h = new THREE.Mesh(rxHeadGeo, headMat);
    h.position.set(sx * 0.46, 0.865, 1.98);
    parent.add(h);
    const t = new THREE.Mesh(rxTailGeo, tailMat);
    t.position.set(sx * 0.62, 0.70, -2.09);
    parent.add(t);
  }
}

/** Recycle pri výmene auta v garáži: zlúčené geometrie sú vlastnené autom. */
export function disposeCarMesh(m) {
  m?.group?.traverse?.((o) => {
    if (o.userData?.ownedGeo) o.geometry?.dispose?.();
    const mat = o.material;
    if (mat && mat.userData && !mat.userData.shared) mat.dispose?.();
  });
}

/** Spoločný sync: poloha + natočenie + točenie kolies. */
export function syncMesh(m, x, y, z, h, speed, dt, pitch = 0, roll = 0, steer = 0) {
  m.group.position.set(x, y, z);
  m.group.rotation.y = h;
  // Karoséria sa nakláňa (dive/squat/roll) okolo svojho stredu, kolesá ostávajú
  // v skupine bez rotácie — tie sa dotýkajú vozovky a nesmú sa do nej zarezať.
  const body = m.body;
  if (body) {
    body.rotation.x = pitch;
    body.rotation.z = roll;
  }
  m.spin += speed * dt * 2.2;
  // Predné kolesá sa natáčajú podľa smeru jazdy (car.steer −1..1). Uhol je
  // vizuálny (max ~28°), fyziku riadenia nemení. Zadné kolesá len točia.
  // steer +1 = doľava a fyzika zvyšuje heading (forward sa stáča k +X) — kolesá
  // musia ísť rovnakým smerom, preto kladné znamienko.
  const steerAngle = steer * 0.49;
  for (const w of m.wheels) {
    if (w && w.g) {
      w.g.rotation.y = w.front ? steerAngle : 0;
      w.spin[0].rotation.x = m.spin;
      w.spin[1].rotation.x = m.spin;
    } else if (w) {
      w.rotation.x = m.spin; // starý formát (keby niekto volal s plochým zoznamom)
    }
  }
}
