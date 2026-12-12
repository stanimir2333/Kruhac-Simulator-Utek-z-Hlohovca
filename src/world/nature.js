// src/world/nature.js — vegetácia OSM scatter + lampy (verbatim port, js 6428–6686).
import * as THREE from 'three';
import { S } from './shared.js';
import { roadDist2, routePose, mergedBoxes } from './roads.js';
import { getTerrainHeight, dist2ToSamples } from './height.js';
import { gridQuery, GQ_MAX } from './ground.js';
// B31: zváranie vrcholov (PolyhedronGeometry = neindexovaná polievka; bez
// zvárania by každý duplicitný vrchol dostal iné posunutie a koruna by sa roztrhla).
// crownC/coniferV sa skladajú z viac geometrií — mergeGeometries ich spája.
import { mergeVertices, mergeGeometries } from 'three/addons/utils/BufferGeometryUtils.js';
// Škvrny pod lampami (zdieľaný InstancedMesh v props.js — nula draw callov navyše).
import { addLampPool } from './props.js';
// Zimná pokrývka: shader patch zdieľaný s padajúcim snehom.
import { applySnowCover } from './snow.js';
// ---------- VEGETÁCIA: OSM scatter + THREE.InstancedMesh (LEN v init) ----------
// Body stromov nie sú v tomto module, ale v `S.osm.trees` (public/data/
// osmExtra.json) — generuje ich `python3 tools/gen_osm_extra.py` z nového OSM
// exportu (~/Downloads/map(3).osm). Predtým tu bol 125 kB literál na jednom
// riadku BEZ generátora, takže sa nedal znovu vyrobiť, len opraviť.
// Triedy (náhodný rozptyl vo vnútri OSM polygónov, seed 20260927):
//   A listnáč (parky/lesy/lúky) · B ihličnan (lesy) · C ker (lúky/kroviny
//   pri Váhu) · AVE aleje popri uliciach · T SKUTOČNE zmapované stromy
//   (`natural=tree`) — väčšie, ide o Platanusy na námestiach, ktoré boli
//   dovtedy v mape úplne nezobrazené.
// Render: 4 varianty (kmeň+ikosahedrón / kmeň+3-patrový kužeľ / sploštená sféra)
// + crownC pre lampové stromy (organická guľa, pozri mergedBoxes v roads.js),
// matný PBR (roughness 0.9+), 4 odtiene zelenej + 3 olivové cez instanceColor.
// Jeden InstancedMesh per typ per 250 m chunk (max 4/chunk), tiene + culling.
export function vegBuildWater(){
  S.VEGW.map = new Map();
  const wl = S.osm.water;
  for(let i=0;i<wl.length;i++){
    const L = wl[i], hw = L[0];
    for(let k=1;k<L.length;k+=4){
      const x = L[k], z = L[k+1];
      const key = (Math.floor((x-S.GB.x0)/20)+500)*1000 + (Math.floor((z-S.GB.z0)/20)+500);
      let a = S.VEGW.map.get(key);
      if(!a){ a = []; S.VEGW.map.set(key, a); }
      a.push(x, z, hw);
    }
  }
}
export function vegWet(x, z, pad){
  const cx = Math.floor((x-S.GB.x0)/20), cz = Math.floor((z-S.GB.z0)/20);
  for(let ax=-1;ax<=1;ax++){ for(let az=-1;az<=1;az++){
    const a = S.VEGW.map.get((cx+ax+500)*1000 + (cz+az+500));
    if(!a) continue;
    for(let s=0;s<a.length;s+=3){
      const dx = x-a[s], dz = z-a[s+1], lim = a[s+2]+pad;
      if(dx*dx+dz*dz < lim*lim) return true;
    }
  }}
  return false;
}
// Vlastný buffer pre vegetáciu — vegInBld je Init-only a nesmie zdieľať
// výstupný buffer s kolíziami hráča (pozri gridQuery).
const VEG_GQ = new Int32Array(GQ_MAX);

// bod v budove: hrubý kruh + presný footprint (BF) s 1.5 m ochranou kmeňa
export function vegInBld(x, z){
  const n = gridQuery(S.BGRID, x, z, 2, VEG_GQ);
  for(let i=0;i<n;i++){
    const b = VEG_GQ[i];
    const dx = x-S.BX.x[b], dz = z-S.BX.z[b];
    const rr = S.BX.hw[b]+S.BX.hl[b]+2;
    if(dx*dx+dz*dz > rr*rr) continue;
    const o = S.BF.o[b], nn = S.BF.n[b];
    let ins = false;
    for(let e=0,j=nn-1;e<nn;j=e++){
      const xi = S.BF.p[o+e*2], zi = S.BF.p[o+e*2+1];
      const xj = S.BF.p[o+j*2], zj = S.BF.p[o+j*2+1];
      if(((zi > z) !== (zj > z)) && (x < (xj-xi)*(z-zi)/(zj-zi)+xi)) ins = !ins;
    }
    if(ins) return true;
    for(let e=0;e<nn;e++){
      const ne = (e+1)%nn;
      const ax = S.BF.p[o+e*2], az = S.BF.p[o+e*2+1];
      const ex = S.BF.p[o+ne*2]-ax, ez = S.BF.p[o+ne*2+1]-az;
      const L2 = ex*ex+ez*ez || 1;
      let t = ((x-ax)*ex+(z-az)*ez)/L2;
      if(t<0)t=0; else if(t>1)t=1;
      const qx = x-(ax+ex*t), qz = z-(az+ez*t);
      if(qx*qx+qz*qz < 2.25) return true;
    }
  }
  return false;
}
// Vietor v korunách: čisto vertex shader, žiadna CPU práca za snímok. Fáza sa
// berie z pozície inštancie (instanceMatrix[3]), takže sa susedné stromy nekývu
// synchrónne. Amplitúda rastie s výškou vrcholu — kmeň (y≈0) stojí, koruna sa
// ohne. Bez `scale` je posun v lokálnych metroch geometrie, takže ho inštancia
// ešte prenásobí svojou mierkou; veľký strom sa teda ohne viac, čo je správne.
// customProgramCacheKey drží program oddelený od iných MeshStandardMaterial
// (inak by three zdieľal shader s neupraveným materiálom a vietor by zmizol).
function windSway(mat, amp, h0, h1){
  const key = 'veg-wind-' + amp.toFixed(3);
  const ampZ = (amp * 0.6).toFixed(4);
  mat.onBeforeCompile = function(sh){
    // rovnaký objekt uniformy pre všetky materiály → tick mení jednu hodnotu
    sh.uniforms.uWind = S.UNI.time;
    sh.vertexShader = sh.vertexShader
      .replace('#include <common>', '#include <common>\nuniform float uWind;')
      .replace('#include <begin_vertex>', [
        '#include <begin_vertex>',
        '#ifdef USE_INSTANCING',
        '  vec2 wIP = vec2(instanceMatrix[3][0], instanceMatrix[3][2]);',
        '#else',
        '  vec2 wIP = vec2(0.0);',
        '#endif',
        '  float wPh = wIP.x * 0.17 + wIP.y * 0.23;',
        '  float wK = smoothstep(' + h0.toFixed(2) + ', ' + h1.toFixed(2) + ', transformed.y);',
        '  transformed.x += sin(uWind * 1.35 + wPh) * wK * ' + amp.toFixed(4) + ';',
        '  transformed.z += sin(uWind * 0.91 + wPh * 1.7) * wK * ' + ampZ + ';',
      ].join('\n'));
  };
  mat.customProgramCacheKey = function(){ return key; };
}

// ---------- TVARY VEGETÁCIE — geometrie a materiály (raz pri boote) ----------
// Idempotentné: buildVegInstanced ho volá pri každom štarte, takže funkcia
// nesmie vytvárať geometriu dvakrát (duplicitné DYN_GEO + nový materiál).
// crownC je „organická korunka" pre lampové stromy: guľa so sploštenou
// spodnou polovicou, dvojoktávovým šumom a náklonom — GEO.cone pre lampové
// stromy nahradila práve táto koruna.
function lumpyCrown(src, amt){
  // Zváranie vyžaduje odstránenie oboch atribútov: rozdielne uv/normal na
  // rovnakej pozícii by mergeVertices nevysvaroval (tvrdé fasety na listí).
  src.deleteAttribute('normal'); src.deleteAttribute('uv');
  const g = mergeVertices(src, 1e-4);
  const pos = g.attributes.position;
  for(let i=0;i<pos.count;i++){
    const x = pos.getX(i), y = pos.getY(i), z = pos.getZ(i);
    // Multi-octave organic noise for denser, GTA IV style lumpy foliage
    const h = Math.sin(x*2.7)*Math.sin(y*3.1+0.7)*Math.sin(z*2.3+1.3)
            + 0.4*Math.sin(x*5.1+0.5)*Math.sin(z*4.7+2.1);
    const f = 1 + h*amt;
    // Slight dome flattening at the bottom
    const yScaled = y < 0 ? y * 0.75 : y;
    pos.setXYZ(i, x*f, yScaled*f, z*f);
  }
  g.computeVertexNormals();
  return g;
}
function clusteredCrown(lobes, detail, amt){
  const parts = [];
  for(let i=0;i<lobes.length;i++){
    const l = lobes[i];
    const g = lumpyCrown(new THREE.IcosahedronGeometry(l[0], detail), amt);
    g.translate(l[1], l[2], l[3]);
    parts.push(g);
  }
  const merged = mergeGeometries(parts);
  for(let i=0;i<parts.length;i++) parts[i].dispose();
  return merged;
}

export function ensureVegShapes(){
  if(S.GEO.trunkV) return;   // idempotentné: geometrie sa vytvoria len raz
  const crownDetail = S.LOW_END ? 1 : 2;
  const canopyDetail = S.LOW_END ? 0 : 1;
  const trunkMain = new THREE.CylinderGeometry(0.18, 0.30, 2.7, 12);
  trunkMain.translate(0, 1.45, 0);
  const trunkRoot = new THREE.CylinderGeometry(0.30, 0.52, 0.55, 12);
  trunkRoot.translate(0, 0.22, 0);
  // B32: tri konáre pod korunou — holý kmeň s guľou navrchu vyzeral ako
  // lízanka. Konáre sú súčasťou tej istej inštancovanej geometrie (0 DC navyše)
  // a pod korunou vytvoria prirodzené rozvetvenie, ktoré je vidieť zblízka.
  const trunkParts = [trunkMain, trunkRoot];
  for (let b = 0; b < 3; b++) {
    const br = new THREE.CylinderGeometry(0.055, 0.13, 1.55, 7);
    br.translate(0, 0.775, 0);
    br.rotateZ(0.62 + b * 0.06);
    br.rotateY(b * Math.PI * 2 / 3 + 0.4);
    br.translate(0, 2.05, 0);
    trunkParts.push(br);
  }
  S.GEO.trunkV = mergeGeometries(trunkParts);
  for (const g of trunkParts) g.dispose();
  // GTA IV Aesthetic: Multi-layer deciduous canopy (outer shell + inner core layers)
  const deciduousLobes = [
    // Outer dome envelope
    [1.35, 0.0, 3.75, 0.0],    // Center top dome
    [0.95, -0.85, 3.35, 0.15], // Left outer lobe
    [0.95, 0.85, 3.45, -0.15], // Right outer lobe
    [0.90, 0.0, 3.40, 0.85],   // Front outer lobe
    [0.90, 0.0, 3.45, -0.85],  // Back outer lobe
    [0.78, 0.55, 3.75, 0.55],  // Upper diagonal filler
    [0.78, -0.55, 3.70, -0.50],// Upper diagonal filler
    // Inner core volume (dense interior for shadow depth & fullness)
    [0.80, 0.0, 2.95, 0.0],    // Central core lower
    [0.65, -0.45, 3.05, 0.25], // Inner left
    [0.65, 0.45, 3.00, -0.25], // Inner right
    [0.55, 0.0, 2.65, 0.0]     // Lower core to avoid hollow bottom
  ];
  S.GEO.crownV = clusteredCrown(deciduousLobes, canopyDetail, 0.34);
  // Ihličnan = 4 nad sebou posunuté kužeľové patra s jemným zvlnením obvodu.
  const tiers = [[1.8, 1.9, 1.4], [1.4, 1.7, 2.8], [1.0, 1.5, 4.0], [0.6, 1.2, 5.1]];
  const coneParts = [];
  for(let t=0;t<tiers.length;t++){
    const tg = new THREE.ConeGeometry(tiers[t][0], tiers[t][1], S.LOW_END ? 10 : 16);
    const pos = tg.attributes.position;
    for(let i=0;i<pos.count;i++){
      const x = pos.getX(i), y = pos.getY(i), z = pos.getZ(i);
      const radius = Math.hypot(x, z);
      if(radius < 1e-5) continue;
      const angle = Math.atan2(z, x);
      const lower = 1 - (y + tiers[t][1]/2) / tiers[t][1];
      const ripple = 1 + (Math.sin(angle*6 + t*1.7)*0.07 + Math.cos(angle*3 - t)*0.03)*lower;
      pos.setXYZ(i, x*ripple, y, z*ripple);
    }
    pos.needsUpdate = true;
    tg.computeVertexNormals();
    tg.translate(0, tiers[t][2] + tiers[t][1]/2, 0);
    coneParts.push(tg);
  }
  S.GEO.coniferV = mergeGeometries(coneParts);
  const bushDetail = S.LOW_END ? 0 : 1;
  S.GEO.bushV = clusteredCrown([
    [0.65, 0, 0.75, 0], [0.52, 0.50, 0.60, 0.08],
    [0.52, -0.44, 0.58, 0.38], [0.48, -0.10, 0.54, -0.55],
    [0.40, 0.25, 0.50, -0.30], [0.40, -0.25, 0.50, 0.30]
  ], bushDetail, 0.38);
  // crownC pre lampové stromy: guľa r=1 (bez posunutia), spodok sploštený,
  // náklon vrcholov + 2 oktávy šumu. mergedBoxes vyžaduje uv (aj keď materiál
  // bez mapy ho nepoužíva): po zváraní bez uv (dokonalé zvar) doplním triviálny
  // UV z pozícií, aby pole atribútov zodpovedalo počtu zváraných vrcholov.
  const ccRaw = new THREE.IcosahedronGeometry(1.0, crownDetail);
  ccRaw.deleteAttribute('normal'); ccRaw.deleteAttribute('uv');
  const cc = mergeVertices(ccRaw, 1e-4);
  const cp = cc.attributes.position;
  for(let i=0;i<cp.count;i++){
    let x = cp.getX(i), y = cp.getY(i), z = cp.getZ(i);
    if(y < 0) y *= 0.55;  // spodná časť gule plochšia — nevisí pod základ koruny
    const h = Math.sin(x*2.7)*Math.sin(y*3.1+0.7)*Math.sin(z*2.3+1.3)
            + 0.5*Math.sin(x*5.3+1.1)*Math.sin(z*4.9+2.3);
    const f = 1 + h*0.26;
    cp.setXYZ(i, x*f + y*0.10, y*f, z*f);  // náklon koruny (x += y*k)
  }
  cc.computeVertexNormals();
  // triviálne UV z pozícií (materiál bez mapy, ale pole musí existovať)
  const cuv = new Float32Array(cp.count*2);
  for(let i=0;i<cp.count;i++){ cuv[i*2] = cp.getX(i)*0.5+0.5; cuv[i*2+1] = cp.getY(i)*0.5+0.5; }
  cc.setAttribute('uv', new THREE.BufferAttribute(cuv, 2));
  S.GEO.crownC = cc;
  // ---------- REÁLNY MODEL STROMU (public/models/tree.glb) ----------
  // Primitívne tvary (valcový kmeň + 11 ikosaedrálnych lalokov) nahradí model
  // z GLB. Diely si držia vlastné relatívne pozície, takže inštancia s jednou
  // maticou sedí na obe časti — kmeň aj koruna rastú z toho istého bodu.
  const treeSlot = S.MODELS && S.MODELS.get ? S.MODELS.get('tree') : null;
  let leafMatModel = null, trunkMatModel = null;
  if(treeSlot && treeSlot.parts && treeSlot.parts.length){
    const leaves = treeSlot.leaf || treeSlot.parts[0];
    const trunk = treeSlot.trunk || treeSlot.parts.find(function(p){ return p !== leaves; }) || leaves;
    S.GEO.crownV = leaves.geometry;
    S.GEO.trunkV = trunk.geometry;
    leafMatModel = leaves.material;
    trunkMatModel = trunk.material;
    // crownC (lampové stromy, zámocký les): z modelu spravím jednotkovú korunu
    // (stred v 0, polomer 1), lebo tie zoznamy ju škálujú v metroch.
    const ccM = leaves.geometry.clone();
    ccM.computeBoundingBox();
    const b = ccM.boundingBox;
    const c = b.getCenter(new THREE.Vector3());
    const sz = b.getSize(new THREE.Vector3());
    const k = 2 / Math.max(sz.x, sz.y, sz.z, 1e-6);
    ccM.applyMatrix4(new THREE.Matrix4().makeScale(k, k, k).multiply(new THREE.Matrix4().makeTranslation(-c.x, -c.y, -c.z)));
    ccM.computeBoundingSphere();
    S.GEO.crownC = ccM;
  }
  S.DYN_GEO.push(S.GEO.trunkV, S.GEO.crownV, S.GEO.crownC, S.GEO.coniferV, S.GEO.bushV);
  // Brezy sa nezapisujú do chunkov — jeden celosvetový InstancedMesh (kmeň
  // + koruna) = len 2 draw call navyše, žiadna duplikácia geometrie.
  if(!S.GEO.trunkBirchV){
    S.GEO.trunkBirchV = S.GEO.trunkV;
    S.DYN_GEO.push(S.GEO.trunkBirchV);
  }
  // kmeny stromov vo svete sú 3953 inštancií GEO.trunkV (CylinderGeometry, UV 0..1)
  S.MAT.vegTrunk = trunkMatModel || new THREE.MeshStandardMaterial({ map: S.TEX.wood, normalMap: S.TEX.woodN, normalScale: new THREE.Vector2(0.7, 0.7), color: 0xc8b49c, roughness: 0.92, metalness: 0.02 });
  if(trunkMatModel){ trunkMatModel.roughness = 0.92; trunkMatModel.envMapIntensity = 0.22; }
  // Breza: svetlý kmeň (ten istý kôrový map, biely tint) — Street View:
  // pri panelových kolóniách rastú brezy, hnedý kmeň by ich zabíjal.
  S.MAT.vegTrunkBirch = new THREE.MeshStandardMaterial({ map: S.TEX.wood, normalMap: S.TEX.woodN, normalScale: new THREE.Vector2(0.7, 0.7), color: 0xe8e2d6, roughness: 0.88, metalness: 0.02 });
  S.MAT.vegCrown = leafMatModel || new THREE.MeshStandardMaterial({ color: 0xffffff, roughness: 0.85, metalness: 0.0, envMapIntensity: 0.35 });
  if(leafMatModel){ leafMatModel.roughness = 0.88; leafMatModel.metalness = 0.0; leafMatModel.envMapIntensity = 0.28; }
  S.MAT.vegConifer = new THREE.MeshStandardMaterial({ color: 0xffffff, roughness: 0.87, metalness: 0.0, envMapIntensity: 0.30 });
  S.MAT.vegBush = new THREE.MeshStandardMaterial({ color: 0xffffff, roughness: 0.90, metalness: 0.0, envMapIntensity: 0.35 });
  // Vietor: koruny sa jemne kývu (vrchol viac než kmeň) — rozsah výšok je
  // spodok a vrchol geometrie, aby sa neohýbal aj kmeň pod korunou.
  // Rozsah výšok = spodok/vrch koruny; model stromu je vyšší (6,5 m) než
  // bývalá procedurálna koruna, takže sa hýbe celá od 2,3 m nahor.
  windSway(S.MAT.vegCrown, 0.075, leafMatModel ? 2.3 : 1.6, leafMatModel ? 6.4 : 5.4);
  windSway(S.MAT.vegConifer, 0.055, 1.2, 5.6);
  windSway(S.MAT.vegBush, 0.050, 0.0, 1.4);
  // ZIMNÁ POKRÝVKA: koruny, ihličnany, kry, tráva, záhony, parkové trávniky
  // aj zeleň z lampových stromov. Sneh je len na plochách otočených hore,
  // takže spodok korún ostáva zelený a stromy nestratia tvar.
  applySnowCover(S.MAT.vegCrown, 0.88);
  applySnowCover(S.MAT.vegConifer, 0.88);
  applySnowCover(S.MAT.vegBush, 0.92);
  // tráva sa patchuje až v buildGrassTufts po windSway (inak by vietor
  // prepísal onBeforeCompile a sneh by zmizol)
  applySnowCover(S.MAT.shrubs, 0.85, 'card');
  applySnowCover(S.MAT.leaf, 0.85);
  applySnowCover(S.MAT.leafDark, 0.82);
  applySnowCover(S.MAT.propLeaf, 0.85);
  applySnowCover(S.MAT.park, 0.92);
  applySnowCover(S.MAT.island, 0.92);
}

export function buildVegInstanced(){
  vegBuildWater();
  ensureVegShapes();
  S.VEG_TREES.length = 0;   // zoznam listnatých stromov pre padajúce listy
  let seed = 770031;
  function rnd(){ seed = (seed*1103515245 + 12345) & 0x7fffffff; return seed/0x7fffffff; }
  const rounds = S.osm.rounds;
  const cells = new Map();
  function cellFor(x, z){
    const key = Math.floor((x-S.GB.x0)/250)*1000 + Math.floor((z-S.GB.z0)/250);
    let ch = cells.get(key);
    if(!ch){ ch = { tr:[], a:[], b:[], c:[], cx:0, cz:0, n:0 }; cells.set(key, ch); }
    return ch;
  }
  let skipRoad = 0, skipBld = 0, skipWet = 0, skipLow = 0, kept = 0;
  const birches = [];          // celosvetový zoznam brez (kmeň + koruna)
  function tryTree(x, z, v, avenue){
    const rd = roadDist2(x, z);
    if(avenue){ if(rd < 26 || rd > 140){ skipRoad++; return; } } // alej drží 5.1–11.8 m od vozovky
    // zmapovaný strom je na svoje miesto OSM precízne (často 4 m od chodníka),
    // takže mu minimum 5,5 m od vozovky nerobíme — inak by zmizol v meste
    else if(rd < 30 && v !== 3){ skipRoad++; return; } // min. 5.5 m od ciest (aj poľných)
    // Street View: korunky siahajú až nad breh Váhu — pas 9 → 7 m
    if(vegWet(x, z, 7)){ skipWet++; return; }
    if(vegInBld(x, z)){ skipBld++; return; }
    for(let r=0;r<rounds.length;r++){
      const dx = x-rounds[r][0], dz = z-rounds[r][1], lim = rounds[r][2]+3;
      if(dx*dx+dz*dz < lim*lim) return;
    }
    if(!avenue && S.ROUTE_SUB && dist2ToSamples(x, z, S.ROUTE_SUB) < 60){ skipRoad++; return; }
    const y = getTerrainHeight(x, z);
    if(y < -0.5){ skipLow++; return; } // korýtá vôd bez stromov
    const ch = cellFor(x, z);
    // zmapovaný strom (natural=tree) je väčší a širší než náhodný rozptyl
    const sc = v === 3 ? 1.35+rnd()*0.55 : 0.8+rnd()*0.5;
    const rx = 0.85 + rnd()*0.32; // X width scale variation
    const ry = 0.8 + rnd()*0.38;  // Y height scale variation
    const rz = 0.85 + rnd()*0.32; // Z depth scale variation
    const it = { x:x, y:y-0.25, z:z, s:sc, sx:sc * rx, sy:sc * ry, sz:sc * rz, rot:rnd()*6.2832, ci:(rnd()*4)|0 };
    // Breza: ~10 % ne-alejových listnáčov (Street View: pri panelákmach).
    // Kmeň aj koruna idú do vlastného celosvetového meshu (biele kmeny,
    // svetlá koruna) — žiadny nový draw call na chunk, iba 2 na celý svet.
    const birch = (v === 0 && !avenue && rnd() < 0.10);
    if(birch) birches.push(it);
    if(v === 2){ ch.c.push(it); }
    else {
      if(!birch) ch.tr.push(it);
      if(v === 1) ch.b.push(it);
      else if(!birch) ch.a.push(it);   // breza má vlastný svetový mesh
    }
    // LISTNATÉ STROMY (v 0 = listnáč/alej, v 3 = zmapovaný strom) idú do zoznamu
    // pre padajúce listy (src/world/leaves.js). Ide o TEN ISTÝ objekt, ktorý
    // nesie inštanciu — snapVegetationToTerrain() mu prepíše y, takže list
    // padá z aktuálnej koruny a nie zo starej výšky.
    if(v === 0 || v === 3) S.VEG_TREES.push(it);
    ch.cx += x; ch.cz += z; ch.n++;
    kept++;
    return true;
  }
  const step = S.LOW_END ? 2 : 1; // mobil/raspberry: polovičná hustota
  const TD = S.osm.trees || { A:[], B:[], C:[], AVE:[], T:[] };
  if(!S.osm.trees) console.warn('[VEG] S.osm.trees chýba — bez stromov (python3 tools/gen_osm_extra.py)');
  const VA = TD.A, VB = TD.B, VC = TD.C, VV = TD.AVE, VT = TD.T;
  for(let i=0;i<VA.length;i+=step) tryTree(VA[i][0], VA[i][1], 0, false);
  for(let i=0;i<VB.length;i+=step) tryTree(VB[i][0], VB[i][1], 1, false);
  for(let i=0;i<VC.length;i+=step) tryTree(VC[i][0], VC[i][1], 2, false);
  for(let i=0;i<VV.length;i+=step) tryTree(VV[i][0], VV[i][1], 0, true);
  for(let i=0;i<VT.length;i++) tryTree(VT[i][0], VT[i][1], 3, false); // zmapované
  // ---------- STROMY POŽDĽA ŽELEZNIČNEJ TRATE ----------
  // Satelit: pozdĺž trate rastie kompaktný pás korún, v mape zatiaľ prázdny.
  // Rozptyl po oboch stranách koľajiska, 7–10 m od osi, s rovnakými
  // odmietacími testami (cesta, budova, voda) ako OSM stromy. Strop 700 kusov
  // — trate sú dlhé, ale bez kejoty na počte draw callov (idú do chunkov).
  const railCap = 700;
  let railKept = 0;
  const rl = S.osm.rails || [];
  for(let ri=0;ri<rl.length && railKept < railCap;ri++){
    const P = rl[ri];
    for(let k=0;k<P.length-2;k+=2){
      const ax = P[k], az = P[k+1], bx = P[k+2], bz = P[k+3];
      const ex = bx-ax, ez = bz-az, L = Math.hypot(ex, ez);
      if(L < 0.3) continue;
      const ux = ex/L, uz = ez/L, nx = -uz, nz = ux;
      const st = 16 + rnd()*6;             // krok medzi stromami pozdža trate
      for(let s = rnd()*st; s < L && railKept < railCap; s += st){
        const side = rnd() < 0.5 ? 1 : -1;
        const off = (7 + rnd()*3) * side;
        if(tryTree(ax + ex*(s/L) + nx*off, az + ez*(s/L) + nz*off, 0, false)) railKept++;
      }
    }
  }
  const M = new THREE.Matrix4(), Q = new THREE.Quaternion(),
        P = new THREE.Vector3(), SV = new THREE.Vector3(),
        E = new THREE.Euler(), CC = new THREE.Color();
  cells.forEach(function(ch){
    const cx = ch.cx/ch.n, cz = ch.cz/ch.n;
    let r = 0;
    const lists = [ch.tr, ch.a, ch.b, ch.c];
    for(let li=0;li<lists.length;li++){
      const L = lists[li];
      for(let i=0;i<L.length;i++){
        const d = Math.sqrt((L[i].x-cx)*(L[i].x-cx)+(L[i].z-cz)*(L[i].z-cz))+8;
        if(d > r) r = d;
      }
    }
    const parts = [];
    function makeIM(geo, mat, list, colors, bush){
      const m = new THREE.InstancedMesh(geo, mat, list.length);
      for(let i=0;i<list.length;i++){
        const t = list[i];
        E.set(0, t.rot, 0); Q.setFromEuler(E);
        P.set(t.x, t.y, t.z);
        if(bush) SV.set(t.s*1.2, t.s*0.7*t.sy, t.s*1.2);
        else if(t.sx !== undefined) SV.set(t.sx, t.sy, t.sz);
        else SV.set(t.s, t.s*t.sy, t.s);
        M.compose(P, Q, SV);
        m.setMatrixAt(i, M);
        if(colors){ CC.setHex(colors[t.ci % colors.length]); m.setColorAt(i, CC); }
      }
      m.userData.veg = { list:list, bush:bush };
      m.instanceMatrix.needsUpdate = true;
      if(m.instanceColor) m.instanceColor.needsUpdate = true;
      m.castShadow = true; m.receiveShadow = true; // tiene na terén aj zástavbu
      if(m.computeBoundingSphere) m.computeBoundingSphere(); // presný frustum culling inštancií
      m.updateMatrix(); m.matrixAutoUpdate = false;
      S.scene.add(m); S.DYN_IM.push(m);
      parts.push(m);
    }
    if(ch.tr.length) makeIM(S.GEO.trunkV, S.MAT.vegTrunk, ch.tr, null, false);
    if(ch.a.length) makeIM(S.GEO.crownV, S.MAT.vegCrown, ch.a, S.VEG_GREENS, false);
    // brezy sú v celosvetovom meshe nižšie (biely kmeň + svetlá koruna),
    // do chunkových zoznamov zámerne nepatria
    if(ch.b.length) makeIM(S.GEO.coniferV, S.MAT.vegConifer, ch.b, S.VEG_GREENS, false);
    if(ch.c.length) makeIM(S.GEO.bushV, S.MAT.vegBush, ch.c, S.VEG_OLIVE, true);
    S.CHUNKS.push({ x:cx, z:cz, r:r, ms:parts, vis:true }); // distance culling (2 Hz) ako budovy
  });
  // ---------- BREZY: jeden celosvetový InstancedMesh (kmeň + koruna) ----------
  if(birches.length){
    const MM = new THREE.Matrix4(), QQ2 = new THREE.Quaternion(),
          PP2 = new THREE.Vector3(), SV2 = new THREE.Vector3(),
          EE2 = new THREE.Euler(), CC2 = new THREE.Color();
    const trunkIM = new THREE.InstancedMesh(S.GEO.trunkBirchV, S.MAT.vegTrunkBirch, birches.length);
    const crownIM = new THREE.InstancedMesh(S.GEO.crownV, S.MAT.vegCrown, birches.length);
    for(let i=0;i<birches.length;i++){
      const t = birches[i];
      EE2.set(0, t.rot, 0); QQ2.setFromEuler(EE2);
      PP2.set(t.x, t.y, t.z); SV2.set(t.s, t.s*t.sy, t.s);
      MM.compose(PP2, QQ2, SV2);
      trunkIM.setMatrixAt(i, MM);
      // crownV geometria nesie výšku koruny v sebe (laloky na y≈3,5) —
      // koruna používa ROVNAKÚ maticu ako kmeň, žiadne dodatočné posunutie.
      crownIM.setMatrixAt(i, MM);
      CC2.setHex(S.VEG_BIRCH[t.ci % S.VEG_BIRCH.length]);
      crownIM.setColorAt(i, CC2);
    }
    trunkIM.instanceMatrix.needsUpdate = true;
    crownIM.instanceMatrix.needsUpdate = true;
    if(crownIM.instanceColor) crownIM.instanceColor.needsUpdate = true;
    trunkIM.castShadow = true; trunkIM.receiveShadow = true;
    crownIM.castShadow = true; crownIM.receiveShadow = true;
    trunkIM.userData.veg = { list: birches, bush: false, birch: true };
    crownIM.userData.veg = { list: birches, bush: false, birch: true };
    if(trunkIM.computeBoundingSphere) trunkIM.computeBoundingSphere();
    if(crownIM.computeBoundingSphere) crownIM.computeBoundingSphere();
    trunkIM.updateMatrix(); trunkIM.matrixAutoUpdate = false;
    crownIM.updateMatrix(); crownIM.matrixAutoUpdate = false;
    S.scene.add(trunkIM); S.DYN_IM.push(trunkIM);
    S.scene.add(crownIM); S.DYN_IM.push(crownIM);
  }
  console.log("vegetácia: " + kept + " inštancií v " + cells.size + " chunkoch (cesty:" + skipRoad + " budovy:" + skipBld + " voda:" + skipWet + " koryto:" + skipLow + ", brezy:" + birches.length + ")");
  buildGrassTufts(rnd);
}

// ---------- TRSTINY TRÁVY (alfa karty, dekoratívny pás pri cestách) ----------
// Jedna inštancovaná karta s alfa textúrou trstiny: jeden InstancedMesh
// pre celý svet (jeden draw call, žiadne chunky). Rozptyl v pásme 7–30 m od
// osí ciest (roadDist2 je v kvadrátoch) — mestské chodníky a vozovky tým
// ostanú čisté a kvety trávy nerastú v strede cesty. Bez shadow castingu:
// shadow mapka by z kariet kreslila celé obdĺžniky, tiene pod stromami stačia.
// userData NEMÁ `veg`, takže snapVegetationToTerrain ich necháva stáť
// (výška je už zapísaná pri rozptyle).
function buildGrassTufts(rndSource){
  const cnt = S.LOW_END ? 2200 : 7000;        // cieľový počet kariet
  const attempts = S.LOW_END ? 20000 : 60000; // strop pokusov (rozptyl po mape)
  if(!S.GEO.tuftV){
    const cards = [];
    for(let i=0;i<2;i++){
      const card = new THREE.PlaneGeometry(0.9, 0.55);
      card.translate(0, 0.275, 0); // päta karty sedí na teréne
      card.rotateY(i*Math.PI/2);    // krížené karty vyplnia trávu z viacerých uhlov
      cards.push(card);
    }
    S.GEO.tuftV = mergeGeometries(cards);
    for(let i=0;i<cards.length;i++) cards[i].dispose();
    S.DYN_GEO.push(S.GEO.tuftV);
  }
  const rows = [];
  for(let a=0;a<attempts && rows.length < cnt;a++){
    const x = S.GB.x0 + rndSource()*(S.GB.x1-S.GB.x0);
    const z = S.GB.z0 + rndSource()*(S.GB.z1-S.GB.z0);
    const rd = roadDist2(x, z);
    if(rd < 49 || rd > 900) continue;   // pás 7–30 m od vozoviek (d2 v metroch²)
    if(vegWet(x, z, 6)) continue;       // korytá vôd a ich brehy
    if(vegInBld(x, z)) continue;        // parcely budov + 1.5 m ochrana múru
    if(S.ROUTE_SUB && dist2ToSamples(x, z, S.ROUTE_SUB) < 60) continue;
    const rounds = S.osm.rounds;
    let inRound = false;
    for(let r=0;r<rounds.length && !inRound;r++){
      const dx = x-rounds[r][0], dz = z-rounds[r][1], lim = rounds[r][2]+3;
      if(dx*dx+dz*dz < lim*lim) inRound = true;
    }
    if(inRound) continue;
    const y = getTerrainHeight(x, z);
    if(y < -0.4) continue;              // korytá vôd bez trávy
    rows.push(x, y-0.02, z, 0.85+rndSource()*0.55, rndSource()*6.2832,
              (rndSource()-0.5)*0.24);  // x,y,z, mierka, otáčanie, náklon
  }
  const n = rows.length/6;
  if(!n) return;
  // jemné kývovanie vetrom: vrch karty sa hýbe viac než päta
  windSway(S.MAT.tuft, 0.012, 0.06, 0.5);
  // sneh až po vetre — windSway prepisuje onBeforeCompile
  applySnowCover(S.MAT.tuft, 0.72, 'card');
  const m = new THREE.InstancedMesh(S.GEO.tuftV, S.MAT.tuft, n);
  const MM = new THREE.Matrix4(), EE = new THREE.Euler(),
        QQ = new THREE.Quaternion(), PP = new THREE.Vector3(),
        SV = new THREE.Vector3();
  for(let i=0;i<n;i++){
    EE.set(rows[i*6+5], rows[i*6+4], (rndSource()-0.5)*0.24);
    QQ.setFromEuler(EE);
    PP.set(rows[i*6], rows[i*6+1], rows[i*6+2]);
    const sc = rows[i*6+3];
    SV.set(sc, sc, sc);
    MM.compose(PP, QQ, SV);
    m.setMatrixAt(i, MM);
  }
  m.instanceMatrix.needsUpdate = true;
  m.castShadow = false;
  m.receiveShadow = true;
  m.updateMatrix(); m.matrixAutoUpdate = false;
  S.scene.add(m);
  console.log("trstiny: " + n + " kariet pri cestách");
}
// ---------- PRITIAHNUTIE STROMOV A KRIKOV NA TERÉN (getTerrainHeight) ----------
// Znovunastaví maticu každej inštancie: kmeň/krúžka leží presne na novej
// výškovovej mape terénu (0.25 m do zeme), žiadny strom neplave ani nie je
// zaborený do kopca. Volá sa po doplnení výškovej mriežky.
export const _vsQ = new THREE.Quaternion(), _vsE = new THREE.Euler();
export const _vsP = new THREE.Vector3(), _vsS = new THREE.Vector3(), _vsM = new THREE.Matrix4();
export function snapVegetationToTerrain(){
  let n = 0;
  for(let i=0;i<S.DYN_IM.length;i++){
    const m = S.DYN_IM[i];
    const v = m.userData && m.userData.veg;
    if(!v) continue;
    const L = v.list;
    for(let j=0;j<L.length;j++){
      const t = L[j];
      _vsE.set(0, t.rot, 0); _vsQ.setFromEuler(_vsE);
      _vsP.set(t.x, getTerrainHeight(t.x, t.z)-0.25, t.z);
      if(v.bush) _vsS.set(t.s*1.2, t.s*0.7*t.sy, t.s*1.2);
      else if(t.sx !== undefined) _vsS.set(t.sx, t.sy, t.sz);
      else _vsS.set(t.s, t.s*t.sy, t.s);
      _vsM.compose(_vsP, _vsQ, _vsS);
      m.setMatrixAt(j, _vsM);
      t.y = _vsP.y;
    }
    m.instanceMatrix.needsUpdate = true;
    if(m.computeBoundingSphere) m.computeBoundingSphere();
    n += L.length;
  }
  return n;
}
export function buildLampsTrees(){
  ensureVegShapes();   // crownC musí existovať skôr než lampové koruny
  function makeRnd(seed){
    let s = seed;
    return function(){ s = (s*1103515245 + 12345) & 0x7fffffff; return s/0x7fffffff; };
  }
  const rnd = makeRnd(987654321);
  const poles = [], heads = [], trunks = [], leaves = [];
  let k = 0;
  for(let s=50;s<S.routeLen-20;s+=100){
    routePose(s, S._v1, S._hWrap, (k%2===0) ? 5.6 : -5.6);
    const lgy = getTerrainHeight(S._v1.x, S._v1.z);
    poles.push([S._v1.x, 3.5+lgy, S._v1.z, 0.3, 7, 0.3, 0]);
    heads.push([S._v1.x, 7+lgy, S._v1.z, 1.4, 0.3, 0.5, 0]);
    addLampPool(S._v1.x, S._v1.z, lgy + 0.22);  // jantárová škvrna na vozovke
    k++;
  }
  for(let i=0;i<50;i++){
    const s = 30 + rnd()*(S.routeLen-60);
    if(s > S.bridgeS0-100 && s < S.bridgeS1+100) continue; // stromy nie do rieky
    routePose(s, S._v1, S._hWrap, (rnd()<0.5?-1:1)*(12+rnd()*18));
    let inRiver = false; // ani na vodu: kontrola koridorov všetkých vôd
    const wl = S.osm.water;
    for(let wI=0;wI<wl.length && !inRiver;wI++){
      const L = wl[wI];
      for(let k=1;k<L.length && !inRiver;k+=12){
        const dx = S._v1.x-L[k], dz = S._v1.z-L[k+1];
        if(dx*dx+dz*dz < 7225){ inRiver = true; }
      }
    }
    if(inRiver) continue;
    const sz = 2.2 + rnd()*2;
    const tgy = getTerrainHeight(S._v1.x, S._v1.z);
    trunks.push([S._v1.x, 1.2+tgy, S._v1.z, 0.5, 2.4, 0.5, 0]);
    // crownC (organická guľa) namiesto kužeľa; náhodné otáčanie zruší
    // systematický náklon všetkých korún na jednu stranu
    leaves.push([S._v1.x, 2.4+sz*0.55+tgy, S._v1.z, sz*1.05, sz*0.8, sz*1.05, rnd()*6.2832]);
  }
  const hillLeaves = [];
  for(let hi=0;hi<200;hi++){
    const ha = rnd()*6.2832, hr = 60+Math.sqrt(rnd())*340;
    const hx = S.CASTLE_X+Math.cos(ha)*hr, hz = S.CASTLE_Z+Math.sin(ha)*hr;
    const hg = getTerrainHeight(hx, hz);
    if(hg < 6 || hg > 40) continue;   // Zámocká záhrada: 20-40 m hernej Y
    if(roadDist2(hx, hz) < 150) continue;
    let inW = false;
    const wl2 = S.osm.water;
    for(let wI=0;wI<wl2.length && !inW;wI++){
      const L = wl2[wI];
      for(let k=1;k<L.length && !inW;k+=12){
        const dx = hx-L[k], dz = hz-L[k+1];
        if(dx*dx+dz*dz < 10000){ inW = true; }
      }
    }
    if(inW) continue;
    const sz = 2.6 + rnd()*2.4;
    trunks.push([hx, 1.4+hg, hz, 0.6, 2.8, 0.6, 0]);
    hillLeaves.push([hx, 2.8+sz*0.55+hg, hz, sz*1.05, sz*0.8, sz*1.05, rnd()*6.2832]);
  }
  if(poles.length) mergedBoxes(poles, S.MAT.pole, S.GEO.cyl);
  if(heads.length) S.BLOOM.lampMesh = mergedBoxes(heads, S.MAT.lampOn, S.GEO.box); // žiarivky -> bloom vrstva
  if(trunks.length) mergedBoxes(trunks, S.MAT.trunk, S.GEO.cyl);
  if(leaves.length) mergedBoxes(leaves, S.MAT.leaf, S.GEO.crownC);
  if(hillLeaves.length) mergedBoxes(hillLeaves, S.MAT.leafDark, S.GEO.crownC);
}
