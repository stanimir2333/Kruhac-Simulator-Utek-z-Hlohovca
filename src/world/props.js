// src/world/props.js — MOBILIÁR A DROBNOSTI: viac poly, viac detailu v meste.
//
// Kým doteraz mala scéna len terén, cesty, budovy a stromy, tu chýbalo všetko
// medzi ľuďmi a domami: lavičky, koše, zábradlové stĺpy, hydranty, schránky,
// značky, zastávky, traťové stĺpy s drôtmi, živé ploty, kvetináče, kanály,
// značniky a malé kaplnky pri ceste.
//
// ARCHITEKTÚRA: každý prop je zložený z jednoduchých telies (box, valec,
// kužeľ, guľa), ktoré sa zapisujú do chunkových košov podľa triedy POVRCHU
// (kov / omietka / drevo / listie / sklo / žiarivka). Farba je vo vertex
// colors, materiál určuje len ako sa povrch lesní (kov lesklý, omietka matná).
// Chunky (500 m) sa vypínajú podľa vzdialenosti cez S.CHUNKS (src/world/sky.js),
// takže v diaľke sa nekreslia vôbec.
import * as THREE from 'three';
import { S } from './shared.js';
import { getTerrainHeight } from './height.js';
import { roadDist2, routePose } from './roads.js';
import { vegInBld, vegWet } from './nature.js';
import { NIGHT } from '../fx/night.js';
import { instanceSlot } from './assetLoader.js';

const CHUNK = 500;            // m — veľkosť chunku s propmi
const ROAD_CLEAR = 4.2;       // m od osi inej cesty: na asfalt sa nič nesmie
const ROAD_CLEAR2 = ROAD_CLEAR * ROAD_CLEAR;
const SIDEWALK_Y = 0.16;      // chodník leží o 16 cm nad terénom

// ---------- PALETA ----------
const C_METAL_D = 0x3c4147;   // tmavá oceľ (stĺpy, rámce)
const C_METAL_L = 0x8b9198;   // svetlá oceľ (koše, zábradlá)
const C_WOOD = 0x8a5f34;      // drevo (lavičky, ploty)
// Street View námestie: lavičkové dosky sú tmavo červenohnedé (mahagón),
// nie svetlý dub — len lavičky, ploty ostávajú na C_WOOD.
const C_BENCH = 0x6e3a26;     // dosky lavičky
const C_WOOD_P = 0x6b533a;    // drevo stĺpov
const C_CONCRETE = 0xa8a49b;  // betón
const C_WHITE = 0xdcd7c6;     // vyblednutá biela (značky, značniky)
const C_RED = 0xa32620;       // červená (značniky, hydranty)
const C_GREEN = 0x3f6b30;     // živý plot
const C_FLOWER = 0xc46a8a;    // kvety
const C_LEAF2 = 0x4a7a34;     // listie v kvetináči
// Sódiová výbojka (GTA IV Liberty City): teplé jantárové #ffaa44 — žiarivka
// bola príliš biela a svietidla tak pôsobili ako fluorescenčné trubice.
const C_LAMP = 0xffaa44;      // sodíková výbojka
const C_GLASS = 0x9fb4c0;     // sklo zastávky
const C_AMBER = 0xffa22b;     // semafor: jantárová
const C_GREEN_L = 0x42d85a;   // semafor: zelená

// ---------- JEDNOTKOVÉ TELESÁ ----------
function primOf(g){
  return { p:g.attributes.position.array, n:g.attributes.normal.array,
           u:g.attributes.uv.array, i:g.index.array, v:g.attributes.position.count };
}
const P_BOX = primOf(new THREE.BoxGeometry(1, 1, 1));
const P_CYL6 = primOf(new THREE.CylinderGeometry(0.5, 0.5, 1, 14));
const P_CYL8 = primOf(new THREE.CylinderGeometry(0.5, 0.5, 1, 16));
const P_CONE = primOf(new THREE.ConeGeometry(0.5, 1, 16));
const P_SPH = primOf(new THREE.SphereGeometry(0.5, 14, 10));

// ---------- KOŠE A CHUNKY ----------
const BUCKETS = ['metal', 'matte', 'wood', 'leaf', 'glow', 'glass'];
const chunks = new Map();
let matOf = null;

function chunkFor(x, z){
  const key = Math.floor((x - S.GB.x0)/CHUNK)*1000 + Math.floor((z - S.GB.z0)/CHUNK);
  let c = chunks.get(key);
  if(!c){
    c = { x:0, z:0, r:0, minx:1e9, maxx:-1e9, minz:1e9, maxz:-1e9, b:{} };
    for(let i=0;i<BUCKETS.length;i++) c.b[BUCKETS[i]] = { p:[], n:[], u:[], c:[], i:[], v:0 };
    chunks.set(key, c);
  }
  if(x < c.minx) c.minx = x; if(x > c.maxx) c.maxx = x;
  if(z < c.minz) c.minz = z; if(z > c.maxz) c.maxz = z;
  return c;
}

// ---------- ZÁPIS TELESA DO KOŠA ----------
const _m = new THREE.Matrix4(), _q = new THREE.Quaternion(), _e = new THREE.Euler();
const _p = new THREE.Vector3(), _s = new THREE.Vector3(), _nm = new THREE.Matrix3();

function emit(dst, prim, x, y, z, sx, sy, sz, rx, ry, rz, col, uvs){
  _e.set(rx||0, ry||0, rz||0);
  _q.setFromEuler(_e);
  _p.set(x, y, z);
  _s.set(sx, sy, sz);
  _m.compose(_p, _q, _s);
  _nm.getNormalMatrix(_m);
  const base = dst.v;
  const p = prim.p, n = prim.n, u = prim.u;
  const me = _m.elements, ne = _nm.elements;
  const cr = ((col>>16)&255)/255, cg = ((col>>8)&255)/255, cb = (col&255)/255;
  const su = uvs || 1, sv = uvs || 1;
  for(let i=0;i<prim.v;i++){
    const lx = p[i*3], ly = p[i*3+1], lz = p[i*3+2];
    dst.p.push(me[0]*lx + me[4]*ly + me[8]*lz + me[12],
               me[1]*lx + me[5]*ly + me[9]*lz + me[13],
               me[2]*lx + me[6]*ly + me[10]*lz + me[14]);
    const nx = n[i*3], ny = n[i*3+1], nz = n[i*3+2];
    dst.n.push(ne[0]*nx + ne[3]*ny + ne[6]*nz,
               ne[1]*nx + ne[4]*ny + ne[7]*nz,
               ne[2]*nx + ne[5]*ny + ne[8]*nz);
    dst.u.push(u[i*2]*su, u[i*2+1]*sv);
    dst.c.push(cr, cg, cb);
  }
  for(let k=0;k<prim.i.length;k++) dst.i.push(base + prim.i[k]);
  dst.v += prim.v;
}

// Kontaktný tieň pod propom: tenký tmavý kotúč v matnom koši. Drží nohy
// stĺpov, košov a lavičiek na zemi (bez neho vyzerá prop ako vznášajúci sa
// primitív). Koše sú mergnuté do chunku, takže nestojí ani jeden draw call.
function contact(dst, x, y, z, rx, rz, col){
  emit(dst, P_CYL8, x, y + 0.008, z, rx*2, 0.014, rz*2, 0, 0, 0, col || 0x1e1b16, 1);
}

// Jednotlivé zápisy (svetové súradnice, rotácia okolo Y v radiánoch).
function box(dst, x, y, z, sx, sy, sz, ry, col, uvs){
  emit(dst, P_BOX, x, y, z, sx, sy, sz, 0, ry||0, 0, col, uvs);
}
function cyl(dst, x, y, z, r, h, col, seg, rx, ry){
  emit(dst, seg === 6 ? P_CYL6 : P_CYL8, x, y, z, r*2, h, r*2, rx||0, ry||0, 0, col, 1);
}
function cone(dst, x, y, z, r, h, col, rx, ry){
  emit(dst, P_CONE, x, y, z, r*2, h, r*2, rx||0, ry||0, 0, col, 1);
}
function sph(dst, x, y, z, r, col){
  emit(dst, P_SPH, x, y, z, r*2, r*2, r*2, 0, 0, 0, col, 1);
}
// Drôt (valec) medzi dvoma bodmi — používa sa vlastná orientácia.
function wire(dst, ax, ay, az, bx, by, bz, r, col){
  const dx = bx-ax, dy = by-ay, dz = bz-az;
  const len = Math.sqrt(dx*dx + dy*dy + dz*dz);
  if(len < 0.5) return;
  const q = new THREE.Quaternion().setFromUnitVectors(
    new THREE.Vector3(0, 1, 0), new THREE.Vector3(dx/len, dy/len, dz/len));
  const p = new THREE.Vector3((ax+bx)/2, (ay+by)/2, (az+bz)/2);
  const s = new THREE.Vector3(r*2, len, r*2);
  const m = new THREE.Matrix4().compose(p, q, s);
  emitMat(dst, P_CYL6, m, col);
}
function emitMat(dst, prim, m, col){
  const base = dst.v;
  const p = prim.p, n = prim.n, u = prim.u;
  const me = m.elements;
  const nm = new THREE.Matrix3().getNormalMatrix(m);
  const ne = nm.elements;
  const cr = ((col>>16)&255)/255, cg = ((col>>8)&255)/255, cb = (col&255)/255;
  for(let i=0;i<prim.v;i++){
    const lx = p[i*3], ly = p[i*3+1], lz = p[i*3+2];
    dst.p.push(me[0]*lx + me[4]*ly + me[8]*lz + me[12],
               me[1]*lx + me[5]*ly + me[9]*lz + me[13],
               me[2]*lx + me[6]*ly + me[10]*lz + me[14]);
    const nx = n[i*3], ny = n[i*3+1], nz = n[i*3+2];
    dst.n.push(ne[0]*nx + ne[3]*ny + ne[6]*nz,
               ne[1]*nx + ne[4]*ny + ne[7]*nz,
               ne[2]*nx + ne[5]*ny + ne[8]*nz);
    dst.u.push(u[i*2], u[i*2+1]);
    dst.c.push(cr, cg, cb);
  }
  for(let k=0;k<prim.i.length;k++) dst.i.push(base + prim.i[k]);
  dst.v += prim.v;
}

// Lokálny posun v rámci propu (rotovaný okolo Y).
function lx2(x, z, ox, oz, rot){
  const c = Math.cos(rot), s = Math.sin(rot);
  return [x + ox*c + oz*s, z - ox*s + oz*c];
}

// ---------- KONTROLA MIESTA ----------
const rounds = () => S.osm.rounds || [];
function okSpot(x, z){
  if(vegInBld(x, z)) return false;        // vnútro budovy
  if(vegWet(x, z, 3)) return false;       // breh/koryto rieky
  if(roadDist2(x, z) < ROAD_CLEAR2) return false;  // leží na asfalte inej cesty
  const y = getTerrainHeight(x, z);
  if(y < 0.3) return false;               // koryto
  const R = rounds();
  for(let i=0;i<R.length;i++){
    const dx = x - R[i][0], dz = z - R[i][1], lim = R[i][2] + 3;
    if(dx*dx + dz*dz < lim*lim) return false;   // kruháč
  }
  return true;
}
function okRoadSpot(x, z){
  if(vegInBld(x, z)) return false;
  if(vegWet(x, z, 3)) return false;
  return getTerrainHeight(x, z) > 0.2;
}

// ---------- PRECHÁDZANIE PO CESTE ----------
// Prejde cestu po krokoch a zavolá cb(x, z, ux, uz, nx, nz, k).
// nx/nz je kolmá na smer jazdy (vľavo), k je poradové číslo vzorky.
function walkRoad(R, spacing, cb){
  let rem = spacing * 0.5, k = 0;
  for(let i=1;i<R.n;i++){
    const ax = R.pts[i*2-2], az = R.pts[i*2-1];
    const bx = R.pts[i*2], bz = R.pts[i*2+1];
    const ex = bx-ax, ez = bz-az, L = Math.sqrt(ex*ex + ez*ez);
    if(L < 0.25) continue;
    const ux = ex/L, uz = ez/L, nx = -uz, nz = ux;
    let s = rem;
    while(s < L){
      const t = s/L;
      cb(ax + ex*t, az + ez*t, nx, nz, k++);
      s += spacing;
    }
    rem = s - L;
  }
}

// ---------- PROPY ----------
// Propy stoja na chodníku (terén + 16 cm) len v pásme chodníka; ďalej od
// cesty (záhrady, trávniky, krajnica) ich sadíme priamo na terén — predtým
// všetky plávali 16 cm nad trávou bez pätky. `lift` je explicitná výška pre
// propy, ktoré stoja mimo chodníka aj blízko cesty (zastávka, značniky).
function placeProp(x, z, rot, lift){
  const ch = chunkFor(x, z);
  const y = getTerrainHeight(x, z) +
    (lift !== undefined ? lift : (roadDist2(x, z) < 36 ? SIDEWALK_Y : 0.02));
  return { ch:ch, y:y, rot:rot };
}

// Pouličná lampa: základ, stĺp, rameno nad vozovkou, hlava so sódiovou výbojkou
// (šošovka + kapucňa nad ňou — svetlo ide DOLU na cestu, nie do všetkých strán).
// Poloha hlavy sa zapisuje do lampPools — nočné svetelné škvrny pod lampou.
const lampPools = [];   // { x, z, y } — jeden InstancedMesh v flushChunks

// ---------- 3D MODELOVÝ MOBILIÁR (public/models) ----------
// Lampa, lavička a kôš majú reálny GLB model. Keď je načítaný, ich primitívy
// sa NEzapisujú do chunkových košov — namiesto toho sa zbierajú sem a na konci
// buildProps() z nich vznikne jeden InstancedMesh na model (0 DC navyše).
// Bez modelu (file://) sa použije pôvodná geometria, aby mesto nebolo prázdne.
const modelInst = { streetlamp: [], bench: [], bin: [] };
function hasModel(key){
  return !!(S.MODELS && typeof S.MODELS.has === 'function' && S.MODELS.has(key));
}

// Lampy tras 513 (nature.js buildLampsTrees) si pridávajú škvrny cez tento API —
// obe skupiny sa zlúčia do JEDNEHO InstancedMeshu v flushChunks.
export function addLampPool(x, z, y){
  lampPools.push({ x: x, z: z, y: y });
}
function addLamp(x, z, rot){
  const p = placeProp(x, z, rot);
  // Model lampy má rameno na +Z; otočenie o 180° ho dostane nad vozovku
  // (rovnaký smer, ktorý používa pôvodná geometria a škvrna addLampPool).
  if(hasModel('streetlamp')){
    modelInst.streetlamp.push({ x:x, y:p.y, z:z, rot:rot + Math.PI });
    const arm = lx2(x, z, 0, -2.35, rot); // rameno 1,75 m × mierka 1,44
    addLampPool(arm[0], arm[1], getTerrainHeight(arm[0], arm[1]) + 0.22);
    contact(p.ch.b.matte, x, p.y, z, 0.36, 0.36);
    return;
  }
  const M = p.ch.b.metal, G = p.ch.b.glow;
  cyl(M, x, p.y + 0.28, z, 0.24, 0.56, C_METAL_D, 8);
  cyl(M, x, p.y + 3.05, z, 0.10, 6.10, C_METAL_D, 6);
  const a = lx2(x, z, 0, -0.60, rot);
  box(M, a[0], p.y + 6.02, a[1], 0.10, 0.10, 1.40, rot, C_METAL_D);
  const b = lx2(x, z, 0, -1.55, rot);
  box(M, b[0], p.y + 5.92, b[1], 0.34, 0.14, 0.84, rot, C_METAL_D);
  // kapucňa: užšia doska pod korpusom — smeruje svetlo na vozovku
  box(M, b[0], p.y + 5.86, b[1], 0.30, 0.05, 0.78, rot, C_METAL_D);
  box(G, b[0], p.y + 5.81, b[1], 0.26, 0.05, 0.72, rot, C_LAMP);
  addLampPool(b[0], b[1], getTerrainHeight(b[0], b[1]) + 0.22);
  contact(p.ch.b.matte, x, p.y, z, 0.36, 0.36);
}

// Lavička: drevené sedlo + operadlo, kovové nohy a podpera.
function addBench(x, z, rot){
  const p = placeProp(x, z, rot);
  if(hasModel('bench')){
    modelInst.bench.push({ x:x, y:p.y, z:z, rot:rot + Math.PI });
    contact(p.ch.b.matte, x, p.y, z, 0.95, 0.32);
    return;
  }
  const W = p.ch.b.wood, M = p.ch.b.metal;
  box(W, x, p.y + 0.45, z, 1.70, 0.07, 0.46, rot, C_BENCH, 1.6);
  const bk = lx2(x, z, 0, -0.21, rot);
  box(W, bk[0], p.y + 0.67, bk[1], 1.70, 0.42, 0.07, rot, C_BENCH, 1.6);
  const ar1 = lx2(x, z, 0.80, 0, rot), ar2 = lx2(x, z, -0.80, 0, rot);
  box(W, ar1[0], p.y + 0.62, ar1[1], 0.08, 0.06, 0.46, rot, C_BENCH);
  box(W, ar2[0], p.y + 0.62, ar2[1], 0.08, 0.06, 0.46, rot, C_BENCH);
  const l1 = lx2(x, z, 0.70, 0.17, rot), l2 = lx2(x, z, -0.70, 0.17, rot);
  const l3 = lx2(x, z, 0.70, -0.17, rot), l4 = lx2(x, z, -0.70, -0.17, rot);
  box(M, l1[0], p.y + 0.22, l1[1], 0.07, 0.44, 0.07, rot, C_METAL_D);
  box(M, l2[0], p.y + 0.22, l2[1], 0.07, 0.44, 0.07, rot, C_METAL_D);
  box(M, l3[0], p.y + 0.22, l3[1], 0.07, 0.44, 0.07, rot, C_METAL_D);
  box(M, l4[0], p.y + 0.22, l4[1], 0.07, 0.44, 0.07, rot, C_METAL_D);
  contact(p.ch.b.matte, x, p.y, z, 0.95, 0.32);
}

// Kôš na odpadky: teleso + viko + podstavec.
function addBin(x, z, rot){
  const p = placeProp(x, z, rot);
  if(hasModel('bin')){
    modelInst.bin.push({ x:x, y:p.y, z:z, rot:rot });
    contact(p.ch.b.matte, x, p.y, z, 0.34, 0.34);
    return;
  }
  const M = p.ch.b.metal;
  cyl(M, x, p.y + 0.44, z, 0.28, 0.80, C_METAL_L, 8);
  cyl(M, x, p.y + 0.86, z, 0.31, 0.06, C_METAL_D, 8);
  cyl(M, x, p.y + 0.05, z, 0.22, 0.10, C_METAL_D, 8);
  contact(p.ch.b.matte, x, p.y, z, 0.34, 0.34);
}

// Zábradlový stĺp: rúra + kužeľová viečko + biely pás.
function addBollard(x, z){
  const p = placeProp(x, z, 0);
  const M = p.ch.b.metal, T = p.ch.b.matte;
  cyl(M, x, p.y + 0.44, z, 0.085, 0.88, C_METAL_D, 6);
  cone(M, x, p.y + 0.92, z, 0.09, 0.10, C_METAL_D);
  cyl(T, x, p.y + 0.70, z, 0.088, 0.08, C_WHITE, 6);
  contact(p.ch.b.matte, x, p.y, z, 0.15, 0.15);
}

// Hydrant: teleso, kužeľová strecha a dva bočné vývody.
function addHydrant(x, z, rot){
  const p = placeProp(x, z, rot);
  const M = p.ch.b.metal;
  cyl(M, x, p.y + 0.32, z, 0.12, 0.64, C_RED, 8);
  cone(M, x, p.y + 0.70, z, 0.13, 0.14, C_RED);
  // Vývody smerujú do strán (dlhá osa boxu je lokálne X → pootočí sa s propom).
  const o1 = lx2(x, z, 0.14, 0, rot), o2 = lx2(x, z, -0.14, 0, rot);
  box(M, o1[0], p.y + 0.44, o1[1], 0.18, 0.11, 0.11, rot, C_RED);
  box(M, o2[0], p.y + 0.44, o2[1], 0.18, 0.11, 0.11, rot, C_RED);
  contact(p.ch.b.matte, x, p.y, z, 0.20, 0.20);
}

// Poštová schránka: stĺp + box.
function addMailbox(x, z, rot){
  const p = placeProp(x, z, rot);
  const M = p.ch.b.metal;
  cyl(M, x, p.y + 0.58, z, 0.05, 1.16, C_METAL_D, 6);
  box(M, x, p.y + 1.32, z, 0.30, 0.36, 0.22, rot, C_RED);
  contact(p.ch.b.matte, x, p.y, z, 0.16, 0.16);
}

// Značka: stĺp + tabuľa z atlasu (S.MAT.signFace). Tabule všetkých značiek
// sveta sa na konci zložia do JEDNÉHO meshu, takže atlas nestojí draw call
// navyše oproti starej bielej doske.
const signFaces = [];
function addSign(x, z, rot, type){
  const p = placeProp(x, z, rot);
  const M = p.ch.b.metal;
  cyl(M, x, p.y + 1.15, z, 0.045, 2.30, C_METAL_D, 6);
  signFaces.push({ x:x, y:p.y + 2.10, z:z, rot:rot, type:(type|0) & 15 });
  contact(p.ch.b.matte, x, p.y, z, 0.16, 0.16);
}

// Zastávka: štyri stĺpy, strecha, sklenená zadná stena, lavička.
// Semafor: samostatná hlava, tri optiky a rameno nad okrajom vozovky. Svetlá
// ostávajú v emissive buckete, preto nočná atmosféra nestojí ďalšie draw cally.
function addTrafficSignal(x, z, rot){
  const p = placeProp(x, z, rot);
  const M = p.ch.b.metal, G = p.ch.b.glow;
  cyl(M, x, p.y + 0.16, z, 0.22, 0.32, C_METAL_D, 8);
  cyl(M, x, p.y + 1.92, z, 0.09, 3.52, C_METAL_D, 8);
  const arm = lx2(x, z, 0, -0.42, rot);
  box(M, arm[0], p.y + 3.48, arm[1], 0.10, 0.10, 0.78, rot, C_METAL_D);
  const head = lx2(x, z, 0, -0.82, rot);
  box(M, head[0], p.y + 3.26, head[1], 0.42, 1.12, 0.24, rot, 0x202326);
  const lens = lx2(x, z, 0, -0.95, rot);
  sph(G, lens[0], p.y + 3.58, lens[1], 0.105, C_RED);
  sph(G, lens[0], p.y + 3.27, lens[1], 0.105, C_AMBER);
  sph(G, lens[0], p.y + 2.96, lens[1], 0.105, C_GREEN_L);
  contact(p.ch.b.matte, x, p.y, z, 0.30, 0.30);
}

function addShelter(x, z, rot){
  const p = placeProp(x, z, rot, 0.02);   // vždy na trávniku za chodníkom
  const M = p.ch.b.metal, G = p.ch.b.glass, W = p.ch.b.wood;
  const posts = [[1.85, 0.62], [-1.85, 0.62], [1.85, -0.62], [-1.85, -0.62]];
  for(let i=0;i<posts.length;i++){
    const q = lx2(x, z, posts[i][0], posts[i][1], rot);
    box(M, q[0], p.y + 1.18, q[1], 0.08, 2.36, 0.08, rot, C_METAL_D);
  }
  box(M, x, p.y + 2.42, z, 4.05, 0.09, 1.70, rot, C_METAL_D);
  const bk = lx2(x, z, 0, -0.58, rot);
  box(G, bk[0], p.y + 1.25, bk[1], 3.90, 1.85, 0.05, rot, C_GLASS);
  const sb = lx2(x, z, 0, -0.40, rot);
  box(W, sb[0], p.y + 0.47, sb[1], 2.60, 0.07, 0.36, rot, C_WOOD, 1.6);
  const sp = lx2(x, z, 2.05, 0, rot);
  box(M, sp[0], p.y + 1.70, sp[1], 0.10, 1.20, 0.60, rot, C_METAL_D);
  contact(p.ch.b.matte, x, p.y, z, 2.10, 0.95);
}

// Živý plot: hrča + zvlnený vrchol z gúľ.
function addHedge(x, z, rot){
  const p = placeProp(x, z, rot);
  const L = p.ch.b.leaf;
  box(L, x, p.y + 0.50, z, 2.00, 1.00, 0.85, rot, C_GREEN);
  const q1 = lx2(x, z, 0.62, 0, rot), q2 = lx2(x, z, -0.62, 0, rot);
  sph(L, q1[0], p.y + 1.00, q1[1], 0.40, C_GREEN);
  sph(L, q2[0], p.y + 1.02, q2[1], 0.42, C_GREEN);
  sph(L, x, p.y + 1.05, z, 0.36, C_GREEN);
  contact(p.ch.b.matte, x, p.y, z, 1.10, 0.50);
}

// Kvetináč: betónová štruka + kvety.
function addPlanter(x, z, rot){
  const p = placeProp(x, z, rot);
  const T = p.ch.b.matte, L = p.ch.b.leaf;
  box(T, x, p.y + 0.22, z, 0.95, 0.44, 0.95, rot, C_CONCRETE);
  const q1 = lx2(x, z, 0.22, 0.18, rot), q2 = lx2(x, z, -0.22, -0.18, rot);
  sph(L, q1[0], p.y + 0.58, q1[1], 0.26, C_LEAF2);
  sph(L, q2[0], p.y + 0.58, q2[1], 0.26, C_LEAF2);
  sph(L, x, p.y + 0.56, z, 0.24, C_FLOWER);
  contact(p.ch.b.matte, x, p.y, z, 0.58, 0.58);
}

// Kontajner na separovaný odpad: zelené plastové telo, tmavšie veko,
// nálepka na čele a kolieska. Stojí na chodníku pri budovách.
function addRecycleBin(x, z, rot){
  const p = placeProp(x, z, rot);
  const T = p.ch.b.matte, M = p.ch.b.metal;
  box(T, x, p.y + 0.55, z, 0.72, 1.10, 1.10, rot, 0x2f6b33);
  box(T, x, p.y + 1.13, z, 0.78, 0.10, 1.16, rot, 0x244f28);
  const f = lx2(x, z, 0, -0.57, rot);              // čelo do ulice
  box(T, f[0], p.y + 0.74, f[1], 0.46, 0.30, 0.02, rot, 0xd8d2c0);
  box(T, f[0], p.y + 0.74, f[1], 0.28, 0.11, 0.03, rot, 0x2f6b33);
  box(M, x, p.y + 1.22, z, 0.34, 0.05, 0.08, rot, C_METAL_D);   // držadlo veka
  const w1 = lx2(x, z, 0.27, 0.46, rot), w2 = lx2(x, z, -0.27, 0.46, rot);
  box(M, w1[0], p.y + 0.09, w1[1], 0.10, 0.18, 0.10, rot, 0x151515);
  box(M, w2[0], p.y + 0.09, w2[1], 0.10, 0.18, 0.10, rot, 0x151515);
  contact(T, x, p.y, z, 0.50, 0.66);
}

// Kanal (kanálový poklop) uprostred vozovky.
function addManhole(x, z){
  const ch = chunkFor(x, z);
  const M = ch.b.metal;
  const y = getTerrainHeight(x, z) + 0.15;
  cyl(M, x, y + 0.015, z, 0.36, 0.05, C_METAL_D, 8);
}

// Značnik pri ceste: biely stĺp s červeným pásom.
function addDelineator(x, z){
  const p = placeProp(x, z, 0, 0.02);     // trasa 513 nemá chodník
  const T = p.ch.b.matte;
  box(T, x, p.y + 0.52, z, 0.05, 1.04, 0.05, 0, C_WHITE);
  box(T, x, p.y + 0.80, z, 0.056, 0.16, 0.056, 0, C_RED);
}

// Drobná kaplnka pri ceste: podstavec, otvor, strecha a kríž.
function addShrine(x, z, rot){
  const p = placeProp(x, z, rot);
  const T = p.ch.b.matte;
  box(T, x, p.y + 0.42, z, 0.95, 0.84, 0.70, rot, C_CONCRETE);
  const n = lx2(x, z, 0, 0.34, rot);
  box(T, n[0], p.y + 0.52, n[1], 0.42, 0.48, 0.06, rot, 0x2a2622);
  cone(T, x, p.y + 1.00, z, 0.62, 0.32, C_CONCRETE, 0, rot);
  box(T, x, p.y + 1.30, z, 0.05, 0.28, 0.05, rot, C_METAL_D);
  box(T, x, p.y + 1.34, z, 0.18, 0.05, 0.05, rot, C_METAL_D);
  contact(p.ch.b.matte, x, p.y, z, 0.55, 0.42);
}

// Traťový stĺp: drevený hriadeľ, rameno a izolátory.
// ry = natočenie ramena (dlhá osa ramena je lokálne X).
function addPowerPole(x, z, ry){
  const p = placeProp(x, z, 0);
  const W = p.ch.b.wood, T = p.ch.b.matte;
  cyl(W, x, p.y + 4.30, z, 0.13, 8.60, C_WOOD_P, 6);
  box(T, x, p.y + 8.00, z, 2.10, 0.12, 0.12, ry, C_WHITE);
  const o = [-0.85, -0.30, 0.30, 0.85];
  for(let i=0;i<o.length;i++){
    const q = lx2(x, z, o[i], 0, ry);
    cyl(T, q[0], p.y + 8.16, q[1], 0.05, 0.18, C_WHITE, 6);
  }
  contact(p.ch.b.matte, x, p.y, z, 0.36, 0.36);
}

// ---------- ROZMIEŠŤOVANIE ----------
const cnt = { lamp:0, bench:0, bin:0, bollard:0, hydrant:0, mailbox:0, sign:0,
              traffic:0, shelter:0, hedge:0, planter:0, manhole:0, delin:0, shrine:0, pole:0,
              recycle:0 };
const CAP = { lamp:260, bench:190, bin:120, bollard:555, hydrant:40, mailbox:36,
              sign:300, traffic:90, shelter:14, hedge:150, planter:125, manhole:190, delin:300,
              shrine:10, pole:170, recycle:70 };
const SCALE = S.LOW_END ? 0.45 : 1;   // slabý stroj: menej propov
for(const k in CAP) CAP[k] = Math.max(4, Math.round(CAP[k] * SCALE));

function cap(k){ return cnt[k] < CAP[k]; }

function placeTownProps(rnd){
  for(let li=0; li<S.townRoads.length; li++){
    const R = S.townRoads[li];
    if(R.hw < 2.8) continue;            // chodník existuje od hw 2,8
    const main = R.hw >= 3.2;
    // ---- LÁMY ----
    if(main && cap('lamp')){
      walkRoad(R, 46, function(x, z, nx, nz, k){
        if(!cap('lamp')) return;
        const s = (k % 2) ? 1 : -1;
        const off = R.hw + 2.15;
        const px = x + nx*off*s, pz = z + nz*off*s;
        if(!okSpot(px, pz)) return;
        addLamp(px, pz, Math.atan2(s*nx, s*nz));
        cnt.lamp++;
      });
    }
    // ---- LAVIČKY ----
    if(cap('bench')){
      walkRoad(R, 62, function(x, z, nx, nz, k){
        if(!cap('bench')) return;
        const s = (k % 2) ? 1 : -1;
        const off = R.hw + 1.65;
        const px = x + nx*off*s, pz = z + nz*off*s;
        if(!okSpot(px, pz)) return;
        addBench(px, pz, Math.atan2(-s*nx, -s*nz));
        cnt.bench++;
      });
    }
    // ---- KOŠE ----
    if(cap('bin')){
      walkRoad(R, 105, function(x, z, nx, nz, k){
        if(!cap('bin')) return;
        const s = (k % 2) ? 1 : -1;
        const off = R.hw + 2.0;
        const px = x + nx*off*s, pz = z + nz*off*s;
        if(!okSpot(px, pz)) return;
        addBin(px, pz, Math.atan2(s*nx, s*nz));
        cnt.bin++;
      });
    }
    // ---- ZÁBRADLOVÉ STĺPY (len hlavné ulice) ----
    if(main && cap('bollard')){
      walkRoad(R, 7.5, function(x, z, nx, nz, _k){
        if(!cap('bollard')) return;
        const off = R.hw + 0.95;
        const px = x + nx*off, pz = z + nz*off;
        if(!okSpot(px, pz)) return;
        addBollard(px, pz);
        cnt.bollard++;
      });
    }
    // ---- ZNAČKY ----
    if(cap('sign')){
      walkRoad(R, 36, function(x, z, nx, nz, k){
        if(!cap('sign')) return;
        const s = (k % 2) ? 1 : -1;
        const off = R.hw + 2.3;
        const px = x + nx*off*s, pz = z + nz*off*s;
        if(!okSpot(px, pz)) return;
        addSign(px, pz, Math.atan2(s*nx, s*nz), (k*5 + li) % 8);
        cnt.sign++;
      });
    }
    // ---- HYD RANTY ----
    if(cap('hydrant')){
      walkRoad(R, 210, function(x, z, nx, nz, k){
        if(!cap('hydrant')) return;
        const s = (k % 2) ? 1 : -1;
        const off = R.hw + 2.4;
        const px = x + nx*off*s, pz = z + nz*off*s;
        if(!okSpot(px, pz)) return;
        addHydrant(px, pz, Math.atan2(s*nx, s*nz));
        cnt.hydrant++;
      });
    }
    // ---- SCHRÁNKY ----
    if(cap('mailbox')){
      walkRoad(R, 165, function(x, z, nx, nz, k){
        if(!cap('mailbox')) return;
        const s = (k % 2) ? 1 : -1;
        const off = R.hw + 2.2;
        const px = x + nx*off*s, pz = z + nz*off*s;
        if(!okSpot(px, pz)) return;
        addMailbox(px, pz, Math.atan2(s*nx, s*nz));
        cnt.mailbox++;
      });
    }
    // ---- ZASTÁVKY ----
    if(main && cap('shelter')){
      walkRoad(R, 520, function(x, z, nx, nz, _k){
        if(!cap('shelter')) return;
        const off = R.hw + 3.1;
        const px = x + nx*off, pz = z + nz*off;
        if(!okSpot(px, pz)) return;
        addShelter(px, pz, Math.atan2(-nx, -nz));
        cnt.shelter++;
      });
    }
    // ---- SEPAROVANÝ ODPAD ----
    if(cap('recycle')){
      walkRoad(R, 145, function(x, z, nx, nz, k){
        if(!cap('recycle')) return;
        const s = (k % 2) ? 1 : -1;
        const off = R.hw + 1.9;
        const px = x + nx*off*s, pz = z + nz*off*s;
        if(!okSpot(px, pz)) return;
        addRecycleBin(px, pz, Math.atan2(s*nx, s*nz));
        cnt.recycle++;
      });
    }
    // ---- ŽIVÉ PLOTY ----
    if(main && cap('hedge')){
      walkRoad(R, 74, function(x, z, nx, nz, k){
        if(!cap('hedge')) return;
        const s = (k % 2) ? 1 : -1;
        const off = R.hw + 3.5;
        const px = x + nx*off*s, pz = z + nz*off*s;
        if(!okSpot(px, pz)) return;
        addHedge(px, pz, Math.atan2(0, 1) + (s > 0 ? 0 : Math.PI));
        cnt.hedge++;
      });
    }
    // ---- KVETINÁČE ----
    if(cap('planter')){
      walkRoad(R, 88, function(x, z, nx, nz, k){
        if(!cap('planter')) return;
        const s = (k % 2) ? 1 : -1;
        const off = R.hw + 1.45;
        const px = x + nx*off*s, pz = z + nz*off*s;
        if(!okSpot(px, pz)) return;
        addPlanter(px, pz, Math.atan2(s*nx, s*nz));
        cnt.planter++;
      });
    }
    // ---- KANÁLY (uprostred vozovky) ----
    if(cap('manhole')){
      walkRoad(R, 46, function(x, z, _nx, _nz, _k){
        if(!cap('manhole')) return;
        if(!okRoadSpot(x, z)) return;
        addManhole(x, z);
        cnt.manhole++;
      });
    }
  }
  // ---- KAPLNKY: len pár kusov popri hlavnej trase ----
  placeShrines(rnd);
  placeTrafficSignals();
}

// ---------- NÁMESTIE SV. MICHALA ----------
// Street View: námestie má hustú mobilár — lavičky otáčené k stredu,
// koše, kvetináče a stĺpiky ohraničujúce chodník. Dodatočný rozptyl okolo
// stredu námestia, všetko cez rovnaké okSpot/okRoadSpot testy.
const SQ_X = -1165, SQ_Z = -644, SQ_R = 150;   // herné súradnice námestia
function placeSquareProps(rnd){
  const ang = function(){ return rnd()*Math.PI*2; };
  // Lavičky: ~14 kusov v kruhu 60–140 m od stredu, operadlo von (k stredu sed)
  for(let i=0;i<24 && cap('bench');i++){
    const a = ang(), rr = 60 + rnd()*80;
    const x = SQ_X + Math.cos(a)*rr, z = SQ_Z + Math.sin(a)*rr;
    if(!okSpot(x, z)) continue;
    // sediať smerom do stredu: os -z lavičky (operadlo) musí ukazovať VON
    const dx = x - SQ_X, dz = z - SQ_Z;
    addBench(x, z, Math.atan2(-dx, -dz));
    cnt.bench++;
  }
  // Koše: ~10 kusov blízko lavičkovej ringy
  for(let i=0;i<18 && cap('bin');i++){
    const a = ang(), rr = 65 + rnd()*85;
    const x = SQ_X + Math.cos(a)*rr, z = SQ_Z + Math.sin(a)*rr;
    if(!okSpot(x, z)) continue;
    addBin(x, z, 0);
    cnt.bin++;
  }
  // Kvetináče: ~12 kusov pri vstupoch do námestia (100–145 m)
  for(let i=0;i<20 && cap('planter');i++){
    const a = ang(), rr = 100 + rnd()*45;
    const x = SQ_X + Math.cos(a)*rr, z = SQ_Z + Math.sin(a)*rr;
    if(!okSpot(x, z)) continue;
    addPlanter(x, z, Math.atan2(SQ_X - x, SQ_Z - z));
    cnt.planter++;
  }
  // Stĺpiky: hustejší ring po obvode (SQ_R-5 m) v krokoch ~11 m
  for(let a = 0; a < Math.PI*2; a += 11/(SQ_R - 5)){
    if(!cap('bollard')) break;
    const x = SQ_X + Math.cos(a)*(SQ_R - 5), z = SQ_Z + Math.sin(a)*(SQ_R - 5);
    if(!okSpot(x, z)) continue;
    addBollard(x, z);
    cnt.bollard++;
  }
}

// OSM cesty sa delia presne v uzloch. Zoskupenie ich koncov do 6 m buniek tak
// nájde ozajstné križovatky bez drahého párovania všetkých segmentov.
function placeTrafficSignals(){
  const hubs = new Map();
  for(let ri=0;ri<S.townRoads.length;ri++){
    const R = S.townRoads[ri];
    if(R.hw < 3.2 || R.n < 2) continue;
    for(const end of [0, R.n-1]){
      const x = R.pts[end*2], z = R.pts[end*2+1];
      const key = Math.round(x/6) + ':' + Math.round(z/6);
      let a = hubs.get(key);
      if(!a){ a = []; hubs.set(key, a); }
      a.push({ R:R, end:end, x:x, z:z });
    }
  }
  hubs.forEach((a) => {
    if(a.length < 2 || !cap('traffic')) return;
    const h = a[0], R = h.R;
    const ni = h.end === 0 ? 1 : R.n - 2;
    const dx = R.pts[ni*2] - h.x, dz = R.pts[ni*2+1] - h.z;
    const len = Math.hypot(dx, dz) || 1;
    const nx = -dz / len, nz = dx / len;
    const rot = Math.atan2(-dx, dz);
    for(const side of [-1, 1]){
      if(!cap('traffic')) break;
      const x = h.x + nx * side * (R.hw + 1.8);
      const z = h.z + nz * side * (R.hw + 1.8);
      if(!okSpot(x, z)) continue;
      addTrafficSignal(x, z, rot + (side > 0 ? 0 : Math.PI));
      cnt.traffic++;
    }
  });
}

// Kaplnky na brehu cesty (trasa 513) — slovenská detailka.
function placeShrines(rnd){
  const out = new THREE.Vector3(), h = { v:0 };
  for(let s = 120; s < S.routeLen - 120 && cap('shrine'); s += 420 + rnd()*260){
    routePose(s, out, h, 0);
    const nx = -Math.cos(h.v), nz = Math.sin(h.v);
    const side = rnd() < 0.5 ? 1 : -1;
    const off = S.ROAD_HW + 4.2;
    const px = out.x + nx*off*side, pz = out.z + nz*off*side;
    if(!okSpot(px, pz)) continue;
    if(s > S.bridgeS0 - 60 && s < S.bridgeS1 + 60) continue;
    addShrine(px, pz, Math.atan2(-side*nx, -side*nz));
    cnt.shrine++;
  }
}

// Trasa 513: značniky po ceste + traťové stĺpy s drôtmi.
function placeRouteProps(){
  const out = new THREE.Vector3(), h = { v:0 };
  const poles = [];
  let k = 0;
  for(let s = 20; s < S.routeLen - 20; s += 24){
    routePose(s, out, h, 0);
    const nx = -Math.cos(h.v), nz = Math.sin(h.v);
    const side = (k++ % 2) ? 1 : -1;
    if(cap('delin')){
      const off = S.ROAD_HW + 1.7;
      const px = out.x + nx*off*side, pz = out.z + nz*off*side;
      if(okRoadSpot(px, pz) && roadDist2(px, pz) > 9){
        addDelineator(px, pz);
        cnt.delin++;
      }
    }
  }
  // Traťové stĺpy: len mimo mosta, na jednej strane.
  for(let s = 30; s < S.routeLen - 30; s += 46){
    if(!cap('pole')) break;
    if(s > S.bridgeS0 - 60 && s < S.bridgeS1 + 60) continue;
    routePose(s, out, h, 0);
    const nx = -Math.cos(h.v), nz = Math.sin(h.v);
    const off = S.ROAD_HW + 6.2;
    const px = out.x + nx*off, pz = out.z + nz*off;
    if(!okRoadSpot(px, pz)) continue;
    if(roadDist2(px, pz) < 25) continue;
    const y = getTerrainHeight(px, pz);
    // Rameno stĺpa je kolmé na trasu (teda pozdĺž pričnej osi).
    addPowerPole(px, pz, h.v + Math.PI);
    cnt.pole++;
    poles.push({ x:px, y:y + 8.16, z:pz, dx:nx, dz:nz });
  }
  // Drôty medzi susednými stĺpmi ( previs = vklad).
  for(let i=1;i<poles.length;i++){
    const a = poles[i-1], b = poles[i];
    const dx = b.x-a.x, dz = b.z-a.z;
    const L = Math.sqrt(dx*dx + dz*dz);
    if(L > 62) continue;
    const ch = chunkFor((a.x+b.x)/2, (a.z+b.z)/2);
    const M = ch.b.metal;
    const offs = [-0.85, -0.30, 0.30, 0.85];
    for(let j=0;j<offs.length;j++){
      const o = offs[j];
      const ax = a.x + a.dx*o, az = a.z + a.dz*o;
      const bx = b.x + b.dx*o, bz = b.z + b.dz*o;
      const sag = L * 0.030;
      const mx = (ax+bx)/2, mz = (az+bz)/2, my = (a.y+b.y)/2 - sag;
      wire(M, ax, a.y, az, mx, my, mz, 0.03, C_METAL_D);
      wire(M, mx, my, mz, bx, b.y, bz, 0.03, C_METAL_D);
    }
  }
}

// ---------- NOČNÉ SVETELNÉ ŠKVRNY POD LAMPAMI ----------
// Per-lamp PointLight je zbytočný (260 lámp = 260 svetiel) — namiesto toho jeden
// InstancedMesh s radiálnym gradientom pod každou lampou, additívne zmiešavanie,
// opacity riadená faktorom noci (fx/night.js). Vo dne sa nevykresľuje vôbec
// (opacity 0), takže zamračený daždivý deň ostáva netknutý.
let poolIM = null, poolMat = null;
function buildLampPools(){
  if (!lampPools.length) return;
  const cnv = document.createElement('canvas');
  cnv.width = 128; cnv.height = 128;
  const ctx = cnv.getContext('2d');
  if (ctx) {
    const g2 = ctx.createRadialGradient(64, 64, 4, 64, 64, 64);
    g2.addColorStop(0, 'rgba(255,170,68,0.85)');
    g2.addColorStop(0.45, 'rgba(255,150,50,0.28)');
    g2.addColorStop(1, 'rgba(255,140,40,0)');
    ctx.fillStyle = g2;
    ctx.fillRect(0, 0, 128, 128);
  }
  const tex = new THREE.CanvasTexture(cnv);
  const pg = new THREE.PlaneGeometry(9, 9);
  pg.rotateX(-Math.PI / 2);
  S.DYN_GEO.push(pg);
  poolMat = new THREE.MeshBasicMaterial({
    map: tex, transparent: true, opacity: 0, depthWrite: false,
    blending: THREE.AdditiveBlending, fog: false,
  });
  poolMat.userData.shared = true;
  poolIM = new THREE.InstancedMesh(pg, poolMat, lampPools.length);
  poolIM.frustumCulled = false;
  poolIM.renderOrder = 3;
  const Q = new THREE.Quaternion(), P = new THREE.Vector3(), Sc = new THREE.Vector3(1, 1, 1), M4 = new THREE.Matrix4();
  for (let i = 0; i < lampPools.length; i++) {
    P.set(lampPools[i].x, lampPools[i].y, lampPools[i].z);
    M4.compose(P, Q, Sc);
    poolIM.setMatrixAt(i, M4);
  }
  poolIM.instanceMatrix.needsUpdate = true;
  S.scene.add(poolIM);
}

// Volá sa z main.js ticku — jantárové škvrny len v noci (a pri súmraku dohasínajú).
export function updateLampGlow(){
  if (!poolMat) return;
  const n = NIGHT.value;
  poolMat.opacity = n * 0.5;
  if (poolIM) poolIM.visible = n > 0.02;
}

// ---------- TABULE ZNAČIEK: jeden mesh pre celý svet ----------
// Atlas 4×4 má každú značku v inej bunke, UV bunky nesie geometria, takže
// všetky tabule zdieľajú JEDEN materiál a jeden draw call. Rovina je 0,64 m,
// 3,5 cm pred stĺpom, normála v smere, kam značka hľadí.
function buildSignFaces(){
  const n = signFaces.length;
  if(!n) return;
  const pos = new Float32Array(n*4*3), uv = new Float32Array(n*4*2);
  const idx = new Uint32Array(n*6);
  for(let f=0; f<n; f++){
    const sf = signFaces[f];
    const rx = Math.cos(sf.rot), rz = -Math.sin(sf.rot);   // lokálna +X (vpravo)
    const nx = Math.sin(sf.rot), nz = Math.cos(sf.rot);    // normála tabule
    const hw = 0.32, hh = 0.32;
    const cx = sf.x + nx*0.035, cy = sf.y, cz = sf.z + nz*0.035;
    const px0 = cx - rx*hw, pz0 = cz - rz*hw;
    const px1 = cx + rx*hw, pz1 = cz + rz*hw;
    const o = f*12;
    pos[o]   = px0; pos[o+1]  = cy - hh; pos[o+2]  = pz0;   // dole-ľavo
    pos[o+3] = px1; pos[o+4]  = cy - hh; pos[o+5]  = pz1;   // dole-vpravo
    pos[o+6] = px1; pos[o+7]  = cy + hh; pos[o+8]  = pz1;   // hore-vpravo
    pos[o+9] = px0; pos[o+10] = cy + hh; pos[o+11] = pz0;   // hore-ľavo
    const col = sf.type % 4, row = Math.floor(sf.type/4);
    const iu = 0.25*0.045, iv = 0.25*0.045;
    const u0 = col*0.25 + iu, u1 = (col+1)*0.25 - iu;
    const v0 = 1 - (row+1)*0.25 + iv, v1 = 1 - row*0.25 - iv;
    const q = f*8;
    uv[q]   = u0; uv[q+1] = v0;
    uv[q+2] = u1; uv[q+3] = v0;
    uv[q+4] = u1; uv[q+5] = v1;
    uv[q+6] = u0; uv[q+7] = v1;
    const b = f*4, t = f*6;
    idx[t] = b; idx[t+1] = b+1; idx[t+2] = b+2;
    idx[t+3] = b; idx[t+4] = b+2; idx[t+5] = b+3;
  }
  const g = new THREE.BufferGeometry();
  g.setAttribute('position', new THREE.BufferAttribute(pos, 3));
  g.setAttribute('uv', new THREE.BufferAttribute(uv, 2));
  g.setIndex(new THREE.BufferAttribute(idx, 1));
  g.computeVertexNormals();
  S.DYN_GEO.push(g);
  const m = new THREE.Mesh(g, S.MAT.signFace);
  m.castShadow = false; m.receiveShadow = true;
  S.scene.add(m);
}

// ---------- ZLOŽENIE CHUNKOV ----------
function flushChunks(){
  const poolCnt = lampPools.length;
  buildLampPools();
  lampPools.length = 0; // (rebuild nie je potrebný — buildProps je idempotentný)
  let meshes = 0, tris = 0;
  chunks.forEach(function(c){
    const cx = (c.minx + c.maxx)/2, cz = (c.minz + c.maxz)/2;
    c.x = cx; c.z = cz;
    c.r = Math.sqrt((c.maxx-cx)*(c.maxx-cx) + (c.maxz-cz)*(c.maxz-cz)) + 12;
    const ms = [];
    for(let i=0;i<BUCKETS.length;i++){
      const b = c.b[BUCKETS[i]];
      if(!b.i.length) continue;
      const g = new THREE.BufferGeometry();
      g.setAttribute('position', new THREE.BufferAttribute(new Float32Array(b.p), 3));
      g.setAttribute('normal', new THREE.BufferAttribute(new Float32Array(b.n), 3));
      g.setAttribute('uv', new THREE.BufferAttribute(new Float32Array(b.u), 2));
      g.setAttribute('color', new THREE.BufferAttribute(new Float32Array(b.c), 3));
      g.setIndex(b.i);
      g.computeBoundingSphere();
      S.DYN_GEO.push(g);
      const mat = matOf[BUCKETS[i]];
      const m = new THREE.Mesh(g, mat);
      m.castShadow = (BUCKETS[i] !== 'glow' && BUCKETS[i] !== 'glass');
      m.receiveShadow = true;
      S.scene.add(m);
      ms.push(m);
      meshes++;
      tris += b.i.length / 3;
    }
    if(ms.length) S.CHUNKS.push({ x:c.x, z:c.z, r:c.r, ms:ms, vis:true });
  });
  console.log('[propy] ' + meshes + ' meshov, ' + Math.round(tris) + ' trojuholníkov: ' +
    'lampy ' + cnt.lamp + ' (škvrny ' + poolCnt + '), lavičky ' + cnt.bench + ', koše ' + cnt.bin +
    ', stíly ' + cnt.bollard + ', značky ' + cnt.sign + ', hydranty ' + cnt.hydrant +
    ', schránky ' + cnt.mailbox + ', semafory ' + cnt.traffic + ', zastávky ' + cnt.shelter + ', ploty ' + cnt.hedge +
    ', kvetináče ' + cnt.planter + ', kanály ' + cnt.manhole + ', značniky ' + cnt.delin +
    ', kaplnky ' + cnt.shrine + ', stĺpy ' + cnt.pole + ', separácia ' + cnt.recycle);
}

// ---------- VEREJNÉ API ----------
// Mobiliár z GLB: každý druh = jeden InstancedMesh na diel modelu (lampa má
// telo + sklo, ostatné po jednom) — draw calls nezávisia od počtu kusov.
function buildModelProps(){
  if(!S.MODELS) return;
  let dc = 0, n = 0;
  const keys = ['streetlamp', 'bench', 'bin'];
  for(let i=0;i<keys.length;i++){
    const key = keys[i];
    const list = modelInst[key];
    const slot = S.MODELS.get ? S.MODELS.get(key) : null;
    if(!slot || !list.length) continue;
    const g = instanceSlot(slot, list, { castShadow: true });
    if(!g.children.length) continue;
    S.scene.add(g);
    dc += g.children.length; n += list.length;
  }
  if(n) console.log('[MODELY] mobiliár: ' + n + ' kusov v ' + dc + ' instanciách');
}

export function buildProps(){
  if(chunks.size) return;                 // idempotentné
  matOf = { metal: S.MAT.propMetal, matte: S.MAT.propMatte, wood: S.MAT.propWood,
            leaf: S.MAT.propLeaf, glow: S.MAT.propGlow, glass: S.MAT.propGlass };
  let seed = 771103;
  const rnd = function(){ seed = (Math.imul(seed, 1103515245) + 12345) & 0x7fffffff; return seed / 0x7fffffff; };
  placeTownProps(rnd);
  placeSquareProps(rnd);
  placeRouteProps();
  flushChunks();
  buildModelProps();
  buildSignFaces();
}
