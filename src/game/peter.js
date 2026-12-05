// src/game/peter.js — Peter, zadávateľ misií pri štarte kolóny.
// Stojí pri krajnici na začiatku trasy (s=8), máva, dáva inštrukcie
// a klávesou [F] zadáva misie (strieda MISIA 1 / MISIA 2).
// Architektúra ako missions.js: žiadne globály, stav drží modul.
import * as THREE from 'three';
import { RoundedBoxGeometry } from 'three/addons/geometries/RoundedBoxGeometry.js';
import { S } from '../world/shared.js';
import { routePose } from '../world/roads.js';
import { driveY, getTerrainHeight, LANE_OFF } from '../world/height.js';
import { makeLabel } from '../world/textures.js';
import { ZPN, startMission } from './missions.js';

export const PETER = {
  x: 0, z: 0, y: 0,
  group: null, armR: null, ring: null, label: null,
  built: false,
  greeted: false,      // prvý pozdrav pri priblížení (60 m)
  talkCd: 0,           // cooldown automatických hlášok
  lineIdx: 0,          // rotácia idle hlášok
  nextMission: 0,      // ktorú misiu Peter zadá najbližšie (0/1)
  dialogT: 0,          // ako dlho drží panel
  near: false,         // je hráč v dosahu rozhovoru
};

export const PETER_TALK_RADIUS = 16;   // [F] funguje do 16 m
export const PETER_GREET_RADIUS = 70;  // prvý pozdrav do 70 m

const IDLE_LINES = [
  'PETER: Čau! Ja som Peter. Stojím tu od rána v kolóne.',
  'PETER: [F] = pokec · zadám ti misiu. Nemusíš vystupovať.',
  'PETER: Urbánek downhill? Ručná = SPACE, drift = body.',
  'PETER: Most ponad Váh? Celý čas cez 180, neškrtni zábradlie.',
  'PETER: Keď sa stratíš, napíš WARPPETER a som tu.',
  'PETER: Státie varí motor. Plíž sa plynulo, ako ja na obed.',
];

const BRIEF = [
  {
    name: 'MISIA 1 · URBÁNEK DOWNHILL DRIFT',
    brief: 'PETER: Choď na Urbánek a nadriftuj 2 500 bodov. Ručná = SPACE. Drž sa v zóne!',
  },
  {
    name: 'MISIA 2 · VÁH BRIDGE DASH',
    brief: 'PETER: Preleť most ponad Váh celý cez 180 km/h. Zábradlia sa ani nedotkni!',
  },
];

function _els() {
  return {
    box: document.getElementById('peter'),
    text: document.getElementById('peter-text'),
  };
}

export function showPeterDialog(msg, ms = 6000) {
  const { box, text } = _els();
  if (!box || !text) return;
  text.textContent = msg;
  box.classList.add('on');
  PETER.dialogT = ms / 1000;
}

export function hidePeterDialog() {
  document.getElementById('peter')?.classList.remove('on');
  PETER.dialogT = 0;
}

export function buildPeter() {
  if (PETER.built) return PETER;
  // Pozícia: štart kolóny (s=8) + 7 m vpravo od osi, mimo vozovky.
  const v = new THREE.Vector3();
  const hWrap = { v: 0 };
  routePose(8, v, hWrap, LANE_OFF + 7);
  PETER.x = v.x;
  PETER.z = v.z;
  try {
    PETER.y = getTerrainHeight(PETER.x, PETER.z);
  } catch { PETER.y = driveY(PETER.x, PETER.z, 8, 0); }

  const g = new THREE.Group();
  const mat = (c, e = 0) => new THREE.MeshStandardMaterial({ color: c, roughness: 0.8, metalness: 0.05, emissive: e ? c : 0x000000, emissiveIntensity: e ? 0.35 : 0 });
  const skin = mat(0xe8b98a), jeans = mat(0x2a3a5e), vest = mat(0xff7a00), capM = mat(0xffb000);
  const shoeM = mat(0x1d1d20), eyeM = mat(0x1b1511);
  // mesh s tieňom; pozície sú rovnaké ako pri pôvodných boxoch (kolízie/výška nezmenené)
  const put = (geo, m, x, y, z, shadow = true) => {
    const mesh = new THREE.Mesh(geo, m);
    mesh.position.set(x, y, z);
    mesh.castShadow = shadow;
    g.add(mesh);
    return mesh;
  };

  // Trup: lathe s elipsovitým prierezom (0,78 m vysoký, rovnaký ako pôvodný box).
  const torsoGeo = new THREE.LatheGeometry([
    [0.00, -0.39], [0.25, -0.39], [0.27, -0.33], [0.285, -0.22], [0.29, -0.08],
    [0.292, 0.05], [0.285, 0.20], [0.27, 0.31], [0.23, 0.37], [0.17, 0.39], [0.00, 0.39],
  ].map(([r, y]) => new THREE.Vector2(r, y)), 18);
  torsoGeo.scale(1, 1, 0.586);
  put(torsoGeo, vest, 0, 1.17, 0);
  // reflexný pás na veste (chytne bloom, vidno z diaľky) — tenký prstenec tesne nad povrchom
  const bandGeo = new THREE.LatheGeometry([
    new THREE.Vector2(0.280, 0.0), new THREE.Vector2(0.296, 0.0),
    new THREE.Vector2(0.296, 0.10), new THREE.Vector2(0.280, 0.10),
  ], 18);
  bandGeo.scale(1, 1, 0.586);
  put(bandGeo, new THREE.MeshStandardMaterial({ color: 0x222222, emissive: 0xfff6c8, emissiveIntensity: 1.6, side: THREE.DoubleSide }), 0, 1.17, 0, false);

  // nohy: kapsuly (bez ostrých hrán) + zaoblené tenisky
  const legGeo = new THREE.CapsuleGeometry(0.105, 0.55, 3, 10);
  const shoeGeo = new RoundedBoxGeometry(0.15, 0.08, 0.28, 2, 0.03);
  for (const sx of [-0.14, 0.14]) {
    put(legGeo, jeans, sx, 0.39, 0);
    put(shoeGeo, shoeM, sx, 0.04, 0.03);
  }

  // ľavá ruka: zaoblená kapsula + dlaň
  const armGeo = new THREE.CapsuleGeometry(0.072, 0.52, 3, 10);
  const handGeo = new THREE.SphereGeometry(0.058, 10, 8);
  handGeo.scale(0.9, 1.15, 0.75);
  put(armGeo, vest, -0.37, 1.13, 0);
  put(handGeo, skin, -0.37, 0.80, 0);
  // pravá ruka = mávajúca (pivot v ramene; dlaň je jej potomok)
  const pivot = new THREE.Group();
  pivot.position.set(0.37, 1.46, 0);
  const armR = new THREE.Mesh(armGeo, skin);
  armR.position.y = -0.33;
  armR.castShadow = true;
  pivot.add(armR);
  const handR = new THREE.Mesh(handGeo, skin);
  handR.position.set(0, -0.66, 0);
  handR.castShadow = true;
  pivot.add(handR);
  g.add(pivot);
  PETER.armR = pivot;

  // krk + hlava (guľa, mierne predĺžená) + oči a nos
  put(new THREE.CapsuleGeometry(0.058, 0.06, 3, 8), skin, 0, 1.58, 0);
  const headGeo = new THREE.SphereGeometry(0.17, 20, 14);
  headGeo.scale(1, 1.06, 0.94);
  put(headGeo, skin, 0, 1.78, 0);
  const eyeGeo = new THREE.SphereGeometry(0.018, 8, 6);
  for (const sx of [-0.06, 0.06]) put(eyeGeo, eyeM, sx, 1.80, 0.155, false);
  const noseGeo = new THREE.SphereGeometry(0.02, 8, 6);
  noseGeo.scale(0.8, 1, 1.2);
  put(noseGeo, skin, 0, 1.76, 0.165, false);
  // čiapka: polguľa (kupola) + plytký šiltík vpredu
  const capGeo = new THREE.SphereGeometry(0.19, 20, 10, 0, Math.PI * 2, 0, Math.PI / 2);
  capGeo.scale(1, 0.62, 1.04);
  put(capGeo, capM, 0, 1.92, -0.01);
  put(new RoundedBoxGeometry(0.30, 0.025, 0.20, 2, 0.01), capM, 0, 1.93, 0.25);

  g.position.set(PETER.x, PETER.y, PETER.z);
  S.scene.add(g);
  PETER.group = g;

  // pulzujúci fialový kruh = "tu sa berú misie" (rovnaký jazyk ako zóny misií)
  const ring = new THREE.Mesh(
    new THREE.RingGeometry(2.2, 3.0, 28),
    new THREE.MeshBasicMaterial({ color: 0xc26bff, transparent: true, opacity: 0.6, side: THREE.DoubleSide, depthWrite: false })
  );
  ring.rotation.x = -Math.PI / 2;
  ring.position.set(PETER.x, PETER.y + 0.12, PETER.z);
  ring.renderOrder = 2;
  S.scene.add(ring);
  PETER.ring = ring;

  const lbl = makeLabel('PETER · MISIE', 1.0);
  lbl.position.set(PETER.x, PETER.y + 3.1, PETER.z);
  S.scene.add(lbl);
  PETER.label = lbl;

  PETER.built = true;
  return PETER;
}

export function peterReset() {
  PETER.greeted = false;
  PETER.talkCd = 0;
  PETER.lineIdx = 0;
  PETER.nextMission = 0;
  hidePeterDialog();
}

/** Vzdialenosť hráča od Petra (m, 2D). */
export function peterDist(cx, cz) {
  const dx = cx - PETER.x, dz = cz - PETER.z;
  return Math.sqrt(dx * dx + dz * dz);
}

// [F] pri Petrovi: zadá ďalšiu misiu, inak poradí podľa stavu.
// Vracia true, ak hlášku spracoval Peter (volajúci preskočí iný význam klávesy).
export function peterTalk(api = {}) {
  if (!PETER.built) return false;
  const car = api.car ?? {};
  if (peterDist(car.x ?? 0, car.z ?? 0) > PETER_TALK_RADIUS) return false;
  const toast = typeof api.toast === 'function' ? api.toast : null;

  // Rozbehnutá misia → Peter hlási progres, misiu neruší.
  if (ZPN.active >= 0 && ZPN.res === 0) {
    const m = ZPN.M?.[ZPN.active];
    const left = m ? Math.max(0, m.limit - ZPN.t) : 0;
    const msg = `PETER: Makaj! ${m ? m.name : ''} · ostáva ${Math.round(left)} s.`;
    showPeterDialog(msg);
    toast?.(msg, 2.6);
    return true;
  }
  // Po vyhodnotení ešte drží banner → Peter zablahoželá / povzbudí.
  if (ZPN.res !== 0) {
    const msg = ZPN.res === 1
      ? 'PETER: Paráda! PASSED! Dám ti ďalšiu, keď budeš chcieť [F].'
      : `PETER: Nevadí, stane sa (${ZPN.why}). Vydýchni a skús znova [F].`;
    showPeterDialog(msg);
    toast?.(msg, 2.6);
    return true;
  }
  // Zadanie ďalšej misie (strieda 0 → 1 → 0 …).
  const i = PETER.nextMission % 2;
  PETER.nextMission++;
  startMission(i, toast);
  showPeterDialog(BRIEF[i].brief, 7000);
  return true;
}

export function updatePeter(dt, t, car, api = {}) {
  if (!PETER.built || !PETER.group) return;
  const toast = typeof api.toast === 'function' ? api.toast : null;

  // idle: podupávanie + mávanie + pulz kruhu; otoč sa za hráčom
  const dx = (car?.x ?? PETER.x) - PETER.x;
  const dz = (car?.z ?? PETER.z) - PETER.z;
  PETER.group.rotation.y = Math.atan2(dx, dz);
  PETER.group.position.y = PETER.y + Math.abs(Math.sin(t * 2.2)) * 0.06;
  if (PETER.armR) PETER.armR.rotation.z = -2.4 + Math.sin(t * 6) * 0.45;
  if (PETER.ring) {
    PETER.ring.material.opacity = 0.42 + 0.25 * (0.5 + 0.5 * Math.sin(t * 2.4));
    const s = 1 + 0.06 * Math.sin(t * 2.4);
    PETER.ring.scale.set(s, s, 1);
  }

  // panel odpočítava sám (hráč môže odísť)
  if (PETER.dialogT > 0) {
    PETER.dialogT -= dt;
    if (PETER.dialogT <= 0) hidePeterDialog();
  }
  if (PETER.talkCd > 0) PETER.talkCd -= dt;

  const d = Math.sqrt(dx * dx + dz * dz);
  PETER.near = d < PETER_TALK_RADIUS;

  // 1) prvý pozdrav z diaľky — hráč vie, že pri štarte niekto je
  if (!PETER.greeted && d < PETER_GREET_RADIUS && (api.started ?? true)) {
    PETER.greeted = true;
    PETER.talkCd = 5;
    const msg = 'PETER máva pri krajnici: „Zastav pri mne a stlač [F] — mám pre teba misie!“';
    showPeterDialog(msg);
    toast?.(msg, 3.2);
    return;
  }
  // 2) automatické kecy, len keď hráč stojí/plinie pri Petrovi (nie v 200 km/h)
  if (PETER.greeted && PETER.near && PETER.talkCd <= 0) {
    const spd = Math.abs(car?.speed ?? 0) * 3.6;
    if (spd < 25) {
      const msg = IDLE_LINES[PETER.lineIdx % IDLE_LINES.length];
      PETER.lineIdx++;
      PETER.talkCd = 9;
      showPeterDialog(msg + '\n[F] = zadaj misiu', 6000);
    } else {
      // prefrčal okolo — len krátky výkrik, nie plný panel
      PETER.talkCd = 9;
      toast?.('PETER: Hej! Pribrzdi pri mne [F]!', 2.0);
    }
  }
}
