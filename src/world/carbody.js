// src/world/carbody.js — procedurálna karoséria hráčových áut.
//
// Karoséria sa už neskladá z kváder-kváder-kváder (spodok + kapota + kufor),
// ale je to JEDEN loftovaný trup: priečne rezy pozdĺž osi auta (Z) sa plynule
// menia v šírke aj výške, takže blatníky sa vydúvajú nad kolesá, predok sa
// zvažuje do nosa a zadok sa zaobľuje. Rez je „superelipsa" — bočnice takmer
// zvislé, vrch kopulovitý, spodok plochý (auto nevyzerá ako loď).
//
// Prečo loft a nie ExtrudeGeometry: extrúzia dá rovnaký profil po celej dĺžke
// (krabica s hranami) alebo dieru skrz celú šírku (blatník). Loft drží obrys
// auta v každom reze zvlášť a je to stále jeden BufferGeometry = 1 draw call
// (po zlúčení v cars.js zostane celá karoséria v jednom meshi).
//
// Profil je pole [z, polovicaŠírky, ySpodok, yVrch] zoznamované od zadku
// (záporné z) po predok (kladné z). Súradnice sú v lokálnom priestore auta:
// y = 0 je zem, +z je predok (svetlá), auto stojí na kolesách r = 0.33.
import * as THREE from 'three';

const RING = 28;      // bodov po obvode rezu (dosť na hladkú kopulu)
const SIDE_P = 0.34;  // exponent bočnice — malý = takmer zvislá stena
const TOP_P = 0.62;   // exponent vrchu — kopula (strecha kapoty)
const BOT_P = 0.42;   // exponent spodku — ploché dno

export const OCTAVIA_BODY = [
  // z,     hw,    y0,    y1
  [-2.08, 0.74, 0.50, 0.84],
  [-2.02, 0.84, 0.46, 0.90],
  [-1.86, 0.885, 0.44, 0.925],
  [-1.60, 0.900, 0.44, 0.930],
  [-1.35, 0.905, 0.44, 0.935],  // zadné koleso — blatník
  [-1.00, 0.898, 0.44, 0.918],
  [-0.60, 0.900, 0.44, 0.910],
  [ 0.00, 0.902, 0.44, 0.912],
  [ 0.55, 0.900, 0.44, 0.930],
  [ 1.00, 0.902, 0.44, 0.948],
  [ 1.35, 0.905, 0.44, 0.958],  // predné koleso — blatník
  [ 1.62, 0.888, 0.45, 0.940],
  [ 1.86, 0.858, 0.47, 0.900],
  [ 2.02, 0.815, 0.49, 0.815],
  [ 2.08, 0.760, 0.52, 0.745],
];

export const RX7_BODY = [
  [-2.01, 0.800, 0.48, 0.795],
  [-1.94, 0.870, 0.43, 0.850],
  [-1.78, 0.910, 0.41, 0.865],
  [-1.55, 0.925, 0.40, 0.870],
  [-1.38, 0.930, 0.40, 0.872],  // zadné koleso
  [-1.00, 0.920, 0.40, 0.850],
  [-0.40, 0.918, 0.40, 0.835],
  [ 0.20, 0.920, 0.40, 0.840],
  [ 0.70, 0.925, 0.40, 0.858],
  [ 1.20, 0.928, 0.40, 0.868],
  [ 1.38, 0.930, 0.40, 0.870],  // predné koleso
  [ 1.62, 0.912, 0.41, 0.845],
  [ 1.82, 0.876, 0.43, 0.808],
  [ 1.96, 0.828, 0.45, 0.762],
  [ 2.01, 0.775, 0.48, 0.735],
];

// Jeden uzavretý trup z priečnych rezov. Vráti BufferGeometry s normálami
// (UV netreba — lak je plný PBR materiál bez mapy).
export function buildBodyGeo(profile) {
  const S = profile.length;
  // +2 = stredy čelných zátok (zadná a predná), inak by indexy ukazovali
  // mimo poľa a normály by boli NaN.
  const pos = new Float32Array((S * RING + 2) * 3);
  let o = 0;

  for (let i = 0; i < S; i++) {
    const st = profile[i];
    const z = st[0], hw = st[1], y0 = st[2], y1 = st[3];
    const cy = (y0 + y1) * 0.5;
    const hh = (y1 - y0) * 0.5;
    for (let k = 0; k < RING; k++) {
      const t = (k / RING) * Math.PI * 2;
      const c = Math.cos(t), s = Math.sin(t);
      // |cos|^p / |sin|^p dá zaoblený obdĺžnik; znamienko drží kvadrant.
      const x = hw * Math.sign(c) * Math.pow(Math.abs(c), SIDE_P);
      const ey = s >= 0 ? TOP_P : BOT_P;
      const y = cy + hh * Math.sign(s) * Math.pow(Math.abs(s), ey);
      pos[o++] = x; pos[o++] = y; pos[o++] = z;
    }
  }

  const idx = [];
  // Plášť medzi rezmi (outward winding, pozri komentár nižšie).
  for (let i = 0; i < S - 1; i++) {
    const base = i * RING, next = (i + 1) * RING;
    for (let k = 0; k < RING; k++) {
      const k2 = (k + 1) % RING;
      const a = base + k, b = base + k2, c = next + k, d = next + k2;
      idx.push(a, b, c, b, d, c);
    }
  }
  // Zátky: stred v ose auta. Zadná (-z) má obrátené poradie, predná (+z) priame.
  const rearC = S * RING, frontC = S * RING + 1;
  const last = (S - 1) * RING;
  for (let k = 0; k < RING; k++) {
    const k2 = (k + 1) % RING;
    idx.push(rearC, k2, k);              // zadná zátka: normála −Z
    idx.push(frontC, last + k, last + k2); // predná zátka: normála +Z
  }
  pos[rearC * 3] = 0;
  pos[rearC * 3 + 1] = (profile[0][2] + profile[0][3]) * 0.5;
  pos[rearC * 3 + 2] = profile[0][0];
  pos[frontC * 3] = 0;
  pos[frontC * 3 + 1] = (profile[S - 1][2] + profile[S - 1][3]) * 0.5;
  pos[frontC * 3 + 2] = profile[S - 1][0];

  const g = new THREE.BufferGeometry();
  g.setAttribute('position', new THREE.BufferAttribute(pos, 3));
  g.setIndex(idx);
  g.computeVertexNormals();
  g.computeBoundingSphere();
  return g;
}

// Tmavé „kolesové jamky" + lem blatníka okolo každého kolesa. Karoséria je
// uzavretý plášť (bez diery), takže jamka je plochý tmavý prstenec 1 cm pred
// lakom a tire (o 4–5 cm ďalej von) ho prekryje — z boku to číta ako
// zapustený podbeh s medzerou medzi pneumatikou a lemom, nie ako koleso
// prilepené na hladkú stenu.
export function buildWheelArches(wheelZ, axleY, hw) {
  const wells = [], lips = [];
  for (const sz of [1, -1]) {
    for (const sx of [-1, 1]) {
      const z = sz * wheelZ;
      const ring = new THREE.RingGeometry(0.325, 0.395, 20, 1, 0, Math.PI);
      ring.rotateY(sx * Math.PI / 2);
      ring.translate(sx * (hw + 0.012), axleY, z);
      wells.push(ring);

      const lip = new THREE.TorusGeometry(0.398, 0.019, 6, 20, Math.PI);
      lip.rotateY(sx * Math.PI / 2);
      lip.translate(sx * (hw + 0.022), axleY, z);
      lips.push(lip);
    }
  }
  // Vráti zoznamy geometrií; cars.js ich zlúči do jedného meshu per materiál
  // (jeden draw call na jamky, jeden na lemy — nie 8 samostatných meshov).
  return { wells, lips };
}
