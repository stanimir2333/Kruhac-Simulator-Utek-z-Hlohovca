// src/ai/carmodels.js — geometrie TYPÓV AI áut (sedan / hatch / van / SUV).
// Doteraz boli VŠETKY civilisti jeden zaoblený kvád + sklenená kabína — z diaľky
// "myš-auto". Tento modul skladá z rounded-boxov skutočnú siluetu (kapota, kufor,
// strecha, A/B/C stĺpiky, nárazníky, mriežka, spätné zrkadlá, prahy, kľučky,
// výfuk) a ZLIEVA ju do JEDNEJ geometrie s vertex color:
//   tone 1.00 = lak karoséry (tintuje inštančná farba),
//   tone 0.10 = tmavý plast (zrkadlá, mriežka, prahy, lístky),
//   tone 0.80 = chróm (výfuk, kľučky).
// Sklo (group 1) má vlastný materiál (S.MAT.glass) — dvomi groupami na jednej
// inštancii držíme draw calls na 2/typ (4 typy = 8 DC celkovo za celé mestečko).
//
// KONVENCIE (pozri src/ai/traffic.js drawCars):
//   +Z je VPREDO, súradnice dielov sú v ABSOLÚTNYCH metroch nad zemou,
//   finálna geometria sa posunie o -0.62 (anchor matice IM je y=0.62).
//   Rozmery držia v rámci kolízneho OBB (1,8 × 4,2) — dĺžky idú max o 30 cm
//   von (dodávka), kolízie sa nemenia.
import * as THREE from 'three';
import { RoundedBoxGeometry } from 'three/addons/geometries/RoundedBoxGeometry.js';
import { mergeGeometries } from 'three/addons/utils/BufferGeometryUtils.js';

const TONE_PAINT = 1.0, TONE_DARK = 0.10, TONE_MID = 0.38, TONE_CHR = 0.80;

// jeden diel: rounded box s polomerom hrany r, rotácia okolo X (sklon),
// potom posun na pozíciu. Vertex color = tone (násobí inštančnú farbu).
function part(list, w, h, d, x, y, z, tone, rx, r, seg) {
  const rr = Math.max(0.005, Math.min(r, w / 2 - 0.01, h / 2 - 0.01, d / 2 - 0.01));
  const g = new RoundedBoxGeometry(w, h, d, seg, rr);
  if (rx) g.rotateX(rx);
  g.translate(x, y, z);
  const n = g.attributes.position.count;
  const ca = new Float32Array(n * 3);
  for (let i = 0; i < n; i++) { ca[i * 3] = tone; ca[i * 3 + 1] = tone; ca[i * 3 + 2] = tone; }
  g.setAttribute('color', new THREE.BufferAttribute(ca, 3));
  list.push(g);
}

// zoznam dielov → jedna zlíšená geometria (bez groupov)
function fuse(list) {
  const g = mergeGeometries(list);
  for (let i = 0; i < list.length; i++) list[i].dispose();
  return g;
}

// ---------- SILUETY ----------
// Každý typ: pole dielov [w,h,d,x,y,z,tone,rx,r,seg] pre karoséru (P) a sklo (G).
// plus wp = nápravy (x,z), head/brake = svetlá (x,y,z od stredu), blob = tieň.

const SEDAN = {
  P: [
    [1.80, 0.50, 4.20, 0, 0.62, 0, TONE_PAINT, 0, 0.10, 2],        // spodok
    [1.72, 0.16, 1.30, 0, 0.90, 1.38, TONE_PAINT, 0, 0.06, 2],      // kapota
    [1.72, 0.16, 1.00, 0, 0.90, -1.52, TONE_PAINT, 0, 0.06, 2],     // kufor
    [1.58, 0.12, 1.60, 0, 1.40, -0.10, TONE_PAINT, 0, 0.05, 2],     // strecha
    [1.60, 0.10, 0.30, 0, 0.95, 0.72, TONE_PAINT, 0, 0.04, 1],      // čelo pod čelné sklo
    [1.55, 0.08, 0.26, 0, 0.95, -1.05, TONE_PAINT, 0, 0.04, 1],     // hrana kufra
    [0.07, 0.56, 0.10, 0.74, 1.18, 0.60, TONE_PAINT, -0.50, 0.03, 1],  // A stĺpik vpravo
    [0.07, 0.56, 0.10, -0.74, 1.18, 0.60, TONE_PAINT, -0.50, 0.03, 1], // A vľavo
    [0.07, 0.56, 0.10, 0.74, 1.18, -0.88, TONE_PAINT, 0.45, 0.03, 1],  // C vpravo
    [0.07, 0.56, 0.10, -0.74, 1.18, -0.88, TONE_PAINT, 0.45, 0.03, 1], // C vľavo
    [0.05, 0.50, 0.07, 0.77, 1.16, -0.12, TONE_DARK, 0, 0.02, 1],      // B stĺpik vpravo
    [0.05, 0.50, 0.07, -0.77, 1.16, -0.12, TONE_DARK, 0, 0.02, 1],     // B vľavo
    [1.84, 0.24, 0.20, 0, 0.50, 2.04, TONE_PAINT, 0, 0.07, 1],         // predný nárazník
    [1.84, 0.24, 0.20, 0, 0.50, -2.04, TONE_PAINT, 0, 0.07, 1],        // zadný nárazník
    [0.80, 0.16, 0.06, 0, 0.68, 2.12, TONE_DARK, 0, 0.02, 1],          // mriežka
    [1.50, 0.10, 0.05, 0, 0.88, -2.11, TONE_DARK, 0, 0.02, 1],         // pás nad SPZ
    [1.86, 0.08, 2.40, 0, 0.38, 0, TONE_MID, 0, 0.03, 1],              // prahy
    [0.12, 0.05, 0.06, 0.90, 1.06, 0.52, TONE_DARK, 0, 0.015, 1],      // stopka zrkadlo P
    [0.12, 0.05, 0.06, -0.90, 1.06, 0.52, TONE_DARK, 0, 0.015, 1],     // stopka V
    [0.10, 0.13, 0.18, 0.985, 1.06, 0.52, TONE_DARK, 0, 0.03, 1],      // zrkadlo P
    [0.10, 0.13, 0.18, -0.985, 1.06, 0.52, TONE_DARK, 0, 0.03, 1],     // zrkadlo V
    [0.14, 0.07, 0.06, 0.55, 0.36, -2.13, TONE_CHR, 0, 0.02, 1],       // koncovka výfuku
    [0.02, 0.04, 0.16, 0.905, 0.92, 0.35, TONE_CHR, 0, 0.012, 1],      // kľučka predná P
    [0.02, 0.04, 0.16, -0.905, 0.92, 0.35, TONE_CHR, 0, 0.012, 1],     // kľučka predná V
    [0.02, 0.04, 0.16, 0.905, 0.92, -0.55, TONE_CHR, 0, 0.012, 1],     // kľučka zadná P
    [0.02, 0.04, 0.16, -0.905, 0.92, -0.55, TONE_CHR, 0, 0.012, 1],    // kľučka zadná V
    // --- GTA IV detaily nad koliesmi: tmavé dutiny (well) + rozšírený nadkolesník (flare).
    // Dutina sedí tesne nad pneumatikou (vrch 0,66), flare nad ňou trčí 2 cm
    // z boku karosérie — koleso nie je "prilepené" k holému kváderu.
    [0.12, 0.34, 1.10, 0.855, 0.62, 1.35, TONE_DARK, 0, 0.03, 1],
    [0.12, 0.34, 1.10, -0.855, 0.62, 1.35, TONE_DARK, 0, 0.03, 1],
    [0.12, 0.34, 1.10, 0.855, 0.62, -1.35, TONE_DARK, 0, 0.03, 1],
    [0.12, 0.34, 1.10, -0.855, 0.62, -1.35, TONE_DARK, 0, 0.03, 1],
    [0.06, 0.16, 1.16, 0.925, 0.86, 1.35, TONE_PAINT, 0, 0.03, 1],
    [0.06, 0.16, 1.16, -0.925, 0.86, 1.35, TONE_PAINT, 0, 0.03, 1],
    [0.06, 0.16, 1.16, 0.925, 0.86, -1.35, TONE_PAINT, 0, 0.03, 1],
    [0.06, 0.16, 1.16, -0.925, 0.86, -1.35, TONE_PAINT, 0, 0.03, 1],
  ],
  G: [
    [1.46, 0.045, 0.80, 0, 1.20, 0.58, 1, -0.50, 0.02, 1],   // čelné
    [1.42, 0.045, 0.72, 0, 1.19, -0.86, 1, 0.45, 0.02, 1],   // zadné
    [0.03, 0.46, 1.46, 0.775, 1.16, -0.14, 1, 0, 0.015, 1],  // bočné P
    [0.03, 0.46, 1.46, -0.775, 1.16, -0.14, 1, 0, 0.015, 1], // bočné V
  ],
  wp: [[-0.85, 1.35], [0.85, 1.35], [-0.85, -1.35], [0.85, -1.35]],
  head: [0.58, 0.70, 2.10], brake: [0.58, 0.78, -2.10], blob: [1.05, 2.25],
};

const HATCH = {
  P: [
    [1.78, 0.52, 3.95, 0, 0.64, 0, TONE_PAINT, 0, 0.10, 2],
    [1.70, 0.15, 1.15, 0, 0.93, 1.30, TONE_PAINT, 0, 0.06, 2],
    [1.60, 0.12, 1.90, 0, 1.46, -0.28, TONE_PAINT, 0, 0.05, 2],
    [1.66, 0.50, 0.16, 0, 1.15, -1.88, TONE_PAINT, 0.15, 0.05, 1],  // piate dvierka
    [1.58, 0.10, 0.28, 0, 0.98, 0.68, TONE_PAINT, 0, 0.04, 1],
    [0.07, 0.60, 0.10, 0.75, 1.24, 0.66, TONE_PAINT, -0.55, 0.03, 1],
    [0.07, 0.60, 0.10, -0.75, 1.24, 0.66, TONE_PAINT, -0.55, 0.03, 1],
    [0.07, 0.62, 0.10, 0.76, 1.24, -1.24, TONE_PAINT, 0.62, 0.03, 1],
    [0.07, 0.62, 0.10, -0.76, 1.24, -1.24, TONE_PAINT, 0.62, 0.03, 1],
    [0.05, 0.54, 0.07, 0.78, 1.22, -0.20, TONE_DARK, 0, 0.02, 1],
    [0.05, 0.54, 0.07, -0.78, 1.22, -0.20, TONE_DARK, 0, 0.02, 1],
    [1.82, 0.24, 0.18, 0, 0.52, 1.92, TONE_PAINT, 0, 0.07, 1],
    [1.82, 0.24, 0.18, 0, 0.52, -1.94, TONE_PAINT, 0, 0.07, 1],
    [0.78, 0.15, 0.06, 0, 0.70, 1.99, TONE_DARK, 0, 0.02, 1],
    [1.52, 0.12, 0.05, 0, 0.95, -2.00, TONE_DARK, 0, 0.02, 1],
    [1.84, 0.08, 2.20, 0, 0.40, 0, TONE_MID, 0, 0.03, 1],
    [0.12, 0.05, 0.06, 0.89, 1.10, 0.56, TONE_DARK, 0, 0.015, 1],
    [0.12, 0.05, 0.06, -0.89, 1.10, 0.56, TONE_DARK, 0, 0.015, 1],
    [0.10, 0.13, 0.18, 0.975, 1.10, 0.56, TONE_DARK, 0, 0.03, 1],
    [0.10, 0.13, 0.18, -0.975, 1.10, 0.56, TONE_DARK, 0, 0.03, 1],
    [0.02, 0.04, 0.15, 0.895, 0.95, 0.40, TONE_CHR, 0, 0.012, 1],
    [0.02, 0.04, 0.15, -0.895, 0.95, 0.40, TONE_CHR, 0, 0.012, 1],
    // nadkolesníky + tmavé dutiny (rovnaký vzor ako sedan, rázvor 1,20 / −1,28)
    [0.12, 0.34, 1.05, 0.845, 0.64, 1.20, TONE_DARK, 0, 0.03, 1],
    [0.12, 0.34, 1.05, -0.845, 0.64, 1.20, TONE_DARK, 0, 0.03, 1],
    [0.12, 0.34, 1.05, 0.845, 0.64, -1.28, TONE_DARK, 0, 0.03, 1],
    [0.12, 0.34, 1.05, -0.845, 0.64, -1.28, TONE_DARK, 0, 0.03, 1],
    [0.06, 0.16, 1.12, 0.915, 0.88, 1.20, TONE_PAINT, 0, 0.03, 1],
    [0.06, 0.16, 1.12, -0.915, 0.88, 1.20, TONE_PAINT, 0, 0.03, 1],
    [0.06, 0.16, 1.12, 0.915, 0.88, -1.28, TONE_PAINT, 0, 0.03, 1],
    [0.06, 0.16, 1.12, -0.915, 0.88, -1.28, TONE_PAINT, 0, 0.03, 1],
  ],
  G: [
    [1.46, 0.045, 0.85, 0, 1.26, 0.60, 1, -0.58, 0.02, 1],
    [1.40, 0.50, 0.04, 0, 1.22, -1.90, 1, 0.25, 0.02, 1],   // takmer zvislé zadné
    [0.03, 0.50, 1.60, 0.78, 1.22, -0.30, 1, 0, 0.015, 1],
    [0.03, 0.50, 1.60, -0.78, 1.22, -0.30, 1, 0, 0.015, 1],
  ],
  wp: [[-0.84, 1.20], [0.84, 1.20], [-0.84, -1.28], [0.84, -1.28]],
  head: [0.56, 0.72, 1.96], brake: [0.56, 0.80, -1.97], blob: [1.02, 2.05],
};

const VAN = {
  P: [
    [1.88, 1.30, 3.30, 0, 1.15, -0.50, TONE_PAINT, 0, 0.10, 2],   // nákladový box
    [1.88, 0.50, 1.60, 0, 0.70, 1.45, TONE_PAINT, 0, 0.10, 2],    // spodok kabíny
    [1.84, 0.30, 0.75, 0, 0.98, 1.95, TONE_PAINT, 0, 0.08, 2],    // krátky čuch
    [1.80, 0.06, 3.20, 0, 1.83, -0.50, TONE_PAINT, 0, 0.03, 1],   // strecha
    [0.08, 0.75, 0.10, 0.80, 1.30, 1.28, TONE_PAINT, -0.60, 0.03, 1],  // A vpravo
    [0.08, 0.75, 0.10, -0.80, 1.30, 1.28, TONE_PAINT, -0.60, 0.03, 1], // A vľavo
    [1.80, 1.10, 0.08, 0, 1.20, -2.16, TONE_PAINT, 0, 0.05, 1],   // zadné dvere
    [1.92, 0.30, 0.20, 0, 0.50, 2.28, TONE_PAINT, 0, 0.07, 1],
    [1.92, 0.30, 0.18, 0, 0.50, -2.24, TONE_PAINT, 0, 0.07, 1],
    [1.05, 0.28, 0.06, 0, 0.90, 2.32, TONE_DARK, 0, 0.02, 1],
    [1.90, 0.10, 3.60, 0, 0.36, 0, TONE_MID, 0, 0.03, 1],
    [0.14, 0.06, 0.08, 0.94, 1.30, 0.95, TONE_DARK, 0, 0.02, 1],
    [0.14, 0.06, 0.08, -0.94, 1.30, 0.95, TONE_DARK, 0, 0.02, 1],
    [0.10, 0.26, 0.20, 1.05, 1.30, 0.95, TONE_DARK, 0, 0.03, 1],  // veľké zrkadlá
    [0.10, 0.26, 0.20, -1.05, 1.30, 0.95, TONE_DARK, 0, 0.03, 1],
    [0.02, 0.05, 0.18, 0.945, 1.00, 0.60, TONE_CHR, 0, 0.012, 1],
    [0.02, 0.05, 0.18, -0.945, 1.00, 0.60, TONE_CHR, 0, 0.012, 1],
    // dodávka: len tmavé dutiny + plné nadkolesníky (nákladový box siaha až k pneumatikám)
    [0.14, 0.44, 1.10, 0.875, 0.72, 1.55, TONE_DARK, 0, 0.03, 1],
    [0.14, 0.44, 1.10, -0.875, 0.72, 1.55, TONE_DARK, 0, 0.03, 1],
    [0.14, 0.44, 1.10, 0.875, 0.72, -1.60, TONE_DARK, 0, 0.03, 1],
    [0.14, 0.44, 1.10, -0.875, 0.72, -1.60, TONE_DARK, 0, 0.03, 1],
    [0.06, 0.18, 1.16, 0.945, 0.97, 1.55, TONE_PAINT, 0, 0.03, 1],
    [0.06, 0.18, 1.16, -0.945, 0.97, 1.55, TONE_PAINT, 0, 0.03, 1],
    [0.06, 0.18, 1.16, 0.945, 0.97, -1.60, TONE_PAINT, 0, 0.03, 1],
    [0.06, 0.18, 1.16, -0.945, 0.97, -1.60, TONE_PAINT, 0, 0.03, 1],
  ],
  G: [
    [1.70, 0.045, 1.10, 0, 1.42, 1.05, 1, -0.65, 0.02, 1],        // obrovské čelné
    [0.03, 0.55, 0.95, 0.935, 1.25, 0.55, 1, 0, 0.015, 1],        // dverné P
    [0.03, 0.55, 0.95, -0.935, 1.25, 0.55, 1, 0, 0.015, 1],       // dverné V
  ],
  wp: [[-0.92, 1.55], [0.92, 1.55], [-0.92, -1.60], [0.92, -1.60]],
  head: [0.62, 0.95, 2.30], brake: [0.75, 1.10, -2.26], blob: [1.12, 2.50],
};

const SUV = {
  P: [
    [1.86, 0.62, 4.35, 0, 0.74, 0, TONE_PAINT, 0, 0.10, 2],
    [1.78, 0.16, 1.25, 0, 1.06, 1.40, TONE_PAINT, 0, 0.06, 2],
    [1.68, 0.12, 2.00, 0, 1.56, -0.20, TONE_PAINT, 0, 0.05, 2],
    [1.72, 0.42, 0.16, 0, 1.32, -2.00, TONE_PAINT, 0.22, 0.05, 1],
    [1.66, 0.10, 0.30, 0, 1.10, 0.75, TONE_PAINT, 0, 0.04, 1],
    [0.07, 0.60, 0.10, 0.78, 1.34, 0.70, TONE_PAINT, -0.48, 0.03, 1],
    [0.07, 0.60, 0.10, -0.78, 1.34, 0.70, TONE_PAINT, -0.48, 0.03, 1],
    [0.07, 0.60, 0.10, 0.79, 1.34, -1.15, TONE_PAINT, 0.38, 0.03, 1],
    [0.07, 0.60, 0.10, -0.79, 1.34, -1.15, TONE_PAINT, 0.38, 0.03, 1],
    [0.05, 0.55, 0.07, 0.80, 1.32, -0.25, TONE_DARK, 0, 0.02, 1],
    [0.05, 0.55, 0.07, -0.80, 1.32, -0.25, TONE_DARK, 0, 0.02, 1],
    [1.90, 0.30, 0.20, 0, 0.56, 2.10, TONE_PAINT, 0, 0.07, 1],
    [1.90, 0.30, 0.20, 0, 0.56, -2.10, TONE_PAINT, 0, 0.07, 1],
    [0.85, 0.22, 0.06, 0, 0.86, 2.18, TONE_DARK, 0, 0.02, 1],
    [1.55, 0.12, 0.05, 0, 1.02, -2.17, TONE_DARK, 0, 0.02, 1],
    [0.10, 0.26, 1.00, 0.885, 0.80, 1.38, TONE_DARK, 0, 0.04, 1],  // nadkolesa P
    [0.10, 0.26, 1.00, -0.885, 0.80, 1.38, TONE_DARK, 0, 0.04, 1],
    [0.10, 0.26, 1.00, 0.885, 0.80, -1.40, TONE_DARK, 0, 0.04, 1],
    [0.10, 0.26, 1.00, -0.885, 0.80, -1.40, TONE_DARK, 0, 0.04, 1],
    [0.06, 0.06, 1.80, 0.70, 1.66, -0.20, TONE_DARK, 0, 0.025, 1], // lišty na streche
    [0.06, 0.06, 1.80, -0.70, 1.66, -0.20, TONE_DARK, 0, 0.025, 1],
    [1.88, 0.09, 2.50, 0, 0.46, 0, TONE_MID, 0, 0.03, 1],
    [0.12, 0.05, 0.06, 0.92, 1.20, 0.62, TONE_DARK, 0, 0.015, 1],
    [0.12, 0.05, 0.06, -0.92, 1.20, 0.62, TONE_DARK, 0, 0.015, 1],
    [0.11, 0.14, 0.18, 1.005, 1.20, 0.62, TONE_DARK, 0, 0.03, 1],
    [0.11, 0.14, 0.18, -1.005, 1.20, 0.62, TONE_DARK, 0, 0.03, 1],
    [0.02, 0.04, 0.16, 0.935, 1.02, 0.40, TONE_CHR, 0, 0.012, 1],
    [0.02, 0.04, 0.16, -0.935, 1.02, 0.40, TONE_CHR, 0, 0.012, 1],
    // SUV má nadkolesníky z TONE_DARK — doplníme len tmavé dutiny pod nimi
    [0.12, 0.34, 1.05, 0.87, 0.62, 1.40, TONE_DARK, 0, 0.03, 1],
    [0.12, 0.34, 1.05, -0.87, 0.62, 1.40, TONE_DARK, 0, 0.03, 1],
    [0.12, 0.34, 1.05, 0.87, 0.62, -1.40, TONE_DARK, 0, 0.03, 1],
    [0.12, 0.34, 1.05, -0.87, 0.62, -1.40, TONE_DARK, 0, 0.03, 1],
  ],
  G: [
    [1.52, 0.045, 0.85, 0, 1.36, 0.66, 1, -0.50, 0.02, 1],
    [1.48, 0.045, 0.80, 0, 1.34, -1.22, 1, 0.42, 0.02, 1],
    [0.03, 0.52, 1.70, 0.81, 1.32, -0.28, 1, 0, 0.015, 1],
    [0.03, 0.52, 1.70, -0.81, 1.32, -0.28, 1, 0, 0.015, 1],
  ],
  wp: [[-0.93, 1.40], [0.93, 1.40], [-0.93, -1.40], [0.93, -1.40]],
  head: [0.60, 0.90, 2.14], brake: [0.60, 0.98, -2.12], blob: [1.10, 2.35],
};

export const CAR_TYPES = [SEDAN, HATCH, VAN, SUV];

// Sklo kabíny: NIE S.MAT.glass (fasádne sklo je takmer zrkadlo s envMap 1.5 —
// obloha ho vypaluje do biela a kabína vyzerá ako otvorená vaňa). Auto-sklo je
// tmavý, mierne drsný laminát: silueta drží, odraz je rozmazaný a tlmený.
export function makeCarGlassMaterial() {
  return new THREE.MeshPhysicalMaterial({
    color: 0x141c26, roughness: 0.18, metalness: 0.0,
    clearcoat: 0.9, clearcoatRoughness: 0.12, envMapIntensity: 0.5,
  });
}

// distribúcia typov: sedan/hatch drvá, van občas, SUV málo (reálny mix mesta)
const VT_SEQ = [0, 1, 0, 1, 0, 2, 1, 0, 3, 1, 0, 2, 1, 3, 0, 1];
export function nextVt(seq) { return VT_SEQ[seq % VT_SEQ.length]; }

// vyskladá geometriu typu: group0 = lak+tmavé detaily (vertexColors),
// group1 = sklo. Anchor je (0,0,0) v bode, kam kreslí drawCars (y=0.62 nad zemou).
export function buildTypeGeometry(t) {
  const spec = CAR_TYPES[t];
  const paint = [], glass = [];
  for (const p of spec.P) part(paint, p[0], p[1], p[2], p[3], p[4], p[5], p[6], p[7], p[8], p[9]);
  for (const g of spec.G) part(glass, g[0], g[1], g[2], g[3], g[4], g[5], 1, g[7], g[8], g[9]);
  const fused = mergeGeometries([fuse(paint), fuse(glass)], true); // 2 groupy
  fused.translate(0, -0.62, 0);
  return fused;
}
