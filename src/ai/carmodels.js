// src/ai/carmodels.js — geometrie TYPOV AI áut (sedan / hatch / dodávka / SUV).
// GTA IV aesthetic: hladké zaoblené karosérie z profilových loftov (nie krabice),
// skosené čelné sklo, kabína so stĺpikmi a strechou, nadsadené blatníky, lemy
// kolies, boky dverí, zrkadlá, mriežka, ŠPZ a svetlá. Vertex farby držia kontrast
// (1.00 = lak, 0.10 = tmavý plast, 0.38 = stredný tón, 0.80 = chróm, červené
// kryty svetiel). Dve groupy na typ: 0 = lak+detaily (inštančná farba), 1 = sklo.
// 4 typy = 8 draw callov. +Z dopredu, geometria sa na konci posúva -0.62
// (drawCars ju stavia 0.62 nad zemou, takže y v dieloch = výška nad zemou).
import * as THREE from 'three';
import { RoundedBoxGeometry } from 'three/addons/geometries/RoundedBoxGeometry.js';
import { mergeGeometries } from 'three/addons/utils/BufferGeometryUtils.js';

const TONE_PAINT = 1.0, TONE_DARK = 0.10, TONE_MID = 0.38, TONE_CHR = 0.80;
// Kryty svetiel: vertex farba sa násobí farbou inštancie, takže čistá biela sa
// nedá — jasná zložka >1 aspoň prebijie lak a kryt svieti. Zadné kryty sú
// červenkasté, takže aj na modrom aute zostanú tmavočervené.
const TONE_LENS = [1.35, 1.32, 1.24];
const TONE_TAIL = [0.95, 0.20, 0.16];
const TONE_AMBER = [1.0, 0.55, 0.16];

// ---------- POMOCNÉ GEOMETRIE ----------
// Farba dielu: číslo = šedý tón, pole = RGB. Vždy sa zapisuje atribút `color`,
// lebo group 0 má material.vertexColors a inštančná farba ho násobí.
function tint(geo, tone) {
  const c = Array.isArray(tone) ? tone : [tone, tone, tone];
  const n = geo.attributes.position.count;
  const a = new Float32Array(n * 3);
  for (let i = 0; i < n; i++) {
    a[i * 3] = c[0]; a[i * 3 + 1] = c[1]; a[i * 3 + 2] = c[2];
  }
  geo.setAttribute('color', new THREE.BufferAttribute(a, 3));
  return geo;
}

// Zaoblený kváder. seg=0 = obyčajný box (12 trojuholníkov) pre drobnosti,
// seg=1 = 108 trojuholníkov s hladkým okrajom — len tam, kde je vidieť.
function box(w, h, d, x, y, z, tone, r = 0.03, seg = 0) {
  if (seg <= 0) { // RoundedBoxGeometry(seg=0) sa vráti pred skalovaním na w/h/d
    const g = new THREE.BoxGeometry(w, h, d);
    g.translate(x, y, z);
    return tint(g, tone);
  }
  const rr = Math.max(0.004, Math.min(r, w / 2 - 0.01, h / 2 - 0.01, d / 2 - 0.01));
  const g = new RoundedBoxGeometry(w, h, d, seg, rr);
  g.translate(x, y, z);
  return tint(g, tone);
}

// Valec s osou X/Y/Z (výfuk, anténa, hriadeľ).
function cyl(x, y, z, len, rad, axis, tone, seg = 10) {
  const g = new THREE.CylinderGeometry(rad, rad, len, seg, 1, false);
  if (axis === 'x') g.rotateZ(Math.PI / 2);
  else if (axis === 'z') g.rotateX(Math.PI / 2);
  g.translate(x, y, z);
  return tint(g, tone);
}

// Trám medzi dvoma bodmi: stĺpiky kabíny, zrkadlá. Lokálne Y = smer trámu,
// lokálne Z = vonkajšia strana (aby zrkadlo/stĺpik neležal vnútri skla).
function beam(ax, ay, az, bx, by, bz, w, d, tone, seg = 0) {
  let dx = bx - ax, dy = by - ay, dz = bz - az;
  const len = Math.hypot(dx, dy, dz) || 1;
  dx /= len; dy /= len; dz /= len;
  // vonkajší smer = od osi kabíny (X) a od stredu (Z)
  let ox = (ax + bx) * 0.5, oz = (az + bz) * 0.5;
  const olen = Math.hypot(ox, oz) || 1;
  ox /= olen; oz /= olen;
  const od = ox * dx + oz * dz;
  ox -= dx * od; oz -= dz * od;
  const on = Math.hypot(ox, oz) || 1;
  ox /= on; oz /= on;
  const sx = dy * oz, sy = dz * ox - dx * oz, sz = -dy * ox; // side = dir × out
  const g = seg > 0
    ? new RoundedBoxGeometry(w, len, d, seg, Math.min(w, d) * 0.3)
    : new THREE.BoxGeometry(w, len, d);
  const m = new THREE.Matrix4().makeBasis(
    new THREE.Vector3(sx, sy, sz),
    new THREE.Vector3(dx, dy, dz),
    new THREE.Vector3(ox, 0, oz),
  );
  m.setPosition((ax + bx) * 0.5, (ay + by) * 0.5, (az + bz) * 0.5);
  g.applyMatrix4(m);
  return tint(g, tone);
}

// Karoséria: loft prierezov pozdĺž Z. Každý rez [z, hw, yb, yt] je superelipsa
// (p ≈ 0.42) — zaoblený obdĺžnik, teda hladké boky aj kapota, žiadne krabice.
// Vrcholy sú zdieľané medzi rezmi, takže computeVertexNormals dá plynulý prechod.
function hull(stations, n = 24, pw = 0.42) {
  const pos = [], col = [], idx = [];
  const rings = [];
  for (let s = 0; s < stations.length; s++) {
    const z = stations[s][0], hw = stations[s][1];
    const yb = stations[s][2], yt = stations[s][3];
    const cy = (yb + yt) * 0.5, hy = (yt - yb) * 0.5;
    for (let i = 0; i < n; i++) {
      const th = i / n * Math.PI * 2;
      const cx = Math.cos(th), sy = Math.sin(th);
      const x = hw * Math.sign(cx) * Math.abs(cx) ** pw;
      const y = cy + hy * Math.sign(sy) * Math.abs(sy) ** pw;
      rings.push(pos.length / 3);
      pos.push(x, y, z);
      // spodná obvodová línia stmavne (prah + podvozok v tieni)
      const tone = (y - yb) < (yt - yb) * 0.10 ? TONE_MID : TONE_PAINT;
      col.push(tone, tone, tone);
    }
  }
  for (let s = 0; s < stations.length - 1; s++) {
    for (let i = 0; i < n; i++) {
      const i2 = (i + 1) % n;
      const a = rings[s * n + i], b = rings[s * n + i2];
      const c = rings[(s + 1) * n + i2], d = rings[(s + 1) * n + i];
      idx.push(a, b, c, a, c, d); // test: vonkajšia strana (pozri komentár nižšie)
    }
  }
  // čelá: vejár z jedného stredu (predok +Z, zadok -Z)
  const first = stations[0], last = stations[stations.length - 1];
  const c0 = pos.length / 3;
  pos.push(0, (first[2] + first[3]) * 0.5, first[0]);
  col.push(TONE_PAINT, TONE_PAINT, TONE_PAINT);
  const c1 = pos.length / 3;
  pos.push(0, (last[2] + last[3]) * 0.5, last[0]);
  col.push(TONE_PAINT, TONE_PAINT, TONE_PAINT);
  for (let i = 0; i < n; i++) {
    const i2 = (i + 1) % n;
    // zadok (-Z) a predok (+Z): opačné poradie, aby normála vždy mierila von
    idx.push(c0, rings[i2], rings[i]);
    idx.push(c1, rings[(stations.length - 1) * n + i], rings[(stations.length - 1) * n + i2]);
  }
  const g = new THREE.BufferGeometry();
  g.setAttribute('position', new THREE.Float32BufferAttribute(pos, 3));
  g.setAttribute('color', new THREE.Float32BufferAttribute(col, 3));
  g.setIndex(idx);
  g.computeVertexNormals();
  g.setAttribute('uv', new THREE.Float32BufferAttribute(new Float32Array(pos.length / 3 * 2), 2));
  return g;
}

// Obrys kabíny v pôdoryse: zaoblený obdĺžnik, body zoradené z predu doprava
// dozadu a po ľavej strane späť. Všetky rezy používajú rovnaký počet bodov,
// takže index k je na každom reze rovnaké miesto (A/B/C stĺpiky, sklo).
function planRing(z0, z1, hw, r, nS, nC) {
  const rr = Math.min(r, hw * 0.9, (z1 - z0) * 0.45);
  const pts = [];
  const push = (x, z) => pts.push({ x, z });
  const idx = {};
  // predná hrana zľava doprava
  for (let i = 0; i < nS; i++) push(-hw + rr + 2 * (hw - rr) * i / (nS - 1), z1);
  idx.fr = pts.length;
  for (let i = 0; i < nC; i++) { // predný pravý roh 90° -> 0°
    const a = Math.PI / 2 * (1 - (i + 1) / (nC + 1));
    push(hw - rr + Math.cos(a) * rr, z1 - rr + Math.sin(a) * rr);
  }
  idx.right = pts.length;
  for (let i = 0; i < nS; i++) push(hw, z1 - rr - (z1 - z0 - 2 * rr) * i / (nS - 1));
  idx.rr = pts.length;
  for (let i = 0; i < nC; i++) { // zadný pravý roh 0° -> -90°
    const a = -Math.PI / 2 * (i + 1) / (nC + 1);
    push(hw - rr + Math.cos(a) * rr, z0 + rr + Math.sin(a) * rr);
  }
  for (let i = 0; i < nS; i++) push(hw - rr - 2 * (hw - rr) * i / (nS - 1), z0);
  idx.rl = pts.length;
  for (let i = 0; i < nC; i++) { // zadný ľavý roh -90° -> -180°
    const a = -Math.PI / 2 - Math.PI / 2 * (i + 1) / (nC + 1);
    push(-hw + rr + Math.cos(a) * rr, z0 + rr + Math.sin(a) * rr);
  }
  idx.left = pts.length;
  for (let i = 0; i < nS; i++) push(-hw, z0 + rr + (z1 - z0 - 2 * rr) * i / (nS - 1));
  idx.fl = pts.length;
  for (let i = 0; i < nC; i++) { // predný ľavý roh 180° -> 90°
    const a = Math.PI - Math.PI / 2 * (i + 1) / (nC + 1);
    push(-hw + rr + Math.cos(a) * rr, z1 - rr + Math.sin(a) * rr);
  }
  return { pts, idx, n: pts.length, nS, nC };
}

// Kabína: sklenený pás medzi základným a horným obrysom. Stĺpiky sa kreslia
// ako trámy na povrch; niektoré stĺpce môžu byť lak (dodávka = plné zadné boky).
// quad dostane vonkajšiu orientáciu podľa smeru od stredu kabíny.
function band(bottom, top, isGlass, paintList, glassList, trimY, trimTone) {
  const n = bottom.pts.length;
  let zmin = 1e9, zmax = -1e9;
  for (const p of bottom.pts) { if (p.z < zmin) zmin = p.z; if (p.z > zmax) zmax = p.z; }
  const zc = (zmin + zmax) * 0.5;
  const f = trimY !== undefined ? (trimY - bottom.y) / (top.y - bottom.y) : 0;
  for (let i = 0; i < n; i++) {
    const i2 = (i + 1) % n;
    const b0 = bottom.pts[i], b1 = bottom.pts[i2];
    const t0 = top.pts[i], t1 = top.pts[i2];
    const a = [b0.x, bottom.y, b0.z], b = [b1.x, bottom.y, b1.z];
    const c = [t1.x, top.y, t1.z], d = [t0.x, top.y, t0.z];
    // vonkajší smer v pôdoryse (od stredu kabíny)
    const ox = (b0.x + b1.x + t0.x + t1.x) * 0.25;
    const oz = (b0.z + b1.z + t0.z + t1.z) * 0.25 - zc;
    // normála trojice (a,b,c); ak mieria dovnútra, prehoď poradie
    const ux = b[0] - a[0], uy = b[1] - a[1], uz = b[2] - a[2];
    const vx = c[0] - a[0], vy = c[1] - a[1], vz = c[2] - a[2];
    const nx = uy * vz - uz * vy, nz = ux * vy - uy * vx;
    const flip = (nx * ox + nz * oz) < 0;
    let a2 = a, b2 = b;
    if (f > 0) { // spodný tmavý lem skla (tesnenie) + sklo až nad ním
      a2 = [a[0] + (d[0] - a[0]) * f, trimY, a[2] + (d[2] - a[2]) * f];
      b2 = [b[0] + (c[0] - b[0]) * f, trimY, b[2] + (c[2] - b[2]) * f];
      if (flip) pushQuad(paintList, a, a2, b2, b, trimTone);
      else pushQuad(paintList, a, b, b2, a2, trimTone);
    }
    const list = isGlass(i) ? glassList : paintList;
    if (flip) pushQuad(list, a2, d, c, b2); else pushQuad(list, a2, b2, c, d);
  }
}

// Dve trojuholníky z 4 bodov (non-indexed), farbu doplní volajúci.
function pushQuad(list, a, b, c, d, tone) {
  const g = new THREE.BufferGeometry();
  g.setAttribute('position', new THREE.Float32BufferAttribute(
    [...a, ...b, ...c, ...a, ...c, ...d], 3));
  g.computeVertexNormals();
  g.setAttribute('uv', new THREE.Float32BufferAttribute(new Float32Array(12), 2));
  if (tone !== undefined) tint(g, tone);
  list.push(g);
}

// Strecha: kupola nad horným obrysom kabíny (3 medzikružia + stred).
function roofCap(top, heights, scales) {
  const pos = [], idx = [];
  let cx = 0, cz = 0;
  for (const p of top.pts) { cx += p.x / top.n; cz += p.z / top.n; }
  const rings = [];
  for (let r = 0; r < scales.length; r++) {
    rings.push(pos.length / 3);
    for (const p of top.pts) pos.push(cx + (p.x - cx) * scales[r], heights[r], cz + (p.z - cz) * scales[r]);
  }
  const n = top.n;
  for (let r = 0; r < scales.length - 1; r++) {
    for (let i = 0; i < n; i++) {
      const i2 = (i + 1) % n;
      const a = rings[r] + i, b = rings[r] + i2, c = rings[r + 1] + i2, d = rings[r + 1] + i;
      idx.push(a, d, c, a, c, b);
    }
  }
  const ctr = pos.length / 3;
  pos.push(cx, heights[heights.length - 1], cz);
  const last = rings[rings.length - 1];
  for (let i = 0; i < n; i++) idx.push(ctr, last + i, last + (i + 1) % n);
  const g = new THREE.BufferGeometry();
  g.setAttribute('position', new THREE.Float32BufferAttribute(pos, 3));
  g.setIndex(idx);
  g.computeVertexNormals();
  g.setAttribute('uv', new THREE.Float32BufferAttribute(new Float32Array(pos.length / 3 * 2), 2));
  return g;
}

// Tmavý lem blatníka: polkruhový pás v rovine YZ okolo kolesa. Vonkajšia strana
// dostane správnu orientáciu (zrkadlenie na ľavú stranu otáča winding).
function arch(x, cz, cy, r0, r1, tone, seg = 10) {
  const pos = [], idx = [];
  const left = x < 0;
  for (let i = 0; i <= seg; i++) {
    const a = Math.PI * i / seg; // 0 = predok, PI = zadok
    const c = Math.cos(a), s = Math.sin(a);
    pos.push(x, cy + s * r0, cz + c * r0);
    pos.push(x, cy + s * r1, cz + c * r1);
  }
  for (let i = 0; i < seg; i++) {
    const a = i * 2, b = a + 1, c = a + 2, d = a + 3;
    if (left) idx.push(a, b, c, b, d, c);
    else idx.push(a, c, b, b, c, d);
  }
  const g = new THREE.BufferGeometry();
  g.setAttribute('position', new THREE.Float32BufferAttribute(pos, 3));
  g.setIndex(idx);
  g.computeVertexNormals();
  g.setAttribute('uv', new THREE.Float32BufferAttribute(new Float32Array(pos.length / 3 * 2), 2));
  return tint(g, tone);
}

// Tmavá polodisková priehlbeň za kolesom (vizuálne vyrezaný podbeh).
function well(x, cy, cz, r, tone) {
  const g = new THREE.CircleGeometry(r, 12, 0, Math.PI);
  if (x > 0) g.rotateY(Math.PI / 2); else g.rotateY(-Math.PI / 2);
  g.translate(x, cy, cz);
  return tint(g, tone);
}

function fuse(list) {
  // RoundedBoxGeometry je non-indexed, CylinderGeometry/loft indexované.
  // mergeGeometries na miešanom poli vráti null, preto najprv zjednotiť.
  // Atribúty musia sedieť na všetkých dieloch (color chýba pri sklenených
  // quad-och a lakovaných stĺpcoch kabíny) — doplníme neutrálnu farbu.
  const flat = list.map((g) => {
    const n = g.index ? g.toNonIndexed() : g;
    if (!n.attributes.color) tint(n, 1);
    return n;
  });
  const g = mergeGeometries(flat);
  for (let i = 0; i < flat.length; i++) if (flat[i] !== list[i]) flat[i].dispose();
  for (let i = 0; i < list.length; i++) list[i].dispose();
  return g;
}

// ---------- SILUETY ----------
// Každý typ: pole rezov karosérie (hull), kabína (base/top obrysy), nárazníky,
// svetlá (head/brake = pozícia inštančných boxov z traffic.js), rázvor (wp)
// a tieň (blob). Rozmery držia pôdorys kolízie 1.84 × 4.20 m, zrkadlá môžu
// prevýšiť šírku o pár cm (ako reálne auto). y = výška nad zemou.

const SEDAN = {
  // z, polovičná šírka, spodok, vrch (zadok -> predok)
  hull: [
    [-2.02, 0.72, 0.34, 0.72], [-1.92, 0.85, 0.27, 0.88],
    [-1.70, 0.90, 0.24, 0.96], [-1.30, 0.905, 0.23, 1.00],
    [-0.60, 0.905, 0.22, 1.005], [0.20, 0.905, 0.22, 1.00],
    [0.60, 0.90, 0.23, 0.985], [1.05, 0.895, 0.24, 0.955],
    [1.55, 0.885, 0.26, 0.925], [1.86, 0.855, 0.30, 0.86],
    [1.98, 0.80, 0.33, 0.80], [2.02, 0.68, 0.38, 0.70],
  ],
  cabin: {
    b0: -1.05, b1: 0.60, bh: 0.850, t0: -0.88, t1: 0.22, th: 0.755,
    yb: 1.00, yt: 1.435, r: 0.22, bZ: -0.30,
    roof: [0.0, 0.030, 0.050, 0.060], scales: [1.0, 0.97, 0.86, 0.62],
  },
  front: { z: 2.06, w: 1.78, y: 0.42, h: 0.30, d: 0.20, gw: 0.92, gh: 0.20, gy: 0.66, bars: 4, plate: true, py: 0.44 },
  rear: { z: -2.05, w: 1.76, y: 0.42, h: 0.30, d: 0.20, plate: true, py: 0.50 },
  head: [0.58, 0.70, 2.00], brake: [0.60, 0.68, -1.99],
  wp: [[-0.785, 1.35], [0.785, 1.35], [-0.785, -1.35], [0.785, -1.35]],
  archR: 0.43, mirrorZ: 0.50, handleZ: [0.28, -0.55], doorZ: [0.15, -0.62],
  rails: false, antennaZ: -0.75, exhaustX: 0.52, blob: [1.05, 2.25],
  spoiler: 'lip',
};

const HATCH = {
  hull: [
    [-1.94, 0.70, 0.34, 0.74], [-1.86, 0.84, 0.27, 0.90],
    [-1.65, 0.89, 0.24, 1.00], [-1.30, 0.895, 0.23, 1.00],
    [-0.60, 0.895, 0.22, 1.00], [0.20, 0.895, 0.22, 1.00],
    [0.55, 0.89, 0.23, 0.985], [1.00, 0.885, 0.24, 0.955],
    [1.45, 0.875, 0.26, 0.93], [1.75, 0.845, 0.30, 0.86],
    [1.90, 0.80, 0.33, 0.79], [1.95, 0.68, 0.38, 0.70],
  ],
  cabin: {
    b0: -1.78, b1: 0.55, bh: 0.845, t0: -1.62, t1: 0.18, th: 0.748,
    yb: 1.00, yt: 1.505, r: 0.22, bZ: -0.28,
    roof: [0.0, 0.030, 0.050, 0.058], scales: [1.0, 0.97, 0.86, 0.62],
  },
  front: { z: 1.99, w: 1.76, y: 0.42, h: 0.30, d: 0.18, gw: 0.88, gh: 0.18, gy: 0.68, bars: 3, plate: true, py: 0.44 },
  rear: { z: -1.97, w: 1.74, y: 0.42, h: 0.30, d: 0.18, plate: true, py: 0.52 },
  head: [0.56, 0.66, 1.94], brake: [0.58, 0.80, -1.90],
  wp: [[-0.785, 1.20], [0.785, 1.20], [-0.785, -1.28], [0.785, -1.28]],
  archR: 0.43, mirrorZ: 0.45, handleZ: [0.24, -0.50], doorZ: [0.12, -0.58],
  rails: false, antennaZ: -0.70, exhaustX: 0.48, blob: [1.02, 2.05],
  spoiler: 'hatch',
};

const VAN = {
  hull: [
    [-2.02, 0.76, 0.36, 0.86], [-1.94, 0.86, 0.28, 1.00],
    [-1.75, 0.90, 0.25, 1.05], [-0.60, 0.905, 0.24, 1.05],
    [0.40, 0.905, 0.23, 1.05], [0.95, 0.90, 0.24, 1.03],
    [1.40, 0.89, 0.26, 1.00], [1.75, 0.865, 0.30, 0.94],
    [1.95, 0.80, 0.34, 0.86], [2.02, 0.68, 0.40, 0.76],
  ],
  cabin: {
    b0: -2.00, b1: 1.20, bh: 0.885, t0: -1.98, t1: 0.86, th: 0.815,
    yb: 1.03, yt: 1.90, r: 0.18, bZ: 0.08,
    // dodávka: plné zadné boky (náklad), sklo len predné dvere + predok/zadok
    glass: (i, r) => {
      if (i >= r.idx.right && i < r.idx.rr) return (i - r.idx.right) < 2;
      if (i >= r.idx.left) return (r.n - i) <= 2;
      return true;
    },
    roof: [0.0, 0.018, 0.032, 0.040], scales: [1.0, 0.99, 0.95, 0.75],
  },
  front: { z: 2.06, w: 1.82, y: 0.44, h: 0.32, d: 0.20, gw: 1.00, gh: 0.22, gy: 0.72, bars: 3, plate: true, py: 0.44 },
  rear: { z: -2.05, w: 1.82, y: 0.44, h: 0.32, d: 0.20, plate: true, py: 0.46 },
  head: [0.66, 0.78, 1.98], brake: [0.74, 1.15, -2.00],
  wp: [[-0.80, 1.55], [0.80, 1.55], [-0.80, -1.60], [0.80, -1.60]],
  archR: 0.46, mirrorZ: 0.95, handleZ: [0.35, -0.55], doorZ: [0.10, -1.30],
  rails: true, antennaZ: -0.55, exhaustX: 0.58, blob: [1.10, 2.40],
};

const SUV = {
  hull: [
    [-2.02, 0.74, 0.36, 0.86], [-1.94, 0.86, 0.28, 1.00],
    [-1.72, 0.90, 0.25, 1.09], [-1.20, 0.905, 0.24, 1.10],
    [-0.40, 0.905, 0.23, 1.10], [0.35, 0.90, 0.23, 1.09],
    [0.65, 0.895, 0.24, 1.07], [1.10, 0.89, 0.26, 1.03],
    [1.55, 0.88, 0.28, 1.00], [1.86, 0.85, 0.32, 0.94],
    [1.98, 0.80, 0.35, 0.86], [2.02, 0.68, 0.40, 0.76],
  ],
  cabin: {
    b0: -1.92, b1: 0.62, bh: 0.860, t0: -1.78, t1: 0.25, th: 0.780,
    yb: 1.10, yt: 1.66, r: 0.20, bZ: -0.28,
    roof: [0.0, 0.026, 0.042, 0.050], scales: [1.0, 0.98, 0.90, 0.66],
  },
  front: { z: 2.07, w: 1.80, y: 0.46, h: 0.32, d: 0.20, gw: 0.94, gh: 0.20, gy: 0.76, bars: 4, plate: true, py: 0.46 },
  rear: { z: -2.06, w: 1.80, y: 0.46, h: 0.32, d: 0.20, plate: true, py: 0.54 },
  head: [0.60, 0.80, 2.00], brake: [0.62, 0.88, -1.99],
  wp: [[-0.80, 1.40], [0.80, 1.40], [-0.80, -1.40], [0.80, -1.40]],
  archR: 0.47, mirrorZ: 0.52, handleZ: [0.30, -0.52], doorZ: [0.15, -0.60],
  rails: true, antennaZ: -0.80, exhaustX: 0.55, blob: [1.10, 2.35],
};

// ---------- STAVBA TYPU ----------
// Najbližší bod pravého/ľavého boku k cieľovému z (B stĺpik).
function nearestSide(ring, start, count, z) {
  let best = start, bd = 1e9;
  for (let i = 0; i < count; i++) {
    const d = Math.abs(ring.pts[start + i].z - z);
    if (d < bd) { bd = d; best = start + i; }
  }
  return best;
}

// Nárazník + mriežka/ŠPZ/svetlá. dir=1 predok, dir=-1 zadok; L = head/brake
// pozícia inštančného emissive boxu (kreslí ho traffic.js).
function endCap(paint, o, dir, L) {
  const zc = o.z - dir * o.d * 0.5;
  paint.push(box(o.w, o.h, o.d, 0, o.y, zc, TONE_PAINT, 0.07, 1));
  paint.push(box(o.w * 0.97, o.h * 0.46, o.d * 0.97, 0, o.y - o.h * 0.55,
    zc + dir * 0.004, TONE_MID, 0.03, 0));
  if (o.gw) { // mriežka: tmavá vložka + chrómové lišty
    const gz = o.z - dir * 0.055;
    paint.push(box(o.gw, o.gh, 0.06, 0, o.gy, gz, TONE_DARK, 0.02, 0));
    const bars = o.bars || 3;
    for (let i = 0; i < bars; i++) {
      const y = o.gy - o.gh * 0.34 + i * (o.gh * 0.68 / Math.max(1, bars - 1));
      paint.push(box(o.gw - 0.10, 0.014, 0.024, 0, y, gz + dir * 0.034, TONE_CHR, 0.005, 0));
    }
  }
  for (const sx of [-1, 1]) {
    // tmavý kryt svetla + jasný rám (emissive box je pred ním)
    paint.push(box(0.54, 0.30, 0.12, sx * L[0], L[1], L[2] - dir * 0.03, TONE_DARK, 0.025, 0));
    paint.push(box(0.48, 0.25, 0.02, sx * L[0], L[1], L[2] + dir * 0.032,
      dir > 0 ? TONE_LENS : TONE_TAIL, 0.01, 0));
  }
  if (o.plate) { // ŠPZ: tmavá priehlbeň + svetlý štítok
    paint.push(box(0.56, 0.19, 0.03, 0, o.py, o.z + dir * 0.01, TONE_DARK, 0.01, 0));
    paint.push(box(0.50, 0.13, 0.02, 0, o.py, o.z + dir * 0.035, 0.55, 0.006, 0));
  }
  if (dir > 0) { // hmlovky
    for (const sx of [-1, 1]) paint.push(box(0.15, 0.06, 0.02, sx * 0.62,
      o.y - o.h * 0.55, o.z + dir * 0.006, TONE_LENS, 0.005, 0));
  } else { // zadné odrazky
    for (const sx of [-1, 1]) paint.push(box(0.13, 0.05, 0.02, sx * 0.66,
      o.y - o.h * 0.55, o.z + dir * 0.006, TONE_TAIL, 0.005, 0));
  }
}

// ---------- INTERIÉR KABÍNY ----------
// Cez tónované sklo musí byť vidieť, že auto nie je prázdna vaňa: palubovka,
// dva predné sedadlá, zadná lavica, volant so stĺpikom a tmavý strop. Všetko
// ide do groupy laku s veľmi tmavými vertex tónmi (inštančná farba karosérie
// ich takmer neovplyvní), takže 0 draw callov navyše. Rozmery sa odvodzujú
// z kabíny typu — dodávka má vysoký strop, sedan nízky.
function addInterior(paint, cfg){
  const cb = cfg.cabin;
  const room = Math.max(0.30, cb.yt - cb.yb);
  const frontZ = cb.b1 - 0.55;
  const rearZ = cb.b0 + 0.55;
  const seatW = Math.min(0.54, cb.bh * 0.62);
  const baseY = cb.yb + 0.10;
  const backH = Math.min(0.44, room * 0.64);
  // palubovka + prístrojový štít + stredový tunel
  paint.push(box(cb.bh * 1.54, 0.17, 0.36, 0, cb.yb + 0.17, cb.b1 - 0.26, [0.075, 0.080, 0.085], 0.03, 0));
  paint.push(box(0.46, 0.15, 0.12, -0.36, cb.yb + 0.30, cb.b1 - 0.34, [0.05, 0.05, 0.055], 0.02, 0));
  paint.push(box(0.24, 0.13, 0.62, 0, cb.yb + 0.08, frontZ - 0.18, [0.07, 0.07, 0.075], 0.02, 0));
  // predné sedadlá (o niečo svetlejšie, aby cez tónované sklo vidieť látku)
  for (const sx of [-1, 1]) {
    paint.push(box(seatW, 0.13, 0.52, sx * cb.bh * 0.48, baseY, frontZ, [0.26, 0.22, 0.19], 0.04, 0));
    paint.push(box(seatW, backH, 0.13, sx * cb.bh * 0.48, baseY + 0.06 + backH * 0.5,
      frontZ - 0.25, [0.23, 0.19, 0.16], 0.04, 0));
    // opierka hlavy
    paint.push(box(seatW * 0.55, 0.13, 0.10, sx * cb.bh * 0.48, baseY + 0.10 + backH,
      frontZ - 0.26, [0.21, 0.18, 0.16], 0.03, 0));
  }
  // zadná lavica (dodávka ju má širšiu)
  const rearW = cb.bh * 1.18;
  paint.push(box(rearW, 0.13, 0.48, 0, baseY, rearZ, [0.22, 0.19, 0.16], 0.04, 0));
  paint.push(box(rearW, backH * 0.92, 0.12, 0, baseY + 0.06 + backH * 0.46,
    rearZ - 0.22, [0.21, 0.18, 0.15], 0.04, 0));
  // volant: veniec + stĺpik (sedí pred vodičom vľavo)
  const sw = new THREE.TorusGeometry(0.115, 0.017, 6, 14);
  sw.rotateX(0.32);
  sw.translate(-0.36, cb.yb + 0.30, cb.b1 - 0.42);
  paint.push(tint(sw, [0.20, 0.20, 0.21]));
  paint.push(cyl(-0.36, cb.yb + 0.24, cb.b1 - 0.46, 0.16, 0.018, 'z', [0.08, 0.08, 0.09], 6));
  // tmavý strop kabíny (podstrešie) — cez sklo pôsobí ako uzavretý interiér
  paint.push(box(cb.bh * 1.62, 0.025, Math.max(0.3, cb.t1 - cb.t0 - 0.18),
    0, cb.yt - 0.035, (cb.t0 + cb.t1) * 0.5, [0.055, 0.058, 0.062], 0, 0));
}

export function buildCar(cfg) {
  const paint = [], glass = [];
  const cb = cfg.cabin;
  // karoséria: hladký loft (boky, kapota, kufor, prahy v jednom kuse)
  paint.push(hull(cfg.hull, 26, 0.42));

  // kabína: sklenený pás so skoseným čelným/zadným sklom, strecha-kupola
  const br = planRing(cb.b0, cb.b1, cb.bh, cb.r, 7, 3);
  const tr = planRing(cb.t0, cb.t1, cb.th, cb.r * 0.85, 7, 3);
  const isGlass = cb.glass ? (i) => cb.glass(i, br) : () => true;
  band({ pts: br.pts, y: cb.yb }, { pts: tr.pts, y: cb.yt }, isGlass,
    paint, glass, cb.yb + 0.034, TONE_DARK); // spodný tmavý lem skla
  paint.push(roofCap(tr, cb.roof.map((d) => cb.yt + d), cb.scales));
  // Interiér (palubovka, sedadlá, volant) — viditeľný cez tónované sklo.
  addInterior(paint, cfg);

  // A/C stĺpiky na hranách obrysu (body v strede zaobleného rohu)
  const corners = [br.idx.fr, br.idx.rr, br.idx.rl, br.idx.fl];
  for (let c = 0; c < 4; c++) {
    const bi = corners[c] + 1;
    const b = br.pts[bi], t = tr.pts[bi];
    paint.push(beam(b.x, cb.yb, b.z, t.x, cb.yt, t.z, 0.088, 0.05, TONE_PAINT));
  }
  // B stĺpiky na oboch bokoch (delia predné/zadné okno)
  const bcols = [nearestSide(br, br.idx.right, 7, cb.bZ), nearestSide(br, br.idx.left, 7, cb.bZ)];
  for (const bi of bcols) {
    const b = br.pts[bi], t = tr.pts[bi];
    paint.push(beam(b.x, cb.yb, b.z, t.x, cb.yt, t.z, 0.078, 0.045, TONE_PAINT));
  }

  // cowl pred čelným sklom + stierače
  const cowlZ = cb.b1 - 0.01;
  paint.push(box(cb.bh * 1.82, 0.026, 0.09, 0, cb.yb - 0.012, cowlZ, TONE_DARK, 0.008, 0));
  for (const sx of [-0.30, 0.30]) {
    paint.push(box(0.30, 0.012, 0.02, sx, cb.yb + 0.004, cowlZ + 0.02, TONE_DARK, 0.004, 0));
  }

  // boky: zrkadlá, kľučky, gumená lišta, švy dverí, prahy
  const zf = cfg.wp[0][1], zr = cfg.wp[2][1];
  const sillLen = Math.abs(zf - zr) - 2 * (cfg.archR + 0.07);
  for (const sx of [-1, 1]) {
    const mz = cfg.mirrorZ, my = cb.yb + 0.02;
    paint.push(beam(sx * (cb.bh - 0.02), my - 0.02, mz + 0.06,
      sx * (cb.bh + 0.075), my, mz, 0.045, 0.035, TONE_DARK));
    paint.push(box(0.10, 0.10, 0.17, sx * (cb.bh + 0.105), my + 0.01, mz - 0.01, TONE_DARK, 0.03, 1));
    for (const z of cfg.handleZ) {
      paint.push(box(0.026, 0.038, 0.14, sx * 0.886, cb.yb - 0.14, z, TONE_CHR, 0.008, 0));
    }
    paint.push(box(0.014, 0.03, 1.55, sx * 0.906, 0.60, -0.05, TONE_DARK, 0.006, 0));
    for (const z of cfg.doorZ) {
      paint.push(beam(sx * 0.888, 0.38, z, sx * 0.901, 0.72, z, 0.012, 0.012, TONE_DARK));
    }
    paint.push(box(0.05, 0.09, sillLen, sx * 0.884, 0.205, (zf + zr) * 0.5, TONE_DARK, 0.02, 0));
  }

  // kolesové podbehy: tmavá priehlbeň (za kolesom) + lakovaný lem blatníka
  for (const w of cfg.wp) {
    const sx = Math.sign(w[0]);
    paint.push(well(sx * 0.907, 0.33, w[1], cfg.archR + 0.012, TONE_DARK));
    paint.push(arch(sx * 0.918, w[1], 0.33, cfg.archR, cfg.archR + 0.055, TONE_PAINT));
  }

  // nárazníky: predný (mriežka, ŠPZ, svetlá) a zadný (kryty, ŠPZ)
  endCap(paint, cfg.front, 1, cfg.head);
  endCap(paint, cfg.rear, -1, cfg.brake);

  // strešné lišty (SUV/dodávka) + anténa
  if (cfg.rails) {
    const rz = (cb.t0 + cb.t1) * 0.5, rl = (cb.t1 - cb.t0) - 0.30;
    for (const sx of [-1, 1]) {
      paint.push(box(0.05, 0.045, rl, sx * 0.66, cb.yt + 0.085, rz, TONE_DARK, 0.02, 1));
    }
  }
  paint.push(cyl(0.38, cb.yt + 0.14, cfg.antennaZ, 0.22, 0.008, 'y', TONE_DARK, 6));

  // koncovka výfuku
  paint.push(cyl(cfg.exhaustX, 0.235, cfg.rear.z + 0.04, 0.13, 0.045, 'z', TONE_CHR, 8));

  // LIP / STREŠNÝ SPOILER: sedan má krátke krídlo na kufri, hatch na hrane
  // strechy. Tenký box + dve nožičky = 6 trojuholníkov, draw call 0.
  if (cfg.spoiler === 'lip') {
    for (const sx of [-1, 1]) {
      paint.push(box(0.05, 0.07, 0.10, sx * 0.52, 0.935, -1.80, TONE_DARK, 0.01, 0));
    }
    paint.push(box(1.30, 0.045, 0.17, 0, 0.975, -1.83, TONE_PAINT, 0.015, 1));
  } else if (cfg.spoiler === 'hatch') {
    paint.push(box(1.02, 0.05, 0.22, 0, cb.yt + 0.035, cb.b0 + 0.10, TONE_PAINT, 0.02, 1));
  }

  return { paint, glass };
}

export const CAR_TYPES = [SEDAN, HATCH, VAN, SUV];

// Sklo kabíny: NIE S.MAT.glass (fasádne sklo je takmer zrkadlo s envMap 1.5 —
// obloha ho vypaluje do biela a kabína vyzerá ako otvorená vaňa). Auto-sklo je
// tmavý, mierne drsný laminát: silueta drží, odraz je rozmazaný a tlmený.
export function makeCarGlassMaterial() {
  // Priesvitné tónované sklo: interiér (sedadlá/volant) je vidieť, ale sklo
  // zostáva tmavé a lesklé. depthWrite=false — sklo nikdy nezakryje vlastnú
  // karosériu; triedenie je per instančný mesh, takže je to lacné a stabilné.
  return new THREE.MeshPhysicalMaterial({
    color: 0x141c26, roughness: 0.16, metalness: 0.0,
    clearcoat: 0.9, clearcoatRoughness: 0.10, envMapIntensity: 0.55,
    transparent: true, opacity: 0.55, depthWrite: false,
  });
}

// distribúcia typov: sedan/hatch drvá, van občas, SUV málo (reálny mix mesta)
const VT_SEQ = [0, 1, 0, 1, 0, 2, 1, 0, 3, 1, 0, 2, 1, 3, 0, 1];
export function nextVt(seq) { return VT_SEQ[seq % VT_SEQ.length]; }

// vyskladá geometriu typu: group0 = lak+tmavé detaily (vertexColors),
// group1 = sklo. Anchor je (0,0,0) v bode, kam kreslí drawCars (y=0.62 nad zemou).
export function buildTypeGeometry(t) {
  const { paint, glass } = buildCar(CAR_TYPES[t]);
  // Skupina skla musí mať rovnaké atribúty ako lak (mergeGeometries ich
  // porovnáva); sklo farbu nepoužíva, ale atribút `color` tam musí byť.
  const pg = fuse(paint);
  const gg = fuse(glass);
  if (!gg.attributes.color) tint(gg, 1);
  const fused = mergeGeometries([pg, gg], true); // 2 groupy
  fused.translate(0, -0.62, 0);
  return fused;
}


