// src/world/buildings.js — OSM budovy, veža sv. Michala, fotofasády (verbatim port, js 5876–6440).
import * as THREE from 'three';
import { S } from './shared.js';
import { routePose, pointInRing } from './roads.js';
import { regLabel } from './labels.js';
import { getTerrainHeight } from './height.js';
import { groundRayY, staticDone } from './ground.js';
import { applySnowCover } from './snow.js';
export const SEG = { map:null };
// Široká mriežka: jedna budova patrí do VIACERÝCH buniek ( až 240 ), takže na
// jednu budovicu nestačí jeden slot v `next` - predchádzajúca implementácia
// ho prepisovala pri každej bunke a spojový zoznam sa rozpadol. Teraz je
// slotu (uzlu) jeden na VKLADANIE (bunky,budovy); `nid[uzol]` = index budovy.
export function gridAddRect(x, z, hw, hl, c, s, id){
  const ex = Math.abs(hw*c)+Math.abs(hl*s), ez = Math.abs(hw*s)+Math.abs(hl*c);
  let x0 = Math.floor((x-ex-S.GB.x0)/S.BGRID.cs), x1 = Math.floor((x+ex-S.GB.x0)/S.BGRID.cs);
  let z0 = Math.floor((z-ez-S.GB.z0)/S.BGRID.cs), z1 = Math.floor((z+ez-S.GB.z0)/S.BGRID.cs);
  if(x0<0)x0=0; if(z0<0)z0=0;
  if(x1>=S.BGRID.nx)x1=S.BGRID.nx-1; if(z1>=S.BGRID.nz)z1=S.BGRID.nz-1;
  const next = S.BGRID.next, nid = S.BGRID.nid;
  for(let cx=x0;cx<=x1;cx++){ for(let cz=z0;cz<=z1;cz++){
    const cc = cz*S.BGRID.nx+cx;
    const node = S.BGRID.nn++;
    nid[node] = id;
    next[node] = S.BGRID.head[cc];
    S.BGRID.head[cc] = node;
  }}
}
// segmentová mriežka ciest pre EXAKTNÝ filter budov (LEN v init, alokácie OK)
export function buildSegGrid(){
  SEG.map = new Map();
  function key(cx,cz){ return (cx+500)*1000 + (cz+500); }
  function addSeg(ax,az,bx,bz,hw,mj){
    const x0 = Math.min(ax,bx)-4, x1 = Math.max(ax,bx)+4;
    const z0 = Math.min(az,bz)-4, z1 = Math.max(az,bz)+4;
    for(let cx=Math.floor((x0-S.GB.x0)/20); cx<=Math.floor((x1-S.GB.x0)/20); cx++){
      for(let cz=Math.floor((z0-S.GB.z0)/20); cz<=Math.floor((z1-S.GB.z0)/20); cz++){
        const k = key(cx,cz);
        let a = SEG.map.get(k);
        if(!a){ a = []; SEG.map.set(k, a); }
        a.push(ax,az,bx,bz,hw,mj);
      }
    }
  }
  for(let li=0;li<S.townRoads.length;li++){
    const R = S.townRoads[li];
    for(let i=1;i<R.n;i++){
      addSeg(R.pts[i*2-2], R.pts[i*2-1], R.pts[i*2], R.pts[i*2+1], R.hw, R.hw >= 2.5 ? 1 : 0);
    }
  }
  for(let i=2;i<=S.ROUTE_N;i+=2){
    addSeg(S.routeX[i-2], S.routeZ[i-2], S.routeX[i], S.routeZ[i], S.ROAD_HW, 1);
  }
  const rbs = S.osm.rounds;
  for(let r=0;r<rbs.length;r++){
    for(let a=0;a<24;a++){
      const t0 = a/24*6.2832, t1 = (a+1)/24*6.2832;
      addSeg(rbs[r][0]+Math.cos(t0)*rbs[r][2], rbs[r][1]+Math.sin(t0)*rbs[r][2],
             rbs[r][0]+Math.cos(t1)*rbs[r][2], rbs[r][1]+Math.sin(t1)*rbs[r][2], 3, 1);
    }
  }
}
// ---------- PRESNÝ TEST "BUDOVA NA VOZOVKE" ----------
// Pôvodný filter skústal LEN stred + 4 rohy OBB (orientovaného obdĺžnika
// footprintu). To je nesprávne z dvoch dôvodov:
//   1) rotácia do sveta mala prehodené znamienka, takže testované body neboli
//      rohy OBB, ale akýsi zrkadlový/otočený útvar - pre 2599 z 2600 budov
//      s nenulovou rotáciou boli "rohy" mimo obdĺžnika;
//   2) aj pri opravenej rotácii je OBB pre L-tvaré, U-tvaré a zložité
//      budovy väčší než skutočný obrys, takže roh OBB leží na ceste, kým
//      samotná budova má 3 m voľnosti.
// Výsledok: 258 budov zmizlo, hoci ich obrys sa cesty ani nedotýkal.
// Teraz testujeme SKUTOČNÝ obrys: kažú hranu proti každému segmentu cesty.
// Keďže cesta vstúpi dovnútra budovy, musí pretnúť niektorú jej hranu,
// takže test hrán (a tým aj vrcholov) stačí a je presný.
function ptSegD2(px, pz, ax, az, bx, bz){
  const dx = bx-ax, dz = bz-az;
  const L2 = dx*dx+dz*dz;
  let t = L2 > 0 ? ((px-ax)*dx+(pz-az)*dz)/L2 : 0;
  if(t < 0) t = 0; else if(t > 1) t = 1;
  const ex = px-(ax+dx*t), ez = pz-(az+dz*t);
  return ex*ex+ez*ez;
}
// vzdialenosť úsečiek (priesečník alebo najbližší koncový bod)
function segSegD2(ax,az,bx,bz,cx,cz,dx2,dz2){
  const d1x=bx-ax, d1z=bz-az, d2x=dx2-cx, d2z=dz2-cz;
  const den = d1x*d2z-d1z*d2x;
  if(den !== 0){
    const t = ((cx-ax)*d2z-(cz-az)*d2x)/den;
    if(t >= 0 && t <= 1){
      const u = ((cx-ax)*d1z-(cz-az)*d1x)/den;
      if(u >= 0 && u <= 1) return 0;   // pretínajú sa
    }
  }
  return Math.min(ptSegD2(ax,az,cx,cz,dx2,dz2), ptSegD2(bx,bz,cx,cz,dx2,dz2),
                  ptSegD2(cx,cz,ax,az,bx,bz), ptSegD2(dx2,dz2,ax,az,bx,bz));
}
// fp = plochý [x,z,...] obrys; hlavné cesty s rezervou 1.5 m, dvorové len hlboké prieniky
export function bldOnRoad(fp){
  const n = fp.length/2;
  if(n < 3) return false;
  let x0 = 1e18, x1 = -1e18, z0 = 1e18, z1 = -1e18;
  for(let p=0;p<n;p++){
    const px = fp[p*2], pz = fp[p*2+1];
    if(px<x0)x0=px; if(px>x1)x1=px; if(pz<z0)z0=pz; if(pz>z1)z1=pz;
  }
  const cx0 = Math.floor((x0-S.GB.x0)/20), cx1 = Math.floor((x1-S.GB.x0)/20);
  const cz0 = Math.floor((z0-S.GB.z0)/20), cz1 = Math.floor((z1-S.GB.z0)/20);
  for(let cx=cx0;cx<=cx1;cx++){
    for(let cz=cz0;cz<=cz1;cz++){
      const a = SEG.map.get((cx+500)*1000 + (cz+500));
      if(!a) continue;
      for(let s=0;s<a.length;s+=6){
        const lim = a[s+4] + (a[s+5] ? 1.5 : -1.0);
        const lim2 = lim*lim;
        const sax=a[s], saz=a[s+1], sbx=a[s+2], sbz=a[s+3];
        for(let p=0;p<n;p++){
          const ax = fp[p*2], az = fp[p*2+1];
          const q = p+1 < n ? p+1 : 0;
          if(segSegD2(ax,az,fp[q*2],fp[q*2+1],sax,saz,sbx,sbz) < lim2) return true;
        }
      }
    }
  }
  return false;
}
// prekopíruj jednu skupinu (0=vieká, 1=steny) extrúzie do chunkových polí
// (ExtrudeGeometry je neindexovaná: vrcholy idú sekvenčne)
// baseY = päta budovy: steny do 1.8 m nad terénom dostanú kontaktné stmavenie (AO),
// aby budovy prirodzene "sedeli" na teréne a neviseli vo vzduchu.
export function pushGeo(dst, g, grp, cr, cg, cb, baseY){
  const pos = g.attributes.position.array;
  const nor = g.attributes.normal.array;
  const uv = g.attributes.uv.array;
  const gr = g.groups[grp];
  const base = dst.v;
  const ao = (baseY !== undefined);
  for(let i=0;i<gr.count;i++){
    const vi = gr.start+i;
    const vy = pos[vi*3+1];
    dst.p.push(pos[vi*3], vy, pos[vi*3+2]);
    dst.n.push(nor[vi*3], nor[vi*3+1], nor[vi*3+2]);
    dst.u.push(uv[vi*2], uv[vi*2+1]);
    if(ao){
      let t = (vy-baseY)/1.8; // 0 pri päte -> 1 vo výške 1.8 m
      if(t < 0) t = 0; else if(t > 1) t = 1;
      const f = 0.55+0.45*t; // spodok 55 % jasu = kontaktný tieň
      dst.c.push(cr*f, cg*f, cb*f);
    } else {
      dst.c.push(cr, cg, cb);
    }
    dst.i.push(base + i);
  }
  dst.v += gr.count;
}
export function finishGeo(dst){
  const g = new THREE.BufferGeometry();
  g.setAttribute("position", new THREE.BufferAttribute(new Float32Array(dst.p),3));
  g.setAttribute("normal", new THREE.BufferAttribute(new Float32Array(dst.n),3));
  g.setAttribute("uv", new THREE.BufferAttribute(new Float32Array(dst.u),2));
  g.setAttribute("color", new THREE.BufferAttribute(new Float32Array(dst.c),3));
  g.setIndex(dst.i);
  S.DYN_GEO.push(g);
  return g;
}
// zóny budov podľa OSM tagov: 0 domy, 1 paneláky, 2 priemysel, 3 historické, 4 obchody, 5 technické
export function bldZone(tag, area){
  if(tag === "apartments") return 1;
  if(tag === "industrial" || tag === "warehouse") return 2;
  if(tag === "church") return 3;
  if(tag === "retail" || tag === "commercial" || tag === "office" || tag === "school" ||
     tag === "hospital" || tag === "kindergarten" || tag === "government") return 4;
  if(tag === "detached" || tag === "house") return 0;
  if(tag === "service" || tag === "roof" || tag === "greenhouse" || tag === "guardhouse" ||
     tag === "parking" || tag === "sports_centre" || tag === "train_station") return 5;
  if(area >= 1200) return 2; // veľký neoznačený kváder = hala
  return 0;
}
export const ZWALL = [
  // A domy (Street View 4/2025): steny sú STLMENÉ a rozmanité — biela,
  // zarosená ochrová (#B19E82 na Pribinovej 10), broskyňová a sivastá.
  // Pastelové odtieže vyzerali umelo rovnako; tieto sadia na fotky.
  [0xf0ece2, 0xc9b894, 0xd4b08a, 0xbfb2a2, 0xded6c6, 0xc7cfc0],
  // B paneláky: saturovaná broskyňovo-oranžová (#E4AC8E na Podzámskej 25),
  // svetlejšia broskyňová, krémový spodok a svetlosivá
  [0xeab194, 0xdfb8a2, 0xeadfc8, 0xd8d3c8, 0xd6c9b8],
  [0xa0a8b0, 0xbcc3cb, 0x9aa3aa], // C priemysel: strieborný plech + betónové panely
  [0xeae4d4, 0xd9cebe, 0xd6d0c2, 0xcfc8b8], // D historické: biela/kameň/okrová omietka
  [0xd8dce0, 0xcfd4d8, 0xded9cf, 0xc8ced4], // C obchody: svetlá fasáda + obchodný parter
  [0xb9bec5, 0xaeb6bf]
];
// Balkónové dosky panelákov: Street View — pásy a dosky sú SVETLÉ (biely
// betón) aj na broskyňovo-oranžovej stene, nie prefarbené tintou fasády.
const BALC_PANEL = [0.898, 0.878, 0.847]; // ~0xe6e0d8
export const ZROOF = [
  [0x8a4a2e, 0x7c3f24, 0x96553a], // A tmavá červenkasto-hnedá škridla (nie oranžová terakota)
  [0x5a5d64, 0x484b50, 0x6b6e75], // B plochá štrková/asfaltová
  [0xd3d8de, 0xa8b2bc], // C plochá svetlosivá
  [0x6e4a33, 0x54402e], // D tmavá historická
  [0xb9bec5, 0xd3d8de], // C plochá obchodná
  [0xa8b2bc]
];
export function hx3(c){ return [((c>>16)&255)/255, ((c>>8)&255)/255, (c&255)/255]; }
// Farba kovových detailov budovy (zvody, zábradlá, antény).
const MCOL = hx3(0x555b60);

// ---------- NOVÉ DETAILY: rímsy, partáče, sedlové strechy, komíny, ventily ----------
// Každá budova dostane k existujúcim hmotám čisto nové detaily:
//  - korunová rímsa okolo obvodu (previs 10 cm)
//  - partáč 0,5 m na plochých strechách zón 1, 2, 4 a 5 (plocha > 400 m²)
//  - sedlová strecha (hrebeň na dlhšej osi OBB) na domoch s plným obrysom
//  - komín pri hrebeni sedlových domov, ventily na strechách hál
// Všetko ide do chunkových bucketov (wTrim = svetlá omietka trimov), takže
// draw calls v chunku narastú len o jeden a distance culling ich obsiahne.
// Pozície, rozmery a kolízie existujúcich budov sa NEZMENIA.
const UVK = 0.125; // UV konvencia chunkov: 1 jednotka UV = 8 m (rovnako extrude)

// TRI so zadaným normálom (n) a UV v konvencii x0.125. Winding sa ráta z
// krížového súčinu, takže trojuholník ide vždy do strany normálu.
function bldTri(dst, p0, p1, p2, n, cr, cg, cb, u0, u1, u2, aoY){
  const e1x = p1[0]-p0[0], e1y = p1[1]-p0[1], e1z = p1[2]-p0[2];
  const e2x = p2[0]-p0[0], e2y = p2[1]-p0[1], e2z = p2[2]-p0[2];
  if((e1y*e2z - e1z*e2y)*n[0] + (e1z*e2x - e1x*e2z)*n[1] + (e1x*e2y - e1y*e2x)*n[2] < 0){
    const tp = p1, tu = u1; p1 = p2; p2 = tp; u1 = u2; u2 = tu;
  }
  const vi = dst.v;
  const ps = [p0, p1, p2], uv = [u0, u1, u2];
  for(let i=0;i<3;i++){
    dst.p.push(ps[i][0], ps[i][1], ps[i][2]);
    dst.n.push(n[0], n[1], n[2]);
    dst.u.push(uv[i][0], uv[i][1]);
    let f = 1;
    if(aoY !== undefined){          // kontaktné stmavnutie pri päte (ako pushGeo)
      let t = (ps[i][1] - aoY)/1.8;
      if(t < 0) t = 0; else if(t > 1) t = 1;
      f = 0.55 + 0.45*t;
    }
    dst.c.push(cr*f, cg*f, cb*f);
    dst.i.push(vi+i);
  }
  dst.v += 3;
}
// Štyri vrcholy ako dva TRI po uhlopriečke p0-p2, jeden normál pre obe.

function bldQuadV(dst, p0, p1, p2, p3, n, cr, cg, cb, u0, u1, u2, u3, aoY){
  bldTri(dst, p0, p1, p2, n, cr, cg, cb, u0, u1, u2, aoY);
  bldTri(dst, p0, p2, p3, n, cr, cg, cb, u0, u2, u3, aoY);
}

// Offsetovaný obrys (mitrovanie rohov): vráti vrcholy obrysu posunuté o off
// vonku (off < 0 = dovnútra) a aj sgn — orientáciu obvodu. Vonkajší normál
// hrany pri sgn = +1 je (ez, −ex), pri −1 opačný.
function ringOut(pts, off){
  const n = pts.length/2;
  let area = 0;
  for(let i=0;i<n;i++){
    const j = (i+1)%n;
    area += pts[i*2]*pts[j*2+1] - pts[j*2]*pts[i*2+1];
  }
  const sgn = area >= 0 ? 1 : -1;
  const rx = new Float64Array(n), rz = new Float64Array(n);
  for(let i=0;i<n;i++){
    const p = i > 0 ? i-1 : n-1, q = (i+1)%n;
    // e1 = do predchádzajúceho vrcholu (opačný smer), e2 = do nasledujúceho
    const e1x = pts[p*2] - pts[i*2], e1z = pts[p*2+1] - pts[i*2+1];
    const e2x = pts[q*2] - pts[i*2], e2z = pts[q*2+1] - pts[i*2+1];
    let n1x = -sgn*e1z, n1z = sgn*e1x;   // e1 má opacný smer, preto negácia
    let n2x = sgn*e2z, n2z = -sgn*e2x;
    const l1 = Math.hypot(n1x, n1z) || 1, l2 = Math.hypot(n2x, n2z) || 1;
    n1x /= l1; n1z /= l1; n2x /= l2; n2z /= l2;
    let mx = n1x + n2x, mz = n1z + n2z;
    const ml = Math.hypot(mx, mz);
    if(ml < 0.25){   // pri takmer 180° rohu nech sa stiahne na normál jednej hrany
      rx[i] = pts[i*2] + n2x*off; rz[i] = pts[i*2+1] + n2z*off;
    } else {
      mx /= ml; mz /= ml;
      const cosHalf = Math.max(0.35, mx*n2x + mz*n2z); // mitra nesmie vyrásť do ihly
      const s = off / cosHalf;
      rx[i] = pts[i*2] + mx*s; rz[i] = pts[i*2+1] + mz*s;
    }
  }
  return { rx:rx, rz:rz, sgn:sgn };
}

// KORUNOVÁ RÍMSA: pás po celom obvode, y0..y1, previs off vonku z obvodu.
// Tri plochy: vonkajšia stena, podhľad, horná doska. UV = obvod a výška.
function pushCorniceRing(dst, pts, y0, y1, off, cr, cg, cb){
  const n = pts.length/2, R = ringOut(pts, off), K = UVK;
  const dy0 = y0*K, dy1 = y1*K;
  let acc = 0;
  for(let i=0;i<n;i++){
    if(i > 0) acc += Math.hypot(pts[i*2]-pts[(i-1)*2], pts[i*2+1]-pts[(i-1)*2+1]);
    const j = (i+1)%n;
    const ax = pts[j*2], az = pts[j*2+1];
    const ex = ax - pts[i*2], ez = az - pts[i*2+1];
    const nl = Math.hypot(ex, ez) || 1;
    const nxo = (R.sgn*ez)/nl, nzo = -(R.sgn*ex)/nl;
    const ox0 = R.rx[i], oz0 = R.rz[i], ox1 = R.rx[j], oz1 = R.rz[j];
    const ux0 = acc*K, ux1 = (acc + nl)*K;
    // 1) vonkajšia stena rímsy (previs viditeľný z ulice)
    bldQuadV(dst, [ox0, y0, oz0], [ox1, y0, oz1], [ox1, y1, oz1], [ox0, y1, oz0],
      [nxo, 0, nzo], cr, cg, cb, [ux0, dy0], [ux1, dy0], [ux1, dy1], [ux0, dy1]);
    // 2) podhľad (normál dolu, jemne stmavený)
    bldQuadV(dst, [ox0, y0, oz0], [ox1, y0, oz1], [ax, y0, az], [pts[i*2], y0, pts[i*2+1]],
      [0, -1, 0], cr*0.72, cg*0.72, cb*0.72, [ux0, dy0], [ux1, dy0], [ux1, dy0], [ux0, dy0]);
    // 3) horná doska (na sedlovách krytá okapom, na plochých viditeľná)
    bldQuadV(dst, [ox0, y1, oz0], [ox1, y1, oz1], [ax, y1, az], [pts[i*2], y1, pts[i*2+1]],
      [0, 1, 0], cr, cg, cb, [ux0, dy1], [ux1, dy1], [ux1, dy1], [ux0, dy1]);
  }
}

// PARTÁČ: 0,5 m pás nad plochou strechou; vonkajšia stena tesne nad obvodom
// (previs 2 cm), vnútorná 6 cm od obvodu. Vonkajšia + vnútorná + horná doska.
function pushParapetRing(dst, pts, yb, hh, tin, cr, cg, cb){
  const n = pts.length/2, Ro = ringOut(pts, 0.02), Ri = ringOut(pts, -tin), K = UVK;
  const dyb = yb*K, dyt = (yb+hh)*K;
  let acc = 0;
  for(let i=0;i<n;i++){
    if(i > 0) acc += Math.hypot(pts[i*2]-pts[(i-1)*2], pts[i*2+1]-pts[(i-1)*2+1]);
    const j = (i+1)%n;
    const ex = pts[j*2]-pts[i*2], ez = pts[j*2+1]-pts[i*2+1];
    const nl = Math.hypot(ex, ez) || 1;
    const nxo = (Ro.sgn*ez)/nl, nzo = -(Ro.sgn*ex)/nl;
    const ux0 = acc*K, ux1 = (acc + nl)*K;
    // 1) vonkajšia stena (viditeľná z ulice, predlženie fasády)
    bldQuadV(dst, [Ro.rx[i], yb, Ro.rz[i]], [Ro.rx[j], yb, Ro.rz[j]],
             [Ro.rx[j], yb+hh, Ro.rz[j]], [Ro.rx[i], yb+hh, Ro.rz[i]],
      [nxo, 0, nzo], cr, cg, cb, [ux0, dyb], [ux1, dyb], [ux1, dyt], [ux0, dyt]);
    // 2) vnútorná stena (viditeľná len zozhora, tmavšia)
    bldQuadV(dst, [Ri.rx[i], yb, Ri.rz[i]], [Ri.rx[j], yb, Ri.rz[j]],
             [Ri.rx[j], yb+hh, Ri.rz[j]], [Ri.rx[i], yb+hh, Ri.rz[i]],
      [-nxo, 0, -nzo], cr*0.78, cg*0.78, cb*0.78, [ux0, dyb], [ux1, dyb], [ux1, dyt], [ux0, dyt]);
    // 3) horná doska (šírka pierka = 0,02 + tin)
    bldQuadV(dst, [Ri.rx[i], yb+hh, Ri.rz[i]], [Ri.rx[j], yb+hh, Ri.rz[j]],
             [Ro.rx[j], yb+hh, Ro.rz[j]], [Ro.rx[i], yb+hh, Ro.rz[i]],
      [0, 1, 0], cr, cg, cb, [ux0, dyt], [ux1, dyt], [ux1, dyt], [ux0, dyt]);
  }
}

// SOKLÍK: pás po celom obvode pri päte (výška 0,45 m, previs 7 cm vonku).
// Bez neho budova vyzerá ako kváder položený na zem; so soklíkom má viditeľný
// základ a zadaný tieň pod okrajom omietky.
function pushPlinthRing(dst, pts, yb, hh, off, cr, cg, cb){
  const n = pts.length/2, R = ringOut(pts, off), K = UVK;
  const dyb = yb*K, dyt = (yb+hh)*K;
  let acc = 0;
  for(let i=0;i<n;i++){
    if(i > 0) acc += Math.hypot(pts[i*2]-pts[(i-1)*2], pts[i*2+1]-pts[(i-1)*2+1]);
    const j = (i+1)%n;
    const ex = pts[j*2]-pts[i*2], ez = pts[j*2+1]-pts[i*2+1];
    const nl = Math.hypot(ex, ez) || 1;
    const nxo = (R.sgn*ez)/nl, nzo = -(R.sgn*ex)/nl;
    const ux0 = acc*K, ux1 = (acc + nl)*K;
    // 1) vonkajšia stena soklíka
    bldQuadV(dst, [R.rx[i], yb, R.rz[i]], [R.rx[j], yb, R.rz[j]],
             [R.rx[j], yb+hh, R.rz[j]], [R.rx[i], yb+hh, R.rz[i]],
      [nxo, 0, nzo], cr, cg, cb, [ux0, dyb], [ux1, dyb], [ux1, dyt], [ux0, dyt]);
    // 2) horná doska (vrúbka medzi omietkou a soklíkom)
    bldQuadV(dst, [R.rx[i], yb+hh, R.rz[i]], [R.rx[j], yb+hh, R.rz[j]],
             [pts[j*2], yb+hh, pts[j*2+1]], [pts[i*2], yb+hh, pts[i*2+1]],
      [0, 1, 0], cr*0.86, cg*0.86, cb*0.86, [ux0, dyt], [ux1, dyt], [ux1, dyt], [ux0, dyt]);
  }
}

// Farba tehlového soklíka (zóna 0/3): tmavo-červenohnedá tehla ako na
// Street View Hlohovec 4/2025 — meštianske domy majú tehlový pás v prízemí.
const PLINTH_BRICK = hx3(0x8a4a34);

// ŠPINA POD ODKVAPOM: mokré stekanie po omietke tesne pod korunovou rímsou.
// Tri pásy s klesajúcou tmavosťou (žiadna ostrá lišta), len vonkajšia stena.
function pushEaveGrime(dst, pts, yb, cr, cg, cb){
  const n = pts.length/2, R = ringOut(pts, 0.012), K = UVK;
  // Dva pásy (nie tri): každý pás je quad na hranu budovy, takže geometria
  // rastie lineárne s počtom pásov — dva držia efekt a stoja dve tretiny.
  const bands = [[0.00, 0.20, 0.52], [0.20, 0.46, 0.72]];
  let acc = 0;
  for(let i=0;i<n;i++){
    if(i > 0) acc += Math.hypot(pts[i*2]-pts[(i-1)*2], pts[i*2+1]-pts[(i-1)*2+1]);
    const j = (i+1)%n;
    const ex = pts[j*2]-pts[i*2], ez = pts[j*2+1]-pts[i*2+1];
    const nl = Math.hypot(ex, ez) || 1;
    const nxo = (R.sgn*ez)/nl, nzo = -(R.sgn*ex)/nl;
    const ux0 = acc*K, ux1 = (acc + nl)*K;
    for(let b=0;b<bands.length;b++){
      const y0 = yb + bands[b][0], y1 = yb + bands[b][1], f = bands[b][2];
      bldQuadV(dst, [R.rx[i], y0, R.rz[i]], [R.rx[j], y0, R.rz[j]],
        [R.rx[j], y1, R.rz[j]], [R.rx[i], y1, R.rz[i]],
        [nxo, 0, nzo], cr*f, cg*f, cb*f,
        [ux0, y0*K], [ux1, y0*K], [ux1, y1*K], [ux0, y1*K]);
    }
  }
}

// ZVODY: zrážkové rúry v rohoch budovy (od rímsy až do základu). Kovový
// odtieň, tenký box 13 cm — z ulice to vyzerá ako odtok z fasády.
function pushDownpipes(dst, pts, yb, y1, r, cr, cg, cb){
  const R = ringOut(pts, 0.11);
  const i = 0;                                    // jeden zvod (najkratší roh)
  const x = R.rx[i], z = R.rz[i];
  bldBox(dst, x, yb, z, r, y1-yb, r, 0, cr, cg, cb);
  bldBox(dst, x, yb, z, r*1.5, 0.28, r*1.5, 0, cr*0.8, cg*0.8, cb*0.8);
}

// ANTÉNY na plochých strechách: stožiar + priečka. Detail, ktorý dá streche
// siluetu a hnedom sa zbadá z dialky.
function pushRoofAerial(dst, cx, cz, topY, rv, rng){
  const h = 1.5 + rng()*1.5;
  bldBox(dst, cx, topY, cz, 0.07, h, 0.07, 0, rv[0]*0.55, rv[1]*0.55, rv[2]*0.55);
  bldBox(dst, cx, topY + 0.45, cz, 1.05, 0.045, 0.045, 0,
    rv[0]*0.55, rv[1]*0.55, rv[2]*0.55);
  bldBox(dst, cx, topY + 0.95, cz, 0.75, 0.045, 0.045, 0,
    rv[0]*0.55, rv[1]*0.55, rv[2]*0.55);
}

// STREŠNÁ STROJOVŤA VÝŤAHU (paneláky): betónový box na plochej streche + tmavé
// dvere na stene + korunná doska. GTA IV má strojovňu na každom paneláku —
// bez nej je silueta výškovky holá doska. Ide do koša trimu (žiadny nový DC).
function pushRoofBulkhead(dst, k, topY, wv){
  const ca = Math.cos(k.a), sa = Math.sin(k.a);
  const off = Math.min(k.w, k.d) * 0.15;   // malý deterministický posun od stredu
  const bx = k.x + ca*off, bz = k.z + sa*off;
  // teleso strojovne 2,4 × 2,3 × 2,0 m (dlžka pozdĺž osi budovy)
  bldBox(dst, bx, topY - 0.02, bz, 2.4, 2.3, 2.0, -k.a, wv[0]*0.92, wv[1]*0.92, wv[2]*0.92);
  // dvere na dlhšej stene strojovne (tmavá doska, 4 cm pred lícom)
  bldBox(dst, bx + ca*1.22, topY + 0.95, bz + sa*1.22, 0.06, 1.7, 1.0, -k.a,
    0.16, 0.15, 0.14);
  // korunná doska (vyčnieva 10 cm do strán)
  bldBox(dst, bx, topY + 2.28, bz, 2.6, 0.12, 2.2, -k.a, wv[0]*0.85, wv[1]*0.85, wv[2]*0.85);
}

// NAKLADACIE BRÁNY (priemysel): 2–4 tmavé zátvorové panely na najdlhšej
// fasáde pri zemi + priečne rebro + betónový prah/rampa. Ide do koša trimu.
function pushDockDoors(dst, k, baseY){
  const fp = k.fp;
  const np = (fp.length - 5) / 2;
  if (np < 3) return;
  let area = 0, bi = 0, bl = 0;
  for (let p = 0; p < np; p++) {
    const q = (p + 1) % np;
    const ax = fp[5+p*2], az = fp[5+p*2+1];
    const bx = fp[5+q*2], bz = fp[5+q*2+1];
    area += ax*bz - bx*az;
    const L = Math.hypot(bx-ax, bz-az);
    if (L > bl) { bl = L; bi = p; }
  }
  if (bl < 6) return;
  const q = (bi + 1) % np;
  const ax = fp[5+bi*2], az = fp[5+bi*2+1];
  const bx = fp[5+q*2], bz = fp[5+q*2+1];
  const L = Math.hypot(bx-ax, bz-az) || 1;
  const ux = (bx-ax)/L, uz = (bz-az)/L;
  const sgn = area >= 0 ? 1 : -1;
  const nx = sgn*uz, nz = -sgn*ux;
  const rot = Math.atan2(-uz, ux);
  const nD = Math.max(2, Math.min(4, Math.floor(bl / 9)));
  for (let d = 0; d < nD; d++) {
    const t = (d + 0.5) / nD;
    const px = ax + (bx-ax)*t, pz = az + (bz-az)*t;
    // brána: tmavý panel 3,2 × 3,0 m, 4 cm pred lícom steny
    bldBox(dst, px + nx*0.04, baseY, pz + nz*0.04, 3.2, 3.0, 0.10, rot,
      0.30, 0.30, 0.31);
    // priečne rebro brány
    bldBox(dst, px + nx*0.055, baseY + 1.5, pz + nz*0.055, 3.24, 0.08, 0.06, rot,
      0.42, 0.42, 0.44);
    // betónový prah / nájazdová rampa pred bránou
    bldBox(dst, px + nx*0.85, baseY - 0.06, pz + nz*0.85, 3.4, 0.18, 1.5, rot,
      0.62, 0.61, 0.58);
  }
}

// HVAC JEDNOTKY (priemysel/obchody): kovové boxy s tmavým ventilátorovým
// roštom na plochej streche — priemyslová silueta z dialky. PIP test (bod musí
// ležať vnútri obrysu) ako pri ventiloch.
function pushHVAC(dst, cx, cz, pts, topY, wpad, dpad, area2, rng){
  if (area2 < 120) return;
  const want = area2 > 1600 ? 3 : (area2 > 700 ? 2 : 1);
  for (let q = 0; q < want; q++) {
    const px = cx + (rng()*2 - 1)*wpad*0.28, pz = cz + (rng()*2 - 1)*dpad*0.28;
    if (!pointInRing(px, pz, pts, 0)) continue;
    const rot = rng()*3.1416;
    bldBox(dst, px, topY - 0.02, pz, 1.6, 1.0, 1.0, rot, 0.55, 0.57, 0.60);
    // ventilátorový rošt (tmavá horná doska)
    bldBox(dst, px, topY + 0.98, pz, 1.3, 0.08, 0.8, rot, 0.22, 0.23, 0.25);
    // potrubie dovnútra strechy
    bldBox(dst, px, topY - 0.9, pz, 0.5, 0.9, 0.5, rot, 0.45, 0.46, 0.48);
  }
}

// BALKÓNY na panelákoch: doska + zábradlie na najdlhšej fasáde, každé
// podlažie. Smer von určuje orientácia obrysu (signed area v rovine XZ).
// Doska má farbu omietky, zábradlie kovový odtieň — obe idú do koša trimu
// (farba je vo vertex colors), takže žiadny ďalší draw call.
function pushBalconies(dstTrim, k, baseY, wv, floors, mc){
  const np = (k.fp.length - 5)/2;
  if(np < 3) return;
  let bi = 0, bl = 0;
  for(let p=0;p<np;p++){
    const q = (p+1)%np;
    const L = Math.hypot(k.fp[5+q*2]-k.fp[5+p*2], k.fp[5+q*2+1]-k.fp[5+p*2+1]);
    if(L > bl){ bl = L; bi = p; }
  }
  if(bl < 7) return;
  let area = 0;
  for(let p=0;p<np;p++){
    const q = (p+1)%np;
    area += k.fp[5+p*2]*k.fp[5+q*2+1] - k.fp[5+q*2]*k.fp[5+p*2+1];
  }
  const sgn = area >= 0 ? 1 : -1;
  const ax = k.fp[5+bi*2], az = k.fp[5+bi*2+1];
  const bx = k.fp[5+((bi+1)%np)*2], bz = k.fp[5+((bi+1)%np)*2+1];
  const ex = bx-ax, ez = bz-az, L = Math.hypot(ex, ez) || 1;
  const ux = ex/L, uz = ez/L;
  const nx = sgn*uz, nz = -sgn*ux;      // vonkajšia normála hrany
  const rot = Math.atan2(-uz, ux);      // lokálne X hrany = dĺžka balkóna
  const count = Math.max(1, Math.min(4, Math.floor(bl/5.5)));
  // strop podlaží 4 → 14: výškovky (h do 30 m) mali balkóny len na prvých štyroch
  // podlažíach a nad tým holú stenu. Guard pod posledným podlažím stráži,
  // aby zábradlie nepresiahlo korunu budovy.
  for(let f=1; f<floors; f++){
    const y = baseY + f*3.05;
    if(y + 1.6 > baseY + k.h) break;
    for(let c=0;c<count;c++){
      const t = (c + 0.5)/count;
      const px = ax + ex*t, pz = az + ez*t;
      // doska (3,4 m šírka, 1,60 m hĺbka, vyčnieva 0,72 m zo steny + spodná konzola);
      const bv = k.zone === 1 ? BALC_PANEL : wv;
      bldBox(dstTrim, px + nx*0.72, y, pz + nz*0.72, 3.40, 0.18, 1.60, rot,
        bv[0]*0.94, bv[1]*0.94, bv[2]*0.94);
      // Spodná vystužovacia konzola dosky balkóna
      bldBox(dstTrim, px + nx*0.72, y - 0.08, pz + nz*0.72, 3.00, 0.10, 1.20, rot,
        bv[0]*0.80, bv[1]*0.80, bv[2]*0.80);
      // ZÁBRADLIE ako 3D konštrukcia (GTA IV): masívny spodný panel + 5 stĺpikov + horná rúčka
      bldBox(dstTrim, px + nx*1.38, y + 0.405, pz + nz*1.38, 3.30, 0.45, 0.07, rot,
        mc[0], mc[1], mc[2]);
      for (let po = -2; po <= 2; po++) {
        const ox = ux*po*0.78, oz = uz*po*0.78;
        bldBox(dstTrim, px + ox + nx*1.38, y + 0.915, pz + oz + nz*1.38,
          0.05, 0.60, 0.05, rot, mc[0], mc[1], mc[2]);
      }
      bldBox(dstTrim, px + nx*1.38, y + 1.20, pz + nz*1.38, 3.30, 0.06, 0.07, rot,
        Math.min(1, mc[0]*1.25), Math.min(1, mc[1]*1.25), Math.min(1, mc[2]*1.25));
    }
  }
}

// ---------- FASÁDY: SKUTOČNÉ OTVORY V STENÁCH ----------
// Stena už nie je ExtrudeGeometry bez dier, pred ktorou visí tabuľa skla a sedem
// rámčekových boxov (72+ tri na okno, ~7M tri v meste). Každá hrana obrysu sa
// trianguluje ako stena s obdĺžnikovými otvormi: okolo otvoru ostávajú skutočné
// piliere, dovnútra vedie špaleta (4 steny s AO gradientom), sklo sedí 24–30 cm
// za lícom a rám je až pri skle. Triangulácia je presná (žiadne CSG), winding
// aj normály rieši bldTri, UV zostávajú v konvencii 1 jednotka = 8 m.
const FACADE_T = [0.30, 0.26, 0.18, 0.32, 0.24, 0.20];   // viditeľná hrúbka steny

function flatArea2(pts){
  let a = 0;
  for(let i=0;i<pts.length;i+=2){
    const j = (i+2)%pts.length;
    a += pts[i]*pts[j+1] - pts[j]*pts[i+1];
  }
  return a;
}

// Očista obrysu: OSM export má 43 obrysov s duplicitnými bodmi a 39 CW.
// Duplicity by vyrobili nulové hrany (NaN normály), preto sa zahadzujú.
// Ak obrys ostane degenerovaný, budova ide starou extrúziou bez otvorov.
function sanitizeRing(src){
  const out = [];
  for(let i=0;i<src.length;i+=2){
    const x = src[i], z = src[i+1], m = out.length;
    if(m >= 2){
      const dx = x-out[m-2], dz = z-out[m-1];
      if(dx*dx+dz*dz < 0.0025) continue;          // 5 cm
    }
    out.push(x, z);
  }
  while(out.length >= 4){
    const m = out.length;
    const dx = out[0]-out[m-2], dz = out[1]-out[m-1];
    if(dx*dx+dz*dz < 0.0025) out.length = m-2; else break;
  }
  if(out.length < 6) return null;
  const a2 = flatArea2(out);
  if(Math.abs(a2) < 2.0) return null;             // < 1 m²
  return { pts:out, n:out.length/2, sgn:a2 > 0 ? 1 : -1, area2:Math.abs(a2)/2 };
}

function facadeEdges(ring){
  const E = [];
  let acc = 0;
  for(let i=0;i<ring.n;i++){
    const j = (i+1)%ring.n;
    const ax = ring.pts[i*2], az = ring.pts[i*2+1];
    const bx = ring.pts[j*2], bz = ring.pts[j*2+1];
    const ex = bx-ax, ez = bz-az;
    const L = Math.hypot(ex, ez);
    if(L < 0.1) continue;
    const ux = ex/L, uz = ez/L;
    E.push({ ri:i, ax:ax, az:az, bx:bx, bz:bz, L:L, ux:ux, uz:uz,
      nx:ring.sgn*uz, nz:-ring.sgn*ux, acc:acc, holes:[] });
    acc += L;
  }
  return E;
}

// Rady okien podľa typu budovy. Rovnaké výšky ako predtým, aby balkóny a
// medziposchodové rímsy sedeli na okná; posledný rad je 0,75 m od koruny.
function facadeRows(k){
  const h = k.h, rows = [];
  if(k.zone === 1 || k.zone === 4){
    const fh = k.zone === 1 ? 3.05 : 3.2;
    for(let fy = 1.35; fy + 1.4 < h - 0.75; fy += fh) rows.push(fy);
  } else if(k.zone === 3){
    for(let fy = 1.35; fy + 1.6 < h - 0.75 && rows.length < 6; fy += 3.4) rows.push(fy);
  } else {
    if(h > 4.6) rows.push(1.35, 4.4); else rows.push(1.35);
    if(h > 7.5) rows.push(7.5);
  }
  if(!rows.length) rows.push(1.35);
  return rows;
}

// Rozvrh otvorov sa robí PRED stenou: najprv sa rezervuje vchod na najdlhšej
// hrane, potom okná. Každý otvor je obdĺžnik (u0,u1,y0,y1) v lokálnych
// súradniciach hrany; stena sa potom delí presne podľa nich. y je absolútne.
function planFacade(k, edges, baseY){
  const T = FACADE_T[k.zone] || 0.24;
  const plan = { edges:edges, T:T, topY:baseY + k.h, door:null };
  let doorEdge = null, bl = 0;
  if(k.zone === 0 || k.zone === 3 || k.zone === 4){
    for(const E of edges){ if(E.L > bl){ bl = E.L; doorEdge = E; } }
  }
  if(doorEdge && doorEdge.L >= 3.2){
    // Deterministický hash hrany: časť rodinných domov má namiesto vchodu
    // garážovú bránu (širšia, nižšia) — prízemie tak nie je stále rovnaké.
    const gh = Math.abs(Math.sin(doorEdge.ax*12.9898 + doorEdge.az*78.233)*43758.5453) % 1;
    const garage = k.zone === 0 && doorEdge.L > 7 && gh < 0.35;
    const dw = garage ? 2.5 : (k.zone === 4 ? 1.9 : (k.zone === 3 ? 1.35 : 1.25));
    const dh = garage ? 2.15 : (k.zone === 4 ? 2.5 : 2.25);
    const u0 = doorEdge.L/2 - dw/2, u1 = doorEdge.L/2 + dw/2;
    const door = { e:doorEdge, u0:u0, u1:u1, y0:baseY + 0.02,
      y1:baseY + Math.min(dh, k.h-0.9), kind:'door', shop:k.zone === 4, garage:garage };
    doorEdge.holes.push(door);
    plan.door = door;
  }
  // PRIEMYSEL (zóna 2): vlnitý plech bez otvorov — brány a HVAC nesú detail,
  // otvory v plechu by pôsobili ako diery do tmavne (staré správanie: žiadne okná)
  if(k.zone === 2) return plan;
  const rows = facadeRows(k);
  for(const E of edges){
    if(E.L < 2.6) continue;
    const nWin = Math.max(1, Math.min(8, Math.floor(E.L / 3.2)));
    const winW = k.zone === 1 ? 1.18 : (k.zone === 4 ? 1.10 : 1.06);
    for(let w=0; w<nWin; w++){
      const uc = E.L*(w+1)/(nWin+1);
      for(let ri=0; ri<rows.length; ri++){
        const shop = (k.zone === 4 && ri === 0);
        const ww = shop ? 1.55 : winW;
        const wh = shop ? 1.75 : (k.zone === 1 ? 1.35 : (k.zone === 3 ? 1.55 : 1.28));
        const y0 = baseY + (shop ? 0.55 : rows[ri]);
        const y1 = y0 + wh;
        if(y1 > baseY + k.h - 0.60) continue;
        const u0 = uc - ww/2, u1 = uc + ww/2;
        const m = Math.max(0.50, T + 0.10);
        if(u0 < m || u1 > E.L - m) continue;
        let bad = false;
        for(const h of E.holes){
          // prekryv musí byť aj VO ZVISLEJ osi: okná v tom istom stĺpci majú
          // identické u0/u1 v každom podlaží, takže test len podľa u by
          // povolil jedno jediné podlažie okien na fasáde
          if(u0 < h.u1 + 0.24 && u1 > h.u0 - 0.24 &&
             y0 < h.y1 + 0.24 && y1 > h.y0 - 0.24){ bad = true; break; }
        }
        if(bad) continue;
        E.holes.push({ e:E, u0:u0, u1:u1, y0:y0, y1:y1,
          kind:shop ? 'shop' : 'win', col:w, row:ri });
      }
    }
  }
  return plan;
}

// Trojuholník s FARBOU NA KAŽDOM VRCHOLE (špalety potrebujú AO gradient
// vonkajší líce -> vnútro otvoru). Winding sa opraví rovnako ako v bldTri.
function bldTriC(dst, p0, p1, p2, n,
  r0, g0, b0, r1, g1, b1, r2, g2, b2, u0, u1, u2, aoY){
  const e1x = p1[0]-p0[0], e1y = p1[1]-p0[1], e1z = p1[2]-p0[2];
  const e2x = p2[0]-p0[0], e2y = p2[1]-p0[1], e2z = p2[2]-p0[2];
  const cx = e1y*e2z - e1z*e2y, cy = e1z*e2x - e1x*e2z, cz = e1x*e2y - e1y*e2x;
  if(cx*n[0] + cy*n[1] + cz*n[2] < 0){
    let tp = p1; p1 = p2; p2 = tp;
    let tu = u1; u1 = u2; u2 = tu;
    const tr = r1, tg = g1, tb = b1;
    r1 = r2; g1 = g2; b1 = b2;
    r2 = tr; g2 = tg; b2 = tb;
  }
  const ps = [p0, p1, p2], uv = [u0, u1, u2];
  const rs = [r0, r1, r2], gs = [g0, g1, g2], bs = [b0, b1, b2];
  const vi = dst.v;
  for(let i=0;i<3;i++){
    dst.p.push(ps[i][0], ps[i][1], ps[i][2]);
    dst.n.push(n[0], n[1], n[2]);
    dst.u.push(uv[i][0], uv[i][1]);
    let f = 1;
    if(aoY !== undefined){
      let t = (ps[i][1] - aoY)/1.8;
      if(t < 0) t = 0; else if(t > 1) t = 1;
      f = 0.55 + 0.45*t;
    }
    dst.c.push(rs[i]*f, gs[i]*f, bs[i]*f);
    dst.i.push(vi+i);
  }
  dst.v += 3;
}
function bldQuadVC(dst, p0, p1, p2, p3, n,
  r0, g0, b0, r1, g1, b1, r2, g2, b2, r3, g3, b3, u0, u1, u2, u3){
  bldTriC(dst, p0, p1, p2, n, r0, g0, b0, r1, g1, b1, r2, g2, b2, u0, u1, u2);
  bldTriC(dst, p0, p2, p3, n, r0, g0, b0, r2, g2, b2, r3, g3, b3, u0, u2, u3);
}

function emitWallQuad(dst, E, u0, u1, y0, y1, cr, cg, cb, aoY){
  const K = UVK;
  const p0 = [E.ax + E.ux*u0, y0, E.az + E.uz*u0];
  const p1 = [E.ax + E.ux*u1, y0, E.az + E.uz*u1];
  const p2 = [E.ax + E.ux*u1, y1, E.az + E.uz*u1];
  const p3 = [E.ax + E.ux*u0, y1, E.az + E.uz*u0];
  bldQuadV(dst, p0, p1, p2, p3, [E.nx, 0, E.nz], cr, cg, cb,
    [(E.acc+u0)*K, y0*K], [(E.acc+u1)*K, y0*K],
    [(E.acc+u1)*K, y1*K], [(E.acc+u0)*K, y1*K], aoY);
}

// Špaleta: 4 steny otvoru od líca (d = 0) po sklo (d = -T). Vonkajší okraj je
// takmer plný jas steny, vnútorný 46 % — kontaktný tieň, ktorý robí hĺbku.
// Dvere nemajú parapet (chodí sa po zemi).
function emitReveal(dst, E, h, T, cr, cg, cb){
  const K = UVK;
  const u0 = h.u0, u1 = h.u1, y0 = h.y0, y1 = h.y1;
  const or_ = cr*0.92, og = cg*0.92, ob = cb*0.92;
  const ir = cr*0.46, ig = cg*0.46, ib = cb*0.46;
  const P = function(u, y, d){
    return [E.ax + E.ux*u + E.nx*d, y, E.az + E.uz*u + E.nz*d];
  };
  const U = function(u, y){ return [(E.acc+u)*K, y*K]; };
  bldQuadVC(dst, P(u0,y0,0), P(u0,y1,0), P(u0,y1,-T), P(u0,y0,-T),
    [E.ux, 0, E.uz], or_, og, ob, or_, og, ob, ir, ig, ib, ir, ig, ib,
    U(u0,y0), U(u0,y1), U(u0,y1), U(u0,y0));
  bldQuadVC(dst, P(u1,y0,0), P(u1,y1,0), P(u1,y1,-T), P(u1,y0,-T),
    [-E.ux, 0, -E.uz], or_, og, ob, or_, og, ob, ir, ig, ib, ir, ig, ib,
    U(u1,y0), U(u1,y1), U(u1,y1), U(u1,y0));
  bldQuadVC(dst, P(u0,y1,0), P(u1,y1,0), P(u1,y1,-T), P(u0,y1,-T),
    [0, -1, 0], or_, og, ob, or_, og, ob, ir, ig, ib, ir, ig, ib,
    U(u0,y1), U(u1,y1), U(u1,y1), U(u0,y1));
  if(h.kind !== 'door'){
    bldQuadVC(dst, P(u0,y0,0), P(u1,y0,0), P(u1,y0,-T), P(u0,y0,-T),
      [0, 1, 0], or_, og, ob, or_, og, ob, ir, ig, ib, ir, ig, ib,
      U(u0,y0), U(u1,y0), U(u1,y0), U(u0,y0));
  }
}

// Plochý obdĺžnik na fasáde v hĺbke d (rám, výplň, sklo).
function emitFrontQuad(dst, E, u0, u1, y0, y1, d, cr, cg, cb){
  const K = UVK;
  const p0 = [E.ax + E.ux*u0 + E.nx*d, y0, E.az + E.uz*u0 + E.nz*d];
  const p1 = [E.ax + E.ux*u1 + E.nx*d, y0, E.az + E.uz*u1 + E.nz*d];
  const p2 = [E.ax + E.ux*u1 + E.nx*d, y1, E.az + E.uz*u1 + E.nz*d];
  const p3 = [E.ax + E.ux*u0 + E.nx*d, y1, E.az + E.uz*u0 + E.nz*d];
  bldQuadV(dst, p0, p1, p2, p3, [E.nx, 0, E.nz], cr, cg, cb,
    [u0*K, y0*K], [u1*K, y0*K], [u1*K, y1*K], [u0*K, y1*K]);
}

function emitGlass(dstGlass, E, h, T, cr, cg, cb){
  const inset = h.kind === 'shop' ? 0.025 : 0.050;
  emitFrontQuad(dstGlass, E, h.u0 + inset, h.u1 - inset,
    h.y0 + inset, h.y1 - inset, -(T-0.030), cr, cg, cb);
}

// Rám okna: 4 pásky + mulliony, všetko ploché pri skle (12 tri namiesto 80).
function emitFrame(dstTrim, E, h, T, wv){
  const d = -(T-0.055), fw = 0.055;
  const u0 = h.u0 + 0.025, u1 = h.u1 - 0.025;
  const y0 = h.y0 + 0.025, y1 = h.y1 - 0.025;
  const cr = wv[0]*0.80, cg = wv[1]*0.80, cb = wv[2]*0.80;
  emitFrontQuad(dstTrim, E, u0, u0+fw, y0, y1, d, cr, cg, cb);
  emitFrontQuad(dstTrim, E, u1-fw, u1, y0, y1, d, cr, cg, cb);
  emitFrontQuad(dstTrim, E, u0, u1, y0, y0+fw, d, cr, cg, cb);
  emitFrontQuad(dstTrim, E, u0, u1, y1-fw, y1, d, cr, cg, cb);
  if(h.kind !== 'door'){
    const mr = wv[0]*0.62, mg = wv[1]*0.62, mb = wv[2]*0.62;
    const uc = (u0+u1)*0.5;
    emitFrontQuad(dstTrim, E, uc-0.018, uc+0.018, y0, y1, d-0.004, mr, mg, mb);
    if(h.y1 - h.y0 > 1.0){
      const ym = (y0+y1)*0.5;
      emitFrontQuad(dstTrim, E, u0, u1, ym-0.018, ym+0.018, d-0.004, mr, mg, mb);
    }
  }
}

// Vchod: plné dvere (domy) alebo presklené (obchody), plus rám a prah.
// Skutočný otvor je už v stene, takže dvere sú 25 cm vnútri.
function emitDoorLeaf(dstTrim, dstGlass, E, h, T, wv){
  const d = -(T-0.075);
  const u0 = h.u0 + 0.055, u1 = h.u1 - 0.055;
  const y0 = h.y0 + 0.02, y1 = h.y1 - 0.04;
  if(h.shop){
    emitFrontQuad(dstGlass, E, u0, u1, y0, y1, d, 0.44, 0.58, 0.68);
    const uc = (u0+u1)*0.5;
    emitFrontQuad(dstTrim, E, uc-0.028, uc+0.028, y0, y1, d-0.005,
      wv[0]*0.62, wv[1]*0.62, wv[2]*0.62);
  } else if(h.garage){
    // Plechová garážová brána: tmavý plech + vodorovné rebrá a madlo.
    emitFrontQuad(dstTrim, E, u0, u1, y0, y1, d, 0.30, 0.31, 0.33);
    for(let yy = y0 + 0.16; yy < y1 - 0.10; yy += 0.26)
      emitFrontQuad(dstTrim, E, u0 + 0.02, u1 - 0.02, yy, yy + 0.055, d - 0.004,
        0.22, 0.23, 0.25);
    emitFrontQuad(dstTrim, E, (u0+u1)*0.5 - 0.16, (u0+u1)*0.5 + 0.16,
      y0 + 0.32, y0 + 0.38, d - 0.008, 0.62, 0.58, 0.45);
  } else {
    emitFrontQuad(dstTrim, E, u0, u1, y0, y1, d, 0.235, 0.175, 0.125);
    emitFrontQuad(dstTrim, E, u1-0.12, u1-0.06, y0+1.00, y0+1.05, d-0.006,
      0.55, 0.50, 0.35);                                   // kľučka
  }
  const fr = 0.05;
  const cr = wv[0]*0.55, cg = wv[1]*0.55, cb = wv[2]*0.55;
  emitFrontQuad(dstTrim, E, u0-fr, u0, y0, y1, d-0.01, cr, cg, cb);
  emitFrontQuad(dstTrim, E, u1, u1+fr, y0, y1, d-0.01, cr, cg, cb);
  emitFrontQuad(dstTrim, E, u0-fr, u1+fr, y1, y1+fr, d-0.01, cr, cg, cb);
}

// Vonkajší obklad vchodu (kamenné ostenie), stupienok, strieška/markíza.
// Nič nezakrýva otvor — je to OKOLO neho, takže hĺbka ostáva vidieť.
function pushEntranceDetails(dst, E, door, k, wv){
  const rot = Math.atan2(-E.uz, E.ux);
  const uc = (door.u0 + door.u1)/2;
  const px = E.ax + E.ux*uc, pz = E.az + E.uz*uc;
  const dw = door.u1 - door.u0, dh = door.y1 - k.baseY;
  const or_ = wv[0]*0.78, og = wv[1]*0.78, ob = wv[2]*0.78;
  for(const s of [-1, 1]){
    bldBox(dst, px + E.ux*s*(dw*0.5+0.10) + E.nx*0.05, k.baseY,
      pz + E.uz*s*(dw*0.5+0.10) + E.nz*0.05, 0.18, dh+0.24, 0.20, rot,
      or_, og, ob);
  }
  bldBox(dst, px + E.nx*0.05, k.baseY + dh + 0.04, pz + E.nz*0.05,
    dw + 0.38, 0.20, 0.24, rot, or_, og, ob);
  bldBox(dst, px + E.nx*0.28, k.baseY - 0.02, pz + E.nz*0.28,
    dw + 0.50, 0.16, 0.56, rot, or_*0.94, og*0.94, ob*0.94);
  if(k.zone === 0 || k.zone === 3){
    bldBox(dst, px + E.nx*0.50, k.baseY + dh + 0.30, pz + E.nz*0.50,
      dw + 0.80, 0.09, 0.92, rot, wv[0]*0.56, wv[1]*0.56, wv[2]*0.56);
    for(const s of [-1, 1]){
      bldBox(dst, px + E.ux*s*(dw*0.32) + E.nx*0.28, k.baseY + dh + 0.16,
        pz + E.uz*s*(dw*0.32) + E.nz*0.28, 0.08, 0.22, 0.45, rot,
        wv[0]*0.50, wv[1]*0.50, wv[2]*0.50);
    }
  } else if(k.zone === 4 && dw > 1.4){
    bldBox(dst, px + E.nx*0.42, k.baseY + dh + 0.24, pz + E.nz*0.42,
      dw + 1.30, 0.10, 0.86, rot, wv[0]*0.58, wv[1]*0.58, wv[2]*0.60);
  }
}

// Okenice: striedavo na domoch a historických budovách, 2 dosky vedľa okna.
function pushShutters(dst, E, h, wv, seed){
  if(((h.col + h.row + seed) % 3) !== 0) return;
  const rot = Math.atan2(-E.uz, E.ux);
  const uc = (h.u0 + h.u1)*0.5;
  const px = E.ax + E.ux*uc, pz = E.az + E.uz*uc;
  const ww = h.u1 - h.u0, wh = h.y1 - h.y0;
  const cr = 0.33, cg = 0.42, cb = 0.31;
  for(const s of [-1, 1]){
    bldBox(dst, px + E.ux*s*(ww*0.5+0.10) + E.nx*0.03, h.y0 + 0.02,
      pz + E.uz*s*(ww*0.5+0.10) + E.nz*0.03,
      0.16, wh-0.04, 0.05, rot, cr, cg, cb);
  }
}

// ŽALÚZIE / ZÁCLONY za sklom: každé okno dostane deterministicky inú výplň,
// takže ulica nie je mriežka rovnakých čiernych dier. Rolovacia žalúzia je
// stiahnutá z vrchu (0–70 %), záclony sú dva zvislé pásy po bokoch. Všetko
// ide do trimu, ktorý je v chunku už zlúčený — nula draw callov navyše.
function pushWindowDressing(dst, E, h, T, wv, seed){
  if(h.kind !== 'win') return;
  const pick = (h.col*17 + h.row*29 + E.ri*13 + seed*7) % 100;
  const u0 = h.u0 + 0.045, u1 = h.u1 - 0.045;
  const y0 = h.y0 + 0.05, y1 = h.y1 - 0.04;
  const d = -(T - 0.005);              // 2,5 cm ZA sklom (sklo je na -(T-0.03))
  if(pick < 46){
    // rolovacia žalúzia: svetlá látka, tmavá lišta na spodku
    const drop = 0.22 + ((pick * 7) % 11) / 18;     // 22–83 % výšky okna
    const yb = y1 - (y1 - y0) * Math.min(0.86, drop);
    const tone = pick % 3 === 0 ? [0.74, 0.71, 0.61] : (pick % 3 === 1 ? [0.62, 0.66, 0.63] : [0.80, 0.77, 0.66]);
    emitFrontQuad(dst, E, u0, u1, yb, y1, d, tone[0], tone[1], tone[2]);
    emitFrontQuad(dst, E, u0, u1, yb, yb + 0.035, d - 0.004,
      tone[0]*0.55, tone[1]*0.55, tone[2]*0.55);
  } else if(pick < 72){
    // záclony: dva zvislé pásy, teplá krémová látka
    const cw = (u1 - u0) * (0.15 + ((pick % 5) * 0.02));
    emitFrontQuad(dst, E, u0, u0 + cw, y0, y1, d, 0.78, 0.72, 0.61);
    emitFrontQuad(dst, E, u1 - cw, u1, y0, y1, d, 0.78, 0.72, 0.61);
  } else if(pick < 82){
    // tmavá látka / tienenie (presvitá len obrys)
    emitFrontQuad(dst, E, u0, u1, y0, y1, d, 0.22, 0.24, 0.26);
  }
}

// PANELOVÉ ŠKÁRY: panelák nie je hladká stena — zvislé styčné škáry po ~2,8 m
// a jemný reliéf. Idú do trimu (rovnaký materiál ako rímsy), takže chunk ostáva
// jeden mesh. Hĺbka 2 cm drží tieň aj pri nízkom slnku.
function pushPanelSeams(dst, E, k, topY, wv){
  if(E.L < 5.5) return;
  const rot = Math.atan2(-E.uz, E.ux);
  const cr = wv[0]*0.70, cg = wv[1]*0.70, cb = wv[2]*0.70;
  for(let u = 2.8; u < E.L - 1.2; u += 2.8){
    // Škára nesmie preťať okno — panel je medzi otvormi, nie cez sklo.
    let inHole = false;
    for(let hi = 0; hi < E.holes.length; hi++){
      const h = E.holes[hi];
      if(u > h.u0 - 0.12 && u < h.u1 + 0.12){ inHole = true; break; }
    }
    if(inHole) continue;
    const px = E.ax + E.ux*u + E.nx*0.012;
    const pz = E.az + E.uz*u + E.nz*0.012;
    bldBox(dst, px, k.baseY + 0.1, pz, 0.045, k.h - 0.2, 0.035, rot, cr, cg, cb);
  }
}

// MARKÍZA nad výkladom: striedavé pruhy látky + zvesená valanca. Pruhy idú
// po šírke výkladu, hĺbka 0,62 m. Do trimu = žiadny draw call navyše.
function pushShopAwning(dst, E, h, wv){
  const rot = Math.atan2(-E.uz, E.ux);
  const uc = (h.u0 + h.u1)*0.5;
  const px = E.ax + E.ux*uc, pz = E.az + E.uz*uc;
  const ww = (h.u1 - h.u0) + 0.50;
  const ay = h.y1 + 0.30;
  const segs = 3;
  for(let a=0;a<segs;a++){
    const ox = ((a + 0.5)/segs - 0.5)*ww;
    const st = (a % 2) ? [0.42, 0.12, 0.10] : [0.76, 0.71, 0.60];
    bldBox(dst, px + E.ux*ox + E.nx*0.31, ay, pz + E.uz*ox + E.nz*0.31,
      ww/segs, 0.055, 0.62, rot, st[0], st[1], st[2]);
  }
  bldBox(dst, px + E.nx*0.60, ay - 0.14, pz + E.nz*0.60,
    ww, 0.26, 0.045, rot, 0.44, 0.13, 0.11);
}

// Vonkajšia parapetná doska: vyčnieva 19 cm, takže vrhá tieň pod okno.
function emitSill(dst, E, h, wv){
  const rot = Math.atan2(-E.uz, E.ux);
  const uc = (h.u0 + h.u1)*0.5;
  const px = E.ax + E.ux*uc, pz = E.az + E.uz*uc;
  bldBox(dst, px + E.nx*0.06, h.y0 - 0.09, pz + E.nz*0.06,
    (h.u1-h.u0) + 0.24, 0.13, 0.26, rot,
    wv[0]*0.94, wv[1]*0.94, wv[2]*0.94);
}

// Stena s otvormi: zvislé pásy medzi otvormi + vodorovné medzi radmi.
function pushFacadeWalls(dstWall, dstTrim, dstGlass, plan, k, wv, baseY, yb){
  const T = plan.T, topY = plan.topY;
  for(const E of plan.edges){
    if(!E.holes.length){
      emitWallQuad(dstWall, E, 0, E.L, yb, topY, wv[0], wv[1], wv[2], baseY);
      continue;
    }
    const cuts = [0, E.L];
    for(const h of E.holes){ cuts.push(h.u0, h.u1); }
    cuts.sort(function(a,b){ return a-b; });
    for(let ci=0; ci<cuts.length-1; ci++){
      const uA = cuts[ci], uB = cuts[ci+1];
      if(uB - uA < 0.02) continue;
      const col = [];
      for(const h of E.holes){
        if(h.u0 >= uA-0.01 && h.u1 <= uB+0.01) col.push(h);
      }
      col.sort(function(a,b){ return a.y0-b.y0; });
      let y = yb;
      for(const h of col){
        if(h.y0 > y+0.005) emitWallQuad(dstWall, E, uA, uB, y, h.y0,
          wv[0], wv[1], wv[2], baseY);
        if(h.y1 > y) y = h.y1;
      }
      if(topY > y+0.005) emitWallQuad(dstWall, E, uA, uB, y, topY,
        wv[0], wv[1], wv[2], baseY);
    }
    for(const h of E.holes){
      emitReveal(dstWall, E, h, T, wv[0], wv[1], wv[2]);
      // zadná stena otvoru: tmavá doska kúsok za špaletou uzatvára interiér.
      // Steny sú jednostranné (backface culling) — bez tejto dosky by sa cez
      // škáry okolo skla a rámov videlo "cez" budovu na opačnú stranu mapy.
      emitFrontQuad(dstWall, E, h.u0, h.u1, h.y0, h.y1, -(T+0.02),
        wv[0]*0.13, wv[1]*0.13, wv[2]*0.13);
      emitFrame(dstTrim, E, h, T, wv);
      const j = ((E.ri*7 + h.col*11 + h.row*5) % 9) / 100;
      emitGlass(dstGlass, E, h, T, 0.40 + j, 0.54 + j, 0.64 + j);
      // Žalúzie/záclony za sklom — deterministicky podľa okna a budovy.
      pushWindowDressing(dstTrim, E, h, T, wv, ((k.x*13 + k.z*7) | 0) & 1023);
      if(h.kind === 'door'){
        emitDoorLeaf(dstTrim, dstGlass, E, h, T, wv);
        pushEntranceDetails(dstTrim, E, h, k, wv);
      } else {
        emitSill(dstTrim, E, h, wv);
        // Markíza nad časťou výkladov (obchody) — striedavé pruhy látky.
        if(h.kind === 'shop' && ((h.col + h.row + E.ri) % 3 !== 1))
          pushShopAwning(dstTrim, E, h, wv);
        if(k.zone === 0 || k.zone === 3) pushShutters(dstTrim, E, h, wv,
          (k.zone === 3 ? 1 : 0));
      }
    }
    // Panelák: zvislé styčné škáry prefabrikovaných panelov.
    if(k.zone === 1) pushPanelSeams(dstTrim, E, k, topY, wv);
  }
}

// ---------- PLOCHÁ CAP NAD ĽUBOVOĽNÝM OBrysom ----------
// Extrúzia dávala horný cap zadarmo (group 0); pri ručných stenách s otvormi
// ho treba triangulovať samostatne. Dolná cap sa NEVYHADZUJE len preto, že:
// je trvale pod terénom (sink > prevýšenie + 0,6 m), takže ju nikto nevidí —
// šetrí to trianguláciu aj trojuholníky.
function pushRingCaps(dst, pts, yTop, rv){
  const n = pts.length/2;
  if(n < 3) return;
  const contour = [];
  for(let i=0;i<n;i++) contour.push(new THREE.Vector2(pts[i*2], pts[i*2+1]));
  const tris = THREE.ShapeUtils.triangulateShape(contour, []);
  if(!tris || !tris.length) return;
  const K = UVK;
  for(let t=0;t<tris.length;t++){
    const a = tris[t][0], b = tris[t][1], c = tris[t][2];
    bldTri(dst,
      [pts[a*2], yTop, pts[a*2+1]], [pts[b*2], yTop, pts[b*2+1]],
      [pts[c*2], yTop, pts[c*2+1]], [0, 1, 0], rv[0], rv[1], rv[2],
      [pts[a*2]*K, pts[a*2+1]*K], [pts[b*2]*K, pts[b*2+1]*K],
      [pts[c*2]*K, pts[c*2+1]*K]);
  }
}

// ---------- ZLOŽITÉ STRECHY: VALBOVÁ (HIP) NAD NEPRAVIDELNÝM OBRYSOM ----------
// Obdĺžniky rieši pushGableRoof; L-tvary, U-tvary a polygonálne obrysy dostanú
// valbovú strechu: opakované mitrované vsuvky obrysu, medzi nimi šikmé pásy.
// Keď sa vsuvka zlomí (self-intersekcia), zvyšok sa zakryje plochým vrcholom.
// Výsledok je vždy uzavretý, takže do interiéru nevidno.
function ringOk(flat, sgn){
  const n = flat.length/2;
  if(n < 3) return false;
  const a2 = flatArea2(flat);
  if(a2 === 0 || (a2 > 0 ? 1 : -1) !== sgn) return false;
  for(let i=0;i<n;i++){
    const j = (i+1)%n;
    if(Math.hypot(flat[j*2]-flat[i*2], flat[j*2+1]-flat[i*2+1]) < 0.04) return false;
  }
  return true;
}

function pushHipRoof(dstRoof, dstTrim, pts, sgn, topY, wv, rv, rng){
  const K = UVK;
  const R0 = ringOut(pts, 0.28);
  let flat = [];
  for(let i=0;i<R0.rx.length;i++) flat.push(R0.rx[i], R0.rz[i]);
  let mnx = 1e18, mxx = -1e18, mnz = 1e18, mxz = -1e18;
  for(let i=0;i<flat.length;i+=2){
    if(flat[i] < mnx) mnx = flat[i];
    if(flat[i] > mxx) mxx = flat[i];
    if(flat[i+1] < mnz) mnz = flat[i+1];
    if(flat[i+1] > mxz) mxz = flat[i+1];
  }
  const minExt = Math.max(1.2, Math.min(mxx-mnx, mxz-mnz));
  const steps = Math.max(2, Math.min(4, Math.round(minExt/2.4)));
  const stepIn = Math.min(minExt*0.42, 2.6) / steps;
  const stepUp = stepIn*0.62;
  let y = topY, prev = flat;
  for(let s=0;s<steps;s++){
    const R = ringOut(prev, -stepIn);
    const nx = [];
    for(let i=0;i<R.rx.length;i++) nx.push(R.rx[i], R.rz[i]);
    if(!ringOk(nx, sgn)){
      break;
    }
    const y2 = y + stepUp, n = prev.length/2;
    for(let i=0;i<n;i++){
      const j = (i+1)%n;
      const ax = prev[i*2], az = prev[i*2+1];
      const bx = prev[j*2], bz = prev[j*2+1];
      const cx = nx[j*2], cz = nx[j*2+1];
      const dx2 = nx[i*2], dz2 = nx[i*2+1];
      const ex = bx-ax, ez = bz-az;
      const sx = dx2-ax, sy = stepUp, sz = dz2-az;
      let nX = -ez*sy, nY = ez*sx-ex*sz, nZ = ex*sy;
      const nl = Math.hypot(nX, nY, nZ) || 1;
      nX /= nl; nY /= nl; nZ /= nl;
      if(nY < 0){ nX = -nX; nY = -nY; nZ = -nZ; }
      bldQuadV(dstRoof, [ax, y, az], [bx, y, bz], [cx, y2, cz], [dx2, y2, dz2],
        [nX, nY, nZ], rv[0], rv[1], rv[2],
        [0, y*K], [Math.hypot(ex, ez)*K, y*K],
        [Math.hypot(ex, ez)*K, y2*K], [0, y2*K], topY);
      // podhľad prvého pásu: odkvap vyčnieva 28 cm pred stenu, takže z ulice je
      // pod ním vidieť spodok pásu — bez tejto plochy by tam bola diera dovnútra
      // (ten istý detail rieši pushGableRoof ako "podhľad pod okapom")
      if(s === 0){
        bldQuadV(dstRoof, [ax, y, az], [bx, y, bz], [cx, y2, cz], [dx2, y2, dz2],
          [-nX, -nY, -nZ], rv[0]*0.70, rv[1]*0.70, rv[2]*0.70,
          [0, y*K], [Math.hypot(ex, ez)*K, y*K],
          [Math.hypot(ex, ez)*K, y2*K], [0, y2*K]);
      }
    }
    // odkvapová lišta na vonkajšom obvode (iba prvý pás)
    if(s === 0){
      for(let i=0;i<flat.length/2;i++){
        const j2 = (i+1)%(flat.length/2);
        const gx = (flat[i*2]+flat[j2*2])/2, gz = (flat[i*2+1]+flat[j2*2+1])/2;
        const gl = Math.hypot(flat[j2*2]-flat[i*2], flat[j2*2+1]-flat[i*2+1]);
        bldBox(dstTrim, gx, topY-0.10, gz, gl+0.04, 0.12, 0.14,
          Math.atan2(-(flat[j2*2+1]-flat[i*2+1]), flat[j2*2]-flat[i*2]),
          0.34, 0.36, 0.38);
      }
    }
    prev = nx; y = y2;
  }
  // vrchol: plochý uzáver zvyšku (valbová strecha má malý hrebeň/plošinu).
  // Ťažisko počítame VONKU z bloku — komínový loop ho potrebuje aj vtedy, keď
  // sa vsuvka skorej zlomí a plošina nepochádza z triangulácie.
  const n2 = prev.length/2;
  let cx = 0, cz = 0;
  for(let i=0;i<n2;i++){ cx += prev[i*2]; cz += prev[i*2+1]; }
  cx /= n2; cz /= n2;
  if(n2 >= 3){
    for(let i=0;i<n2;i++){
      const j = (i+1)%n2;
      bldTri(dstRoof, [prev[i*2], y, prev[i*2+1]], [prev[j*2], y, prev[j*2+1]],
        [cx, y, cz], [0, 1, 0], rv[0]*0.92, rv[1]*0.92, rv[2]*0.92,
        [prev[i*2]*K, prev[i*2+1]*K], [prev[j*2]*K, prev[j*2+1]*K],
        [cx*K, cz*K]);
    }
  }
  // komín na plošine (deterministicky, 1–2 podľa plochy)
  const nCh = pts.length/2 > 8 ? 2 : 1;
  for(let q=0;q<nCh;q++){
    const i = Math.floor(rng()*n2);
    const px = prev[i*2]*0.55 + cx*0.45, pz = prev[i*2+1]*0.55 + cz*0.45;
    bldBox(dstTrim, px, y-0.5, pz, 0.9, 1.5, 0.9, -rng()*0.6,
      wv[0]*0.86, wv[1]*0.86, wv[2]*0.86);
  }
}

// ---------- FALLBACK: STARÉ OKNÁ BEZ OTVOROV ----------
// Používajú sa len pre degenerované obrysy, ktoré sanitizeRing() odmietne.
// OKNÁ ako skutočná 3D geometria: výrez v stene + rám + parapet + nadpražie.
// Doteraz boli okná len natreté na fasáde (winGrid textúra) — pri blízkom pohľade
// boli úplne ploché. Teraz každé okno dostane skutočnú hĺbku: výrez 12 cm do
// steny, parapet vyčnievajúci 4 cm a nadpražie 3 cm. Všetko ide do koša trimu,
// takže žiadny ďalší draw call.
function pushGlassPane(dst, px, py, pz, ux, uz, nx, nz, width, height, recess) {
  // OSM stena je zlúčená extrúzia bez otvorov. Tabuľa preto sedí 1,4 cm pred
  // lícom (aby ju nezakryla), no 2,6 cm za rámom; vizuálne je zapustená a
  // zároveň nevzniká z-fighting s fasádou.
  const hx = width / 2;
  const lip = Math.min(0.020, recess * 0.18);
  const x = px + nx * lip, z = pz + nz * lip;
  const p0 = [x - ux * hx, py, z - uz * hx];
  const p1 = [x + ux * hx, py, z + uz * hx];
  const p2 = [x + ux * hx, py + height, z + uz * hx];
  const p3 = [x - ux * hx, py + height, z - uz * hx];
  bldQuadV(dst, p0, p1, p2, p3, [nx, 0, nz], 0.42, 0.58, 0.70,
    [0, 0], [width * UVK, 0], [width * UVK, height * UVK], [0, height * UVK]);
}

function pushEntrance(dstTrim, dstGlass, k, baseY, wv) {
  const fp = k.fp;
  const np = (fp.length - 5) / 2;
  let area = 0, bi = -1, longest = 0;
  for (let p = 0; p < np; p++) {
    const q = (p + 1) % np;
    const ax = fp[5 + p * 2], az = fp[5 + p * 2 + 1];
    const bx = fp[5 + q * 2], bz = fp[5 + q * 2 + 1];
    area += ax * bz - bx * az;
    const len = Math.hypot(bx - ax, bz - az);
    if (len > longest) { longest = len; bi = p; }
  }
  if (bi < 0 || longest < 3.2) return;
  const q = (bi + 1) % np;
  const ax = fp[5 + bi * 2], az = fp[5 + bi * 2 + 1];
  const bx = fp[5 + q * 2], bz = fp[5 + q * 2 + 1];
  const len = Math.hypot(bx - ax, bz - az) || 1;
  const ux = (bx - ax) / len, uz = (bz - az) / len;
  const sign = area >= 0 ? 1 : -1;
  const nx = sign * uz, nz = -sign * ux;
  const rot = Math.atan2(-uz, ux);
  const px = (ax + bx) * 0.5, pz = (az + bz) * 0.5;
  const doorW = k.zone === 4 ? 2.5 : 1.45;
  const doorH = k.zone === 4 ? 2.65 : 2.25;
  bldBox(dstTrim, px + nx * 0.05, baseY, pz + nz * 0.05, doorW + 0.32, 0.14, 0.18, rot,
    wv[0] * 0.72, wv[1] * 0.72, wv[2] * 0.72);
  bldBox(dstTrim, px + ux * (doorW * 0.5 + 0.09) + nx * 0.05, baseY, pz + uz * (doorW * 0.5 + 0.09) + nz * 0.05,
    0.14, doorH + 0.22, 0.20, rot, wv[0] * 0.78, wv[1] * 0.78, wv[2] * 0.78);
  bldBox(dstTrim, px - ux * (doorW * 0.5 + 0.09) + nx * 0.05, baseY, pz - uz * (doorW * 0.5 + 0.09) + nz * 0.05,
    0.14, doorH + 0.22, 0.20, rot, wv[0] * 0.78, wv[1] * 0.78, wv[2] * 0.78);
  bldBox(dstTrim, px + nx * 0.08, baseY + doorH + 0.05, pz + nz * 0.08,
    doorW + 0.46, 0.22, 0.36, rot, wv[0] * 0.78, wv[1] * 0.78, wv[2] * 0.78);
  if (k.zone === 4 || k.zone === 3) {
    bldBox(dstTrim, px + nx * 0.42, baseY + doorH + 0.28, pz + nz * 0.42,
      doorW + 0.90, 0.10, 0.86, rot, wv[0] * 0.62, wv[1] * 0.62, wv[2] * 0.62);
  }
  // Malá strieška nad vchodom domov/historických budov (stredoeurópsky detail).
  if (k.zone === 0 || k.zone === 3) {
    bldBox(dstTrim, px + nx * 0.52, baseY + doorH + 0.34, pz + nz * 0.52,
      doorW + 0.70, 0.08, 0.95, rot, wv[0] * 0.56, wv[1] * 0.56, wv[2] * 0.56);
    // bočné konzolky striešky
    bldBox(dstTrim, px + ux * (doorW * 0.32) + nx * 0.30, baseY + doorH + 0.18, pz + uz * (doorW * 0.32) + nz * 0.30,
      0.08, 0.22, 0.45, rot, wv[0] * 0.50, wv[1] * 0.50, wv[2] * 0.50);
    bldBox(dstTrim, px - ux * (doorW * 0.32) + nx * 0.30, baseY + doorH + 0.18, pz - uz * (doorW * 0.32) + nz * 0.30,
      0.08, 0.22, 0.45, rot, wv[0] * 0.50, wv[1] * 0.50, wv[2] * 0.50);
  }
  pushGlassPane(dstGlass, px, baseY + 0.10, pz, ux, uz, nx, nz, doorW - 0.10, doorH - 0.18, 0.135);
}

function pushWindows(dst, dstGlass, k, baseY, h, wv) {
  const fp = k.fp;
  const np = (fp.length - 5) / 2;
  if (np < 3) return;
  // signed area pre vonkajšiu normálu
  let area = 0;
  for (let p = 0; p < np; p++) {
    const q = (p + 1) % np;
    area += fp[5 + p * 2] * fp[5 + q * 2 + 1] - fp[5 + q * 2] * fp[5 + p * 2 + 1];
  }
  const sgn = area >= 0 ? 1 : -1;
  const WIN_W = 1.05, WIN_H = 1.25, RECESS = 0.20;
  // RADY OKIEN PODĽA TYPU BUDOVY. Doteraz mali všetky budovy najviac 3 rady
  // (1,35 / 4,4 / 7,5 m) — panelák s 30 m fasády mal teda 22 m prázdnej omietky.
  // Teraz: paneláky (1) a obchody (4) rady PO PODLAŽÍACH (3,05 / 3,2 m),
  // historické (3) po 3,4 m (strop vyšší), domy (0) a technické (5) nechajú
  // pôvodnú riedku mriežku. Parter zostáva na 1,35 m (výška výkladu/dverí).
  const rows = [];
  if (k.zone === 1 || k.zone === 4) {
    const fh = k.zone === 1 ? 3.05 : 3.2;
    for (let fy = 1.35; fy + WIN_H < h - 1.0; fy += fh) rows.push(fy);
    if (!rows.length) rows.push(1.35);
  } else if (k.zone === 3) {
    for (let fy = 1.35; fy + WIN_H < h - 1.0 && rows.length < 6; fy += 3.4) rows.push(fy);
    if (!rows.length) rows.push(1.35);
  } else {
    if (h > 4.6) rows.push(1.35, 4.4); else rows.push(1.35);
    if (h > 7.5) rows.push(7.5);
  }
  for (let p = 0; p < np; p++) {
    const q = (p + 1) % np;
    const ax = fp[5 + p * 2], az = fp[5 + p * 2 + 1];
    const bx = fp[5 + q * 2], bz = fp[5 + q * 2 + 1];
    const ex = bx - ax, ez = bz - az;
    const len = Math.hypot(ex, ez);
    if (len < 2.6) continue;
    const ux = ex / len, uz = ez / len;
    const nl = len;
    const nxo = (sgn * ez) / nl, nzo = -(sgn * ex) / nl; // vonkajšia normála
    const rot = Math.atan2(-uz, ux);
    // viac okien na dlhú fasádu (strop 4 → 6): 30 m stena paneláku tak nedostane
    // 4 osamotené okná, ale pravidelnú ulicu okien po celom obvode
    const nWin = Math.max(1, Math.min(6, Math.floor(len / 2.6)));
    for (let w = 0; w < nWin; w++) {
      const t = (w + 1) / (nWin + 1);
      const px = ax + ex * t;
      const pz = az + ez * t;
      for (let ri = 0; ri < rows.length; ri++) {
        const wy = baseY + rows[ri];
        if (wy + WIN_H > baseY + h - 0.4) continue;
        // shopfront na prízemí obchodov: väčšie sklo/výklad
        const isShopFront = (k.zone === 4 && ri === 0);
        const WW = isShopFront ? 1.55 : WIN_W;
        const WH = isShopFront ? 1.75 : WIN_H;
        const wy0 = isShopFront ? (baseY + 0.55) : wy;
        if (wy0 + WH > baseY + h - 0.4) continue;
        // (výrez ponechaný textúre okna - pridávame len rám, aby ostala viditeľná maľba skla)
        // parapet (vyčnieva von, svetlá omietka)
        pushGlassPane(dstGlass, px, wy0, pz, ux, uz, nxo, nzo, WW - 0.08, WH - 0.08, RECESS);
        bldBox(dst, px + nxo * 0.05, wy0 - 0.07, pz + nzo * 0.05,
          WW + 0.22, 0.14, 0.22, rot,
          wv[0] * 0.92, wv[1] * 0.92, wv[2] * 0.92);
        // nadpražie (kvapnica)
        bldBox(dst, px + nxo * 0.05, wy0 + WH + 0.03, pz + nzo * 0.05,
          WW + 0.22, 0.10, 0.20, rot,
          wv[0] * 0.92, wv[1] * 0.92, wv[2] * 0.92);
        bldBox(dst, px + nxo * 0.09, wy0 + WH - 0.01, pz + nzo * 0.09,
          WW + 0.26, 0.04, 0.08, rot,
          wv[0] * 0.80, wv[1] * 0.80, wv[2] * 0.80);
        // bočné jamby
        bldBox(dst, px + ux * (WW / 2 + 0.03) + nxo * 0.05, wy0 + WH / 2, pz + uz * (WW / 2 + 0.03) + nzo * 0.05,
          0.10, WH, 0.14, rot, wv[0] * 0.88, wv[1] * 0.88, wv[2] * 0.88);
        bldBox(dst, px - ux * (WW / 2 + 0.03) + nxo * 0.05, wy0 + WH / 2, pz - uz * (WW / 2 + 0.03) + nzo * 0.05,
          0.10, WH, 0.14, rot, wv[0] * 0.88, wv[1] * 0.88, wv[2] * 0.88);
        // priečky rámu (kríž) — dá oknu skutočnú hĺbku pri blízkom pohľade
        bldBox(dst, px + nxo * 0.06, wy0 + WH * 0.52, pz + nzo * 0.06,
          WW - 0.06, 0.045, 0.06, rot, wv[0] * 0.74, wv[1] * 0.74, wv[2] * 0.74);
        bldBox(dst, px + nxo * 0.06, wy0 + WH * 0.5, pz + nzo * 0.06,
          0.045, WH - 0.10, 0.06, rot, wv[0] * 0.74, wv[1] * 0.74, wv[2] * 0.74);
        // MARKÍZA nad výkladom (obchody): striedavé pruhy látky + čelná valanca.
        // Deterministicky na časť výkladov, aby ulica nebola jednotvárna.
        if(isShopFront && ((w + p) % 3 !== 1)){
          const ay = wy0 + WH + 0.34;
          const aw = WW + 0.52, segs = 3;
          for(let a2 = 0; a2 < segs; a2++){
            const ox = ((a2 + 0.5)/segs - 0.5)*aw;
            const st = (a2 % 2) ? [0.42, 0.12, 0.10] : [0.76, 0.71, 0.60];
            bldBox(dst, px + ux*ox + nxo*0.30, ay, pz + uz*ox + nzo*0.30,
              aw/segs, 0.055, 0.60, rot, st[0], st[1], st[2]);
          }
          bldBox(dst, px + nxo*0.58, ay - 0.13, pz + nzo*0.58,
            aw, 0.24, 0.045, rot, 0.44, 0.13, 0.11);
        }
        // okenice na domoch/historických budovách (striedavo, nie každé okno)
        if ((k.zone === 0 || k.zone === 3) && ((w + ri + p) % 3 === 0)) {
          const sc = (k.zone === 3) ? [0.28, 0.42, 0.30] : [0.36, 0.46, 0.34];
          for (const side of [-1, 1]) {
            bldBox(dst, px + ux * side * (WW * 0.5 + 0.13) + nxo * 0.03, wy0 + WH * 0.5,
              pz + uz * side * (WW * 0.5 + 0.13) + nzo * 0.03,
              0.16, WH - 0.05, 0.05, rot, sc[0], sc[1], sc[2]);
          }
        }
      }
    }
  }
}

// BOX otáčaný okolo Y (komíny, ventily): 5 stien bez dolnej, leží na podložke.
function bldBox(dst, cx, yb, cz, sx, sy, sz, rot, cr, cg, cb){
  const co = Math.cos(rot), si = Math.sin(rot);
  const hx = sx/2, hz = sz/2, yt = yb+sy, K = UVK;
  const w = (lx, lz, y) => [cx + lx*co + lz*si, y, cz - lx*si + lz*co];
  const P0 = w(-hx,-hz,yb), P1 = w(hx,-hz,yb), P2 = w(hx,hz,yb), P3 = w(-hx,hz,yb);
  const P4 = w(-hx,-hz,yt), P5 = w(hx,-hz,yt), P6 = w(hx,hz,yt), P7 = w(-hx,hz,yt);
  const nX = [co, 0, -si], nZ = [si, 0, co];
  const uX = (p) => [ (p[0]*si + p[2]*co)*K, p[1]*K ];
  const uZ = (p) => [ (p[0]*co - p[2]*si)*K, p[1]*K ];
  const uT = (p) => [ (p[0]*co - p[2]*si)*K, (p[0]*si + p[2]*co)*K ];
  const FA = 0.9;  // steny mierne tmavšie než vrchol boxu
  bldQuadV(dst, P1, P2, P6, P5, nX, cr*FA, cg*FA, cb*FA, uX(P1), uX(P2), uX(P6), uX(P5));
  bldQuadV(dst, P0, P3, P7, P4, [-nX[0], 0, -nX[2]], cr*FA, cg*FA, cb*FA, uX(P0), uX(P3), uX(P7), uX(P4));
  bldQuadV(dst, P2, P3, P7, P6, nZ, cr*FA, cg*FA, cb*FA, uZ(P2), uZ(P3), uZ(P7), uZ(P6));
  bldQuadV(dst, P0, P1, P5, P4, [-nZ[0], 0, -nZ[2]], cr*FA, cg*FA, cb*FA, uZ(P0), uZ(P1), uZ(P5), uZ(P4));
  bldQuadV(dst, P4, P5, P6, P7, [0, 1, 0], cr, cg, cb, uT(P4), uT(P5), uT(P6), uT(P7));
}

// SEDLOVÁ STRECHA pre obdĺžnikový obrys (plocha / OBB >= 0.85): hrebeň na
// dlhšej osi OBB, dva pásy s previsom okapu 25 cm, štíty z trim omietky a
// komíny pri hrebeni. Sklon ~28° (výška hrebeňa = pol šírky × 0,55).
function pushGableRoof(dstRoof, dstTrim, k, topY, wv, rv, area2, rng){
  const ca = Math.cos(k.a), sa = Math.sin(k.a);
  const longX = k.w >= k.d;
  const lenH = longX ? k.w/2 : k.d/2;    // pol dĺžky hrebeňa
  const spanH = longX ? k.d/2 : k.w/2;   // pol šírky, základ pre okap
  const ux = longX ? ca : -sa, uz = longX ? sa : ca;  // os hrebena
  const vx = longX ? -sa : ca, vz = longX ? ca : sa;  // priečna os (cez strechu)
  const ov = 0.25, E = spanH + ov;       // okap 25 cm za stenou
  const rise = spanH*0.55;
  const CS = Math.hypot(E, rise);        // dĺžka sklonu pre UV
  const K = UVK;
  const ww = (u, v, y) => [k.x + u*ux + v*vx, y, k.z + u*uz + v*vz];
  for(let s=-1;s<=1;s+=2){
    const A = ww(-lenH, 0, topY+rise), B = ww(lenH, 0, topY+rise),
          C = ww(lenH, s*E, topY), D = ww(-lenH, s*E, topY);
    // normál pásu: kríž u-osa × smer sklonu, orientáciu rieši flip nižšie
    let suX = s*vx, suY = -rise/E, suZ = s*vz;
    const sl = Math.hypot(suX, suY, suZ); suX /= sl; suY /= sl; suZ /= sl;
    let sNX = -uz*suY, sNY = uz*suX - ux*suZ, sNZ = ux*suY;
    if(sNY < 0){ sNX = -sNX; sNY = -sNY; sNZ = -sNZ; }
    bldQuadV(dstRoof, A, B, C, D, [sNX, sNY, sNZ], rv[0], rv[1], rv[2],
      [-lenH*K, 0], [lenH*K, 0], [lenH*K, CS*K], [-lenH*K, CS*K], topY+rise);
    // spodná strana toho istého pásu = podhľad pod okapom (viditeľný od zeme)
    bldQuadV(dstRoof, A, B, C, D, [-sNX, -sNY, -sNZ], rv[0]*0.72, rv[1]*0.72, rv[2]*0.72,
      [-lenH*K, 0], [lenH*K, 0], [lenH*K, CS*K], [-lenH*K, CS*K]);
    // okapová doska/fascia na spodnom okraji (stredoeurópsky detail)
    const F0 = ww(-lenH, s*(E+0.02), topY - 0.02);
    const F1 = ww(lenH, s*(E+0.02), topY - 0.02);
    const F2 = ww(lenH, s*E, topY + 0.10);
    const F3 = ww(-lenH, s*E, topY + 0.10);
    bldQuadV(dstTrim, F0, F1, F2, F3, [s*vx, 0.2, s*vz], rv[0]*0.55, rv[1]*0.55, rv[2]*0.55,
      [-lenH*K, 0], [lenH*K, 0], [lenH*K, 0.12*K], [-lenH*K, 0.12*K]);
  }
  // hrebeňová lišta (viditeľný vrchol strechy)
  {
    const r0 = ww(-lenH - 0.08, 0, topY + rise + 0.06);
    const r1 = ww(lenH + 0.08, 0, topY + rise + 0.06);
    const r2 = ww(lenH + 0.08, 0.12, topY + rise - 0.02);
    const r3 = ww(-lenH - 0.08, 0.12, topY + rise - 0.02);
    const l0 = ww(-lenH - 0.08, -0.12, topY + rise - 0.02);
    const l1 = ww(lenH + 0.08, -0.12, topY + rise - 0.02);
    bldQuadV(dstRoof, r3, r2, r1, r0, [vx*0.3, 0.95, vz*0.3], rv[0]*0.88, rv[1]*0.88, rv[2]*0.88,
      [-lenH*K, 0], [lenH*K, 0], [lenH*K, 0.12*K], [-lenH*K, 0.12*K]);
    bldQuadV(dstRoof, l0, l1, r1, r0, [-vx*0.3, 0.95, -vz*0.3], rv[0]*0.88, rv[1]*0.88, rv[2]*0.88,
      [-lenH*K, 0], [lenH*K, 0], [lenH*K, 0.12*K], [-lenH*K, 0.12*K]);
  }
  // ŠTÍTY: čelné trojsteny z trim omietky (o 6 cm dovnútra od konca OBB)
  for(let e=-1;e<=1;e+=2){
    const inu = e*(lenH - 0.06);
    const A = ww(inu, -spanH, topY-0.04), B = ww(inu, spanH, topY-0.04),
          apex = ww(inu, 0, topY+rise);
    bldTri(dstTrim, A, B, apex, [e*ux, 0, e*uz], wv[0], wv[1], wv[2],
      [-spanH*K, (topY-0.04)*K], [spanH*K, (topY-0.04)*K], [0, (topY+rise)*K], k.baseY);
    // lem štítu (tenká lišta pozdĺž sklonu)
    const ap2 = ww(inu, 0, topY+rise+0.03);
    const bL = ww(inu, -E, topY-0.02), bR = ww(inu, E, topY-0.02);
    bldBox(dstTrim, (bL[0]+ap2[0])/2, (bL[1]+ap2[1])/2 - 0.05, (bL[2]+ap2[2])/2, 0.08, 0.10, Math.hypot(E, rise+0.05), -k.a + (longX?Math.PI/2:0),
      wv[0]*0.82, wv[1]*0.82, wv[2]*0.82);
  }
  // KOMÍNY pri hrebeni: 1 alebo 2 podľa plochy, deterministicky hashované
  const nCh = area2 > 220 ? 2 : 1;
  for(let q=0;q<nCh;q++){
    const uCh = (q === 0 ? 1 : (rng() < 0.5 ? -1 : 1)) * lenH*0.28;
    const sCh = rng() < 0.5 ? -1 : 1;
    const yPlane = topY + rise*(1 - 0.55/E); // rovina strechy 55 cm od hrebeňa
    const wp = ww(uCh, sCh*0.55, 0);
    bldBox(dstTrim, wp[0], yPlane - 0.55, wp[2], 0.9, 1.4, 0.9, -k.a,
      wv[0]*0.88, wv[1]*0.88, wv[2]*0.88);
  }
}

// VENTILY na plochých strechách: 1-3 malé boxy podľa plochy, pozícia s PIP
// testom (pointInRing bez marže, musí ležať vnútri obrysu) inak preskočí.
function pushRoofVents(dst, cx, cz, pts, topY, wpad, dPad, area2, rv, rng){
  if(area2 < 400) return;
  let want = 1;
  if(area2 > 900) want++;
  if(area2 > 2500) want++;
  for(let q=0;q<want;q++){
    const px = cx + (rng()*2 - 1)*wpad*0.32, pz = cz + (rng()*2 - 1)*dPad*0.32;
    if(!pointInRing(px, pz, pts, 0)) continue;
    bldBox(dst, px, topY-0.02, pz, 1.1, 0.45, 0.75, rng()*3.1416,
      rv[0]*0.8, rv[1]*0.8, rv[2]*0.8);
  }
}
// ---------- ČISTÉ PBR FASÁDY (bez foto-textúr) ----------
// Načítavanie obrázkov zo zložky assets/tex je ZRUŠENÉ: bežné budovy používajú
// výhradne procedurálne CanvasTexture (TEX.winGrid + TEX.winRough + TEX.roofTile
// + TEX.sheet + TEX.gravel). Žiadny TextureLoader, žiadne externé PNG.
export function photoPreload(){
  return Promise.resolve(0); // no-op: všetko je procedurálne, nič sa nenačítava
}
export const LANDMARKS = [
  { file:null, x:-388, z:-396, r:45 },
  { file:null, x:129, z:119, r:45 },
  { file:null, x:-508, z:-426, r:35, multi:true },
  { file:null, x:-1729, z:168, r:25, forceZone:3 },
  { file:null, x:-1218, z:-624, r:80, zones:[0,3] },
  { file:null, x:-2020, z:-300, r:70, forceZone:3 } // Hlohovský zámok (dominanta nad Zámockou záhradou)
];
// Hlohovský zámok: nepravidelný pôdorys zjednodušený na čestný 3-krídlový kaštieľ
// s nádvorím. Umiestnený na terase nad Zámockou záhradou (nie na ceste/vode).
export const CASTLE = { x:-2020, z:-300, a:-0.42, w:34, d:26, h:13.5 };
export const TOWERS = [[287,82],[313,-965],[260,-1183]];
// Komíny na Manckovičovej (man_made=chimney z OSM): [x, z, výška, typ] — tehla vyšší, betón nižší
export const CHIMNEYS = [[-1702.3,-325.6,48,"concrete"],[-1687.9,-357.5,60,"brick"]];
// (bývalé LM_SEEN/SNP_PTS/nearSNP/landmarkTex odstránené: LM_SEEN sa len zapĺňal
//  a nikdy nečítal, SNP_PTS slúžil výhradne nečítanej nearSNP, landmarkTex
//  vracal konštantu -1. Žiadny z nich nebol v hre použitý.)
// ---------- VEŽA KOSTOLA sv. MICHALA ----------
// Kostol sv. Michala (OSM tag church) je v mape len garáž. Veža stojí v konci
// lode obrátenom k Námestiu sv. Michala: v orientovanej sústave kostola (os = jeho
// uhol `a`) je to diagonála u=v, takže pätu posunieme o DU/DV. Päta 9x9 m má
// ~5.4 m voľnosti od múru polygonu (zmerané z OSM obrysu) - nikdy neprečníva.
export const CHURCH_TOWER = { du:-10.45, dv:-10.45 };
export function buildChurchTower(k){
  const ca = Math.cos(k.a), sa = Math.sin(k.a);
  const D = CHURCH_TOWER;
  const tx = k.x + D.du*ca - D.dv*sa, tz = k.z + D.du*sa + D.dv*ca;
  const y0 = k.baseY;                       // presne podložka kostola (rovina podložia)
  if(!S.MAT.churchStone) S.MAT.churchStone = new THREE.MeshStandardMaterial({ color: 0xd9cebe, roughness: 0.92, metalness: 0.0 });
  if(!S.MAT.churchRoof)  S.MAT.churchRoof  = new THREE.MeshStandardMaterial({ color: 0x3f4650, roughness: 0.6, metalness: 0.25 });
  // zvonica je štvorcová (4 steny), kužeľ otočíme o 45°, aby jeho podstava sedela na rohoch
  const G = {
    plinth: new THREE.BoxGeometry(9.2, 1.8, 9.2),
    shaft:  new THREE.BoxGeometry(9, 21.0, 9),
    corbel: new THREE.BoxGeometry(10.4, 1.3, 10.4),
    belfry: new THREE.BoxGeometry(7.8, 4.2, 7.8),
    open:   new THREE.BoxGeometry(2.9, 1.9, 0.12),
    ledge:  new THREE.BoxGeometry(8.8, 0.8, 8.8),
    helmet: new THREE.ConeGeometry(5.657, 7.4, 4),
    lantern:new THREE.CylinderGeometry(1.1, 1.25, 2.2, 10),
    ball:   new THREE.SphereGeometry(0.45, 10, 8),
    crossV: new THREE.BoxGeometry(0.26, 2.8, 0.26),
    crossH: new THREE.BoxGeometry(1.6, 0.26, 0.26)
  };
  G.helmet.rotateY(Math.PI/4);
  for(const g in G) S.DYN_GEO.push(G[g]);
  const put = (geo, mat, dy, cast, px, pz, ry) => {
    const m = new THREE.Mesh(geo, mat);
    m.position.set(px !== undefined ? px : tx, y0+dy, pz !== undefined ? pz : tz);
    m.rotation.y = ry !== undefined ? ry : k.a;
    S.scene.add(m);
    staticDone(m, cast !== false, true);
  };
  put(G.plinth, S.MAT.churchStone,  0.4);   // sokel pri päte
  put(G.shaft,  S.MAT.churchStone, 11.8);    // teleso veže 21 m
  put(G.corbel, S.MAT.churchStone, 22.95);   // konzola pod zvonicou (malý previs)
  put(G.belfry, S.MAT.churchStone, 25.7);    // zvonica s oknami
  // štyri tmavé otvory (okná zvonice) na všetkých 4 stenách — doska 5 cm
  // vynesená nad stenu (3.95 oproti 3.9 m), aby neblikala a nebola pod ňu zaborená
  for(let s2=0;s2<4;s2++){
    const ry2 = k.a + s2*Math.PI/2;
    put(G.open, S.MAT.churchRoof, 25.7, false, tx+Math.sin(ry2)*3.95, tz+Math.cos(ry2)*3.95, ry2);
  }
  put(G.ledge,  S.MAT.churchRoof,  28.2);    // rímsa pod helmu
  put(G.helmet, S.MAT.churchRoof,  32.3);    // baroková helma
  put(G.lantern,S.MAT.churchRoof,  37.1);    // laterna
  put(G.ball,   S.MAT.churchRoof,  38.55);
  put(G.crossV, S.MAT.churchRoof,  40.3, false);
  put(G.crossH, S.MAT.churchRoof,  40.8, false);
}

// ---------- HLOHOVSKÝ ZÁMOK ----------
// Dominanta mesta nad Zámockou záhradou (chýbala v OSM dátach). Zjednodušený
// 3-krídlový kaštieľ s nádvorím: 3 podlažia, okrová omietka, červeno-hnedá
// strecha, nárožná vežica. Rozmery/proporcie podľa verejných opisov (3 podlažia,
// nepravidelný pôdorys, barokovo-klasicistický charakter), nie kópia fotky.
export function buildCastle(){
  const C = CASTLE;
  const ca = Math.cos(C.a), sa = Math.sin(C.a);
  // päta na najvyššom bode podstavca (ako bežné budovy) + malý presah do terénu
  let y0 = -1e9;
  const samples = [[0,0],[C.w/2,0],[-C.w/2,0],[0,C.d/2],[0,-C.d/2],[C.w/2,C.d/2],[-C.w/2,C.d/2],[C.w/2,-C.d/2],[-C.w/2,-C.d/2]];
  for(const [lx,lz] of samples){
    const wx = C.x + lx*ca - lz*sa, wz = C.z + lx*sa + lz*ca;
    const y = getTerrainHeight(wx, wz);
    if(y > y0) y0 = y;
  }
  y0 -= 0.4;
  if(!S.MAT.castleWall) S.MAT.castleWall = new THREE.MeshStandardMaterial({ color: 0xe6d7a8, roughness: 0.9, metalness: 0.0 });
  if(!S.MAT.castleRoof) S.MAT.castleRoof = new THREE.MeshStandardMaterial({ color: 0x7a3f2a, roughness: 0.82, metalness: 0.04 });
  if(!S.MAT.castleTrim) S.MAT.castleTrim = new THREE.MeshStandardMaterial({ color: 0xd8c89a, roughness: 0.88, metalness: 0.0 });
  if(!S.MAT.castleDark) S.MAT.castleDark = new THREE.MeshStandardMaterial({ color: 0x4a3a2c, roughness: 0.85, metalness: 0.05 });

  const G = {
    // hlavné krídlo (severné, dlhé)
    main:   new THREE.BoxGeometry(C.w, C.h + 1.5, 10),
    // bočné krídla
    sideL:  new THREE.BoxGeometry(9, C.h + 1.5, C.d - 10),
    sideR:  new THREE.BoxGeometry(9, C.h + 1.5, C.d - 10),
    // strechy (nízke hranoly)
    roofM:  new THREE.BoxGeometry(C.w + 0.8, 1.2, 10.8),
    roofS:  new THREE.BoxGeometry(9.8, 1.2, C.d - 9.2),
    ridgeM: new THREE.BoxGeometry(C.w + 0.8, 1.4, 2.6),
    ridgeS: new THREE.BoxGeometry(2.6, 1.4, C.d - 9.2),
    // nárožná vežica
    tower:  new THREE.CylinderGeometry(2.2, 2.6, C.h + 6.0, 10),
    towerRoof: new THREE.ConeGeometry(3.1, 4.2, 10),
    towerCap: new THREE.SphereGeometry(0.35, 8, 6),
    // dvorová stena / brána
    gateWall: new THREE.BoxGeometry(16, 7.0, 1.2),
    gate:   new THREE.BoxGeometry(3.2, 4.2, 0.4),
    // okná (tmavé dosky)
    win:    new THREE.BoxGeometry(1.1, 1.8, 0.18),
    winA:   new THREE.BoxGeometry(0.18, 1.8, 1.1),
    // sokel (vyšší, aby skryl svah)
    plinth: new THREE.BoxGeometry(C.w + 0.4, 1.6, 10.4),
    plinthS:new THREE.BoxGeometry(9.4, 1.6, C.d - 9.6),
  };
  for(const g in G) S.DYN_GEO.push(G[g]);

  const put = (geo, mat, lx, ly, lz, cast, rotY, rx, rz) => {
    const m = new THREE.Mesh(geo, mat);
    const wx = C.x + (lx * ca - lz * sa);
    const wz = C.z + (lx * sa + lz * ca);
    m.position.set(wx, y0 + ly, wz);
    m.rotation.y = C.a + (rotY || 0);
    if(rx) m.rotation.x = rx;
    if(rz) m.rotation.z = rz;
    S.scene.add(m);
    staticDone(m, cast !== false, true);
    return m;
  };

  // Hlavné krídlo (zadná strana nádvoria)
  put(G.main, S.MAT.castleWall, 0, (C.h + 1.5)/2 - 0.75, - (C.d/2 - 5), true);
  put(G.plinth, S.MAT.castleTrim, 0, 0.0, -(C.d/2 - 5), true);
  // Bočné krídla
  const sideZ = 5 - (C.d - 10)/2; // posun dopredu od hlavného krídla
  put(G.sideL, S.MAT.castleWall, -(C.w/2 - 4.5), (C.h + 1.5)/2 - 0.75, sideZ, true);
  put(G.sideR, S.MAT.castleWall,  (C.w/2 - 4.5), (C.h + 1.5)/2 - 0.75, sideZ, true);
  put(G.plinthS, S.MAT.castleTrim, -(C.w/2 - 4.5), 0.0, sideZ, true);
  put(G.plinthS, S.MAT.castleTrim,  (C.w/2 - 4.5), 0.0, sideZ, true);

  // Strechy
  put(G.roofM, S.MAT.castleRoof, 0, C.h + 0.6, -(C.d/2 - 5), true);
  put(G.ridgeM, S.MAT.castleRoof, 0, C.h + 1.8, -(C.d/2 - 5), true);
  put(G.roofS, S.MAT.castleRoof, -(C.w/2 - 4.5), C.h + 0.6, sideZ, true);
  put(G.roofS, S.MAT.castleRoof,  (C.w/2 - 4.5), C.h + 0.6, sideZ, true);
  put(G.ridgeS, S.MAT.castleRoof, -(C.w/2 - 4.5), C.h + 1.8, sideZ, true);
  put(G.ridgeS, S.MAT.castleRoof,  (C.w/2 - 4.5), C.h + 1.8, sideZ, true);

  // Nárožná vežica (JV roh hlavného krídla, viditeľná z parku)
  const tx = (C.w/2 - 2.0), tz = -(C.d/2 - 5) + 4.5;
  put(G.tower, S.MAT.castleWall, tx, (C.h + 6.0)/2 - 0.75, tz, true);
  put(G.towerRoof, S.MAT.castleRoof, tx, C.h + 5.25 + 2.1, tz, true);
  put(G.towerCap, S.MAT.castleTrim, tx, C.h + 5.25 + 4.4, tz, false);

  // Predná bránová stena (uzatvára nádvorie z južnej strany)
  put(G.gateWall, S.MAT.castleTrim, 0, 2.75, C.d/2 - 1.0, true);
  put(G.gate, S.MAT.castleDark, 0, 2.1, C.d/2 - 0.6, false);

  // Okná na hlavnom krídle (predná fasáda do nádvoria)
  for(let floor=0; floor<3; floor++){
    const wy = 2.2 + floor*4.0;
    for(let i=-4;i<=4;i++){
      if(Math.abs(i)===0 && floor===0) continue; // miesto pri osi
      put(G.win, S.MAT.castleDark, i*3.2, wy, -(C.d/2 - 5) + 5.05, false);
      put(G.win, S.MAT.castleDark, i*3.2, wy, -(C.d/2 - 5) - 5.05, false);
    }
  }
  // Okná na bočných krídlach (dvorová strana)
  for(const sx of [-(C.w/2 - 4.5), (C.w/2 - 4.5)]){
    const inward = sx < 0 ? 1 : -1;
    for(let floor=0; floor<3; floor++){
      const wy = 2.2 + floor*4.0;
      for(let j=0;j<3;j++){
        const lz = -2 + j*4.0;
        put(G.winA, S.MAT.castleDark, sx + inward*4.55, wy, sideZ + lz, false);
      }
    }
  }

  regLabel("HLOHOVSKÝ ZÁMOK", 1.0, C.x, y0 + C.h + 8.5, C.z, true);
}

// ---------- VEĽKÝ VIANOČNÝ STROM PRI KOSTOLE ----------
// Stojí na Námestí sv. Michala pred južnou fasádou kostola: 11 m od múru
// (päta kostola je z -611 do -641), trasa 513 je až 35 m južnejšie, takže
// strom nezasahuje do vozovky. Kužele sú zelené, ozdoby žiaria do bloomu.
export function buildChristmasTree(){
  const x = -1218.0, z = -652.0;
  const y = getTerrainHeight(x, z);
  const grp = new THREE.Group();
  grp.name = 'christmas-tree';
  grp.position.set(x, y, z);
  const trunkMat = new THREE.MeshStandardMaterial({ color: 0x4a3524, roughness: 0.95, metalness: 0.0 });
  const needleMat = new THREE.MeshStandardMaterial({ color: 0x1f5a2e, roughness: 0.88, metalness: 0.0 });
  // Vianočný strom je tiež súčasť zimy: sneh drží na vrchných plochách kužeľov.
  applySnowCover(needleMat, 0.82);
  const trunkGeo = new THREE.CylinderGeometry(0.55, 0.85, 2.6, 10);
  const trunk = new THREE.Mesh(trunkGeo, trunkMat);
  trunk.position.y = 1.3;
  grp.add(trunk);
  S.DYN_GEO.push(trunkGeo);
  // [polomer, výška, základňa] — šesť poschodí, vrchol ~17 m
  const tiers = [
    [5.9, 5.2, 0.7], [4.9, 4.8, 3.5], [3.9, 4.4, 6.3],
    [2.9, 4.0, 8.9], [1.9, 3.6, 11.5], [1.0, 3.2, 13.9],
  ];
  for (let i = 0; i < tiers.length; i++) {
    const t = tiers[i];
    const coneGeo = new THREE.ConeGeometry(t[0], t[1], 14);
    S.DYN_GEO.push(coneGeo);
    const m = new THREE.Mesh(coneGeo, needleMat);
    m.position.y = t[2] + t[1] / 2;
    grp.add(m);
  }
  // zlatá hviezda: dve skrížené ploché hviezdy (vidno ju z každého uhla)
  const shp = new THREE.Shape();
  for (let i = 0; i < 10; i++) {
    const a = i * Math.PI / 5 - Math.PI / 2;
    const r = (i % 2) ? 0.42 : 1.0;
    if (i === 0) shp.moveTo(Math.cos(a) * r, Math.sin(a) * r);
    else shp.lineTo(Math.cos(a) * r, Math.sin(a) * r);
  }
  const starGeo = new THREE.ExtrudeGeometry(shp, { depth: 0.12, bevelEnabled: false });
  starGeo.center();
  const starMat = new THREE.MeshStandardMaterial({
    color: 0xffe27a, emissive: 0xffc83a, emissiveIntensity: 2.6, roughness: 0.35, metalness: 0.1,
  });
  for (let k = 0; k < 2; k++) {
    const s = new THREE.Mesh(starGeo, starMat);
    s.position.y = 18.15;
    s.rotation.y = k * Math.PI / 2;
    s.scale.set(0.95, 0.95, 0.95);
    grp.add(s);
  }
  // ozdoby: jeden InstancedMesh, farba v instanceColor (žiari bez svetla)
  let seed = 1224;
  const rnd = function(){ seed = (Math.imul(seed, 1103515245) + 12345) & 0x7fffffff; return seed / 0x7fffffff; };
  const ON = 96;
  const oGeo = new THREE.SphereGeometry(0.21, 8, 6);
  const oMat = new THREE.MeshBasicMaterial({ color: 0xffffff });
  const orn = new THREE.InstancedMesh(oGeo, oMat, ON);
  const COLS = [0xff2b2b, 0xffc83a, 0x3a7bff, 0xffffff, 0xff7a1e];
  const _m4 = new THREE.Matrix4();
  const _c = new THREE.Color();
  for (let i = 0; i < ON; i++) {
    const tier = tiers[(rnd() * tiers.length) | 0];
    const f = 0.12 + rnd() * 0.72;                 // podiel výšky kužeľa
    const ang = rnd() * Math.PI * 2;
    const rr = tier[0] * (1 - f) + 0.14;
    _m4.makeTranslation(Math.cos(ang) * rr, tier[2] + tier[1] * f, Math.sin(ang) * rr);
    orn.setMatrixAt(i, _m4);
    orn.setColorAt(i, _c.setHex(COLS[(rnd() * COLS.length) | 0]));
  }
  orn.instanceMatrix.needsUpdate = true;
  if (orn.instanceColor) orn.instanceColor.needsUpdate = true;
  grp.add(orn);
  // zamrznutie matíc: strom sa už nehýbe
  grp.traverse(function(o){
    if (o.isMesh) { o.castShadow = true; o.receiveShadow = true; o.updateMatrix(); o.matrixAutoUpdate = false; }
  });
  grp.updateMatrix();
  grp.matrixAutoUpdate = false;
  S.scene.add(grp);
  grp.updateMatrixWorld(true);
  S.DYN_GEO.push(oGeo, starGeo);
  regLabel("VIANOČNÝ STROM", 0.8, x, y + 19.6, z, true);
}
export function buildBuildings(){
  buildSegGrid();
  const list = S.osm.blds;
  const rbs = S.osm.rounds;
  const cells = new Map();
  const named = [];
  const kept = [];
  bld: for(let i=0;i<list.length;i++){
    const b = list[i];
    const npt = (b.length-5)/2;
    if(npt < 3) continue;
    // orientovaný bbox z footprintu (najdlhšia hrana = os X)
    let bi = 0, bl = 0;
    for(let k=0;k<npt;k++){
      const ax = b[5+k*2], az = b[5+k*2+1];
      const qx = b[5+((k+1)%npt)*2], qz = b[5+((k+1)%npt)*2+1];
      const L = Math.sqrt((qx-ax)*(qx-ax)+(qz-az)*(qz-az));
      if(L > bl){ bl = L; bi = k; }
    }
    const ex = b[5+((bi+1)%npt)*2]-b[5+bi*2], ez = b[5+((bi+1)%npt)*2+1]-b[5+bi*2+1];
    const ang = Math.atan2(-ez, ex);
    const c = Math.cos(-ang), s = Math.sin(-ang);
    let mnx = 1e9, mxx = -1e9, mnz = 1e9, mxz = -1e9;
    for(let k=0;k<npt;k++){
      const rx = (b[5+k*2]-b[0])*c - (b[5+k*2+1]-b[1])*s;
      const rz = (b[5+k*2]-b[0])*s + (b[5+k*2+1]-b[1])*c;
      if(rx < mnx) mnx = rx; if(rx > mxx) mxx = rx;
      if(rz < mnz) mnz = rz; if(rz > mxz) mxz = rz;
    }
    const w = mxx-mnx, d = mxz-mnz;
    if(w < 0.5 || d < 0.5) continue;
    const ca = Math.cos(ang), sa = Math.sin(ang);
    const ccx = b[0] + ((mnx+mxx)/2)*ca - ((mnz+mxz)/2)*sa;
    const ccz = b[1] + ((mnx+mxx)/2)*sa + ((mnz+mxz)/2)*ca;
    const hd = Math.sqrt(w*w+d*d)/2;
    let zone = bldZone(b[4], w*d);
    for(let li=0;li<LANDMARKS.length;li++){
      const L = LANDMARKS[li];
      if(L.forceZone === undefined) continue;
      const dx = ccx-L.x, dz = ccz-L.z;
      if(dx*dx+dz*dz < L.r*L.r){ zone = L.forceZone; break; }
    }
    let isLM = false;
    for(let li=0;li<LANDMARKS.length;li++){
      const L = LANDMARKS[li];
      const dx = ccx-L.x, dz = ccz-L.z;
      if(dx*dx+dz*dz < (L.r+hd)*(L.r+hd)){ isLM = true; break; }
    }
    if(!isLM && zone === 1){
      for(let si=0;si<S.streetS.length && !isLM;si++){
        if(S.streetS[si][2].indexOf("povstania") >= 0){
          const s0 = S.streetS[si][0], s1 = Math.min(S.streetS[si][1], s0+450);
          for(let s=s0;s<=s1;s+=15){
            const f = Math.max(0, Math.min(S.ROUTE_N-1, Math.floor(s/S.routeLen*S.ROUTE_N)));
            const dx = ccx-S.routeX[f], dz = ccz-S.routeZ[f];
            if(dx*dx+dz*dz < 4900){ isLM = true; break; }
          }
        }
      }
    }
    // 1) EXAKTNE: obrys budovy nesmie siahať na vozovku (landmarky pri ceste majú výnimku)
    if(!isLM && bldOnRoad(b.slice(5))) continue;
    // 2) mimo plôch kruháčov
    for(let r=0;r<rbs.length;r++){
      const lim = rbs[r][2]+4;
      let hit = false;
      for(let p=0;!hit && p<b.length-5;p+=2){
        const dx = b[5+p]-rbs[r][0], dz = b[5+p+1]-rbs[r][1];
        if(dx*dx+dz*dz < lim*lim) hit = true;
      }
      if(hit) continue bld;
    }
    // 3) mimo korýt vôd (PRESNE: obrys a VŠETKY body osi). Pôvodný krok k+=8
    //    preskakoval 3 zo 4 bodov osi a porovnával len stred budovy, takže
    //    budovy pri brehu Váhu občas prešli.
    const wl = S.osm.water;
    let wet = false;
    for(let wI=0;wI<wl.length && !wet;wI++){
      const L = wl[wI], lim = (L[0]+14)*(L[0]+14);
      for(let k=1;k<L.length && !wet;k+=2){
        const dx0 = L[k], dz0 = L[k+1];
        for(let p=5;p<b.length;p+=2){
          const ddx = b[p]-dx0, ddz = b[p+1]-dz0;
          if(ddx*ddx+ddz*ddz < lim){ wet = true; break; }
        }
      }
    }
    if(wet) continue;
    const bname = (b[3] || "").toLowerCase();
    if(zone !== 3 && (bname.indexOf("muzeum") >= 0 || bname.indexOf("múzeum") >= 0 ||
       bname.indexOf("divadlo") >= 0 || bname.indexOf("zamok") >= 0 || bname.indexOf("zám") >= 0 ||
       bname.indexOf("castle") >= 0 || bname.indexOf("kaplnka") >= 0 || bname.indexOf("kostol") >= 0 ||
       bname.indexOf("kláštor") >= 0 || bname.indexOf("klastor") >= 0)){
      zone = 3; // historické dominanty (zámok, divadlo, múzeum, kostoly, kaplnky)
    }
    let hh = b[2];
    // b[2] je výška v metroch z gen_osm_extra (height= > levels*3.2 > tabuľka);
    // chýbať nemôže, ale poistka je tu. NIKDY nezmenšujeme výšku z dát — len
    // dotiahneme minimum (zóna 1: ~11 m, poschodia po 3,0 m; zóna 0: ~5,5 m).
    if(!(hh > 0)) hh = zone === 1 ? 12 : 5.5;
    if(zone === 1 && hh < 11) hh = Math.max(11, Math.ceil(hh/3)*3); // podlažia po 3 m
    else if(zone === 0 && hh < 5.5) hh = 5.5;
    else if(zone === 2 && hh < 5) hh = 5;
    // sanity cap: chybná OSM výška (napr. jasle 32 m na malej stope) nesmie vytvoriť mrakodrap
    const bArea = w*d;
    if(zone === 1 && hh > 30 && bArea < 900) hh = 18;
    if(zone === 0 && hh > 18) hh = 12;
    if((zone === 3 || zone === 4) && hh > 35 && bArea < 1200) hh = 18;
    kept.push({ x:ccx, z:ccz, w:w, d:d, a:ang, h:hh, fp:b, zone:zone });
    if(b[3]) named.push([hh, ccx, ccz, b[3]]);
  }
  for(let ti=0;ti<TOWERS.length;ti++){
    const tx = TOWERS[ti][0], tz = TOWERS[ti][1];
    const tb = getTerrainHeight(tx, tz)-0.5;
    kept.push({ x:tx, z:tz, w:14, d:14, a:0, h:26, zone:5, baseY:tb, skipMesh:true,
      fp:[tx,tz,26,"Vodná veža","tower",tx-7,tz-7,tx+7,tz-7,tx+7,tz+7,tx-7,tz+7] });
  }
  for(let ci=0;ci<CHIMNEYS.length;ci++){
    const cx = CHIMNEYS[ci][0], cz = CHIMNEYS[ci][1], ch = CHIMNEYS[ci][2];
    const cb = getTerrainHeight(cx, cz)-0.5;
    kept.push({ x:cx, z:cz, w:7, d:7, a:0, h:ch, zone:5, baseY:cb, skipMesh:true,
      fp:[cx,cz,ch,"Komín Manckovičova","chimney",cx-3.5,cz-3.5,cx+3.5,cz-3.5,cx+3.5,cz+3.5,cx-3.5,cz+3.5] });
  }
  // domček pri päte komínov (ako na fotke)
  kept.push({ x:-1695.1, z:-341.6, w:12, d:8, a:0.3, h:5, zone:0,
    fp:[-1695.1,-341.6,5,"","hall",-1701.1,-345.6,-1689.1,-345.6,-1689.1,-337.6,-1701.1,-337.6] });

  // Hlohovský zámok (syntetický landmark, chýba v OSM) — kolízia + päta pre terén
  {
    const C = CASTLE;
    const ca = Math.cos(C.a), sa = Math.sin(C.a);
    const hw = C.w/2 + 1, hd = C.d/2 + 1;
    const pts = [];
    const corners = [[-hw,-hd],[hw,-hd],[hw,hd],[-hw,hd]];
    for(const [lx,lz] of corners){ pts.push(C.x + lx*ca - lz*sa, C.z + lx*sa + lz*ca); }
    const cy = getTerrainHeight(C.x, C.z) - 0.4;
    kept.push({ x:C.x, z:C.z, w:C.w+2, d:C.d+2, a:C.a, h:C.h, zone:3, baseY:cy, skipMesh:true,
      fp:[C.x,C.z,C.h,"Hlohovský zámok","castle", ...pts] });
  }
  
  // chunkované mergnuté extrusie (presný footprint, 250 m bunky)
  for(let i=0;i<kept.length;i++){
    if(kept[i].skipMesh) continue;
    const k = kept[i];
    const sh = new THREE.Shape();
    for(let p=0;p<(k.fp.length-5)/2;p++){
      const lx = k.fp[5+p*2]-k.x, lz = -(k.fp[5+p*2+1]-k.z);
      if(p === 0) sh.moveTo(lx, lz); else sh.lineTo(lx, lz);
    }
    // MIN/MAX terénu pod celým obvodom (stred + rohy + stredy hrán).
    let lo2 = getTerrainHeight(k.x, k.z), hi2 = lo2, cnt = 1;
    const nb2 = (k.fp.length-5)/2;
    for(let p2=0;p2<nb2;p2++){
      const ax = k.fp[5+p2*2], az = k.fp[5+p2*2+1];
      const qx = k.fp[5+((p2+1)%nb2)*2], qz = k.fp[5+((p2+1)%nb2)*2+1];
      const ha = getTerrainHeight(ax, az), hm = getTerrainHeight((ax+qx)/2, (az+qz)/2);
      if(ha < lo2) lo2 = ha; if(hm < lo2) lo2 = hm;
      if(ha > hi2) hi2 = ha; if(hm > hi2) hi2 = hm;
      cnt += 2;
    }
    // ZÁKLAD BUDOVY = najvyšší bod podložia - 0.35 m: budova NIE JE ZARYTÁ DO KOPCA
    // ani nikdy nevisí. Steny kobia o (prevýšenie podložia) hlbšie než je najnižší
    // bod zemského povrchu pod obvodom, takže vznikne len oporná stena (reálny
    // svahový dom) a NIKDY medzera medzi múrom a terénom.
    k.baseY = hi2-0.35;
    const sink = (hi2-lo2)+0.6;
    // NOVÁ CESTA (fasády so skutočnými otvormi): steny generuje pushFacadeWalls
    // priamo z obrysu, bez ExtrudeGeometry — tá ostáva len ako fallback pre
    // degenerované obrysy (duplicitné body, < 1 m²), ktoré sanitizeRing odmietne.
    // Plocha, poloha, výška a kolízny box budovy zostávajú nedotknuté.
    const ring = sanitizeRing(k.fp.slice(5));
    let g = null;
    if(!ring){
      g = new THREE.ExtrudeGeometry(sh, { depth:k.h+sink, bevelEnabled:false });
      g.rotateX(-Math.PI/2);
      g.translate(k.x, k.baseY-sink, k.z);
      const uv = g.attributes.uv;
      for(let u=0;u<uv.count;u++){ uv.setXY(u, uv.getX(u)*0.125, uv.getY(u)*0.125); }
    }
    const key = Math.floor((k.x-S.GB.x0)/250)*1000 + Math.floor((k.z-S.GB.z0)/250);
    let ch = cells.get(key);
    // Mergnuté geometrie PER CHUNK PER MATERIÁL. B30: steny domov, panelákov
    // a historických budov sú ZJEDNOTENÉ do jednej omietky (wPlaster) — líšili
    // sa len o roughness 0.85/0.9/0.9 a normalScale 0.55/0.7, teda takmer
    // neviditeľne, ale stáli 2 draw calls navyše v každom chunku (bolo ich 6,
    // teraz 4: omietka, plech, šikmá strecha, plochá strecha). Odchýlku
    // kategórií nesie vertex tint, ktorý zostal.
    // Distance culling (CHUNKS, 2 Hz) + frustum culling držia FPS na 60 aj pri vysokej dohľadnosti.
    if(!ch){ ch = { items:[],
      wPlaster:{p:[],n:[],u:[],c:[],i:[],v:0}, wInd:{p:[],n:[],u:[],c:[],i:[],v:0},
      rPitch:{p:[],n:[],u:[],c:[],i:[],v:0}, rFlat:{p:[],n:[],u:[],c:[],i:[],v:0},
      wTrim:{p:[],n:[],u:[],c:[],i:[],v:0}, wGlass:{p:[],n:[],u:[],c:[],i:[],v:0} };
      cells.set(key, ch); }
    ch.items.push({ x:k.x, z:k.z, hd:Math.sqrt(k.w*k.w+k.d*k.d)/2 });
    const wv = hx3(ZWALL[k.zone][(i*7+k.zone)%ZWALL[k.zone].length]);
    const rv = hx3(ZROOF[k.zone][(i*5+k.zone+1)%ZROOF[k.zone].length]);
    // Kat. A domy (0), B paneláky (1), D historické (3) -> omietka; C priemysel
    // (2), obchody (4), technické (5) -> vlnitý plech. Strecha: šikmá škridla
    // len pre domy a historické budovy, paneláky a haly majú plochú.
    const pitch = (k.zone === 0 || k.zone === 3);
    const dstWall = pitch || k.zone === 1 ? ch.wPlaster : ch.wInd;
    if(g){
      pushGeo(dstWall, g, 1, wv[0], wv[1], wv[2], k.baseY);
    } else {
      // steny s otvormi: špalety idú do rovnakého koša ako stena (bez ďalšieho
      // draw callu), rámy/dvere/parapety do trimu, sklo do wGlass
      pushFacadeWalls(dstWall, ch.wTrim, ch.wGlass,
        planFacade(k, facadeEdges(ring), k.baseY), k, wv, k.baseY, k.baseY - sink);
    }
    // ---------- NOVÉ DETAILY (rímsy, partáče, sedlové strechy, ventily) ----------
    // Sedlová strecha NIE JE len náter: pri plnom obdĺžnikovom obryse nahradí
    // hornú kapu extrúzie pár šikmých plôch + štíty. Poloha, obrys a výška
    // budovy zostávajú nezmenené — mení sa len zakrývajúca plocha vrchu.
    let gable = false, area2 = 0;
    const np2 = (k.fp.length-5)/2;
    if(np2 >= 3){
      const pts = new Float64Array(np2*2);
      for(let p=0;p<np2;p++){ pts[p*2] = k.fp[5+p*2]; pts[p*2+1] = k.fp[5+p*2+1]; }
      for(let p=0;p<np2;p++){ const q = (p+1)%np2;
        area2 += pts[p*2]*pts[q*2+1] - pts[q*2]*pts[p*2+1]; }
      area2 = Math.abs(area2)/2;
      gable = pitch && area2/(k.w*k.d) >= 0.85 && k.w >= 4.5 && k.d >= 4;
      const topY = k.baseY + k.h;
      // valbová strecha: šikmá strecha nad NEpravidelným obrysom (L-tvar,
      // U-tvar, polygon) — nahradza pôvodnú plochú cap tintovanú farbou strechy
      const hip = !gable && pitch && ring;
      if(!gable && !hip){
        if(g) pushGeo(pitch ? ch.rPitch : ch.rFlat, g, 0, rv[0], rv[1], rv[2]);
        else pushRingCaps(pitch ? ch.rPitch : ch.rFlat, ring.pts, topY, rv);
      }
      const ca2 = Math.cos(k.a), sa2 = Math.sin(k.a);
      const wPad = Math.abs(k.w/2*ca2)+Math.abs(k.d/2*sa2);
      const dPad = Math.abs(k.w/2*sa2)+Math.abs(k.d/2*ca2);
      let rs = (Math.imul(i+1, 2654435761)) >>> 0;   // deterministický hash z indexu
      const rng = function(){ rs = (Math.imul(rs, 1103515245) + 12345) >>> 0; return rs/4294967296; };
      if(gable){
        pushGableRoof(ch.rPitch, ch.wTrim, k, topY, wv, rv, area2, rng);
        pushCorniceRing(ch.wTrim, pts, topY-0.30, topY-0.02, 0.10, wv[0]*0.88, wv[1]*0.88, wv[2]*0.88);
      } else if(hip){
        // valbová má vlastný odkvapový pás, rímsa aj komíny — žiadna cornice
        pushHipRoof(ch.rPitch, ch.wTrim, ring.pts, ring.sgn, topY, wv, rv, rng);
      } else {
        pushCorniceRing(ch.wTrim, pts, topY-0.28, topY, 0.10, wv[0], wv[1], wv[2]);
        if(k.zone >= 1) pushParapetRing(ch.wTrim, pts, topY, 0.5, 0.06, wv[0], wv[1], wv[2]);
      }
      // ventily aj antény len na PLOCHÝCH strechách — na sedlovej/valbovej by
      // viseli v šikmých pásoch alebo trčali z nich
      if(!gable && !hip) pushRoofVents(ch.wTrim, k.x, k.z, pts, topY, wPad, dPad, area2, rv, rng);
      // ŠPINA POD ODKVAPOM: dážď steká po hornej časti omietky. Tri pásy do
      // trimu = žiadny nový draw call (a žiadna ostrá lišta).
      if(k.h > 4.5) pushEaveGrime(ch.wTrim, pts, topY - 1.02, wv[0], wv[1], wv[2]);
      // ---------- DETAILY FASÁDY (soklík, zvody, balkóny, antény) ----------
      // SOKLÍK: pás pri päte — budova nesedí ako holý kváder na zemi.
      // Len domy, paneláky a historické budovy (priemysel a haly ho nemajú).
      if(k.zone === 0 || k.zone === 1 || k.zone === 3){
        // Zóna 1 (paneláky) drží betónový odtieň fasády; domy a historické
        // budovy (zóna 0/3) dostávajú tmavý tehlový sokl, nie biely.
        const pv = k.zone === 1 ? [wv[0]*0.86, wv[1]*0.86, wv[2]*0.86] : PLINTH_BRICK;
        pushPlinthRing(ch.wTrim, pts, k.baseY, 0.45, 0.07, pv[0], pv[1], pv[2]);
      }
      // ZVODY: rúra v rohu (kovový odtieň, ale v tom istom koši — žiadny
      // ďalší draw call; z 13 m diaľky sa textúra trimu nerozliší).
      if(k.h > 6) pushDownpipes(ch.wTrim, pts, k.baseY, topY - 0.30, 0.13, MCOL[0], MCOL[1], MCOL[2]);
      // ANTÉNY: na plochých strechách (nie na sedlových/valbových), len u časti budov.
      if(!gable && !hip && area2 > 200 && rng() < 0.45) pushRoofAerial(ch.wTrim,
        k.x + (rng()-0.5)*wPad*0.5, k.z + (rng()-0.5)*dPad*0.5, topY, rv, rng);
      // BALKÓNY: paneláky (zóna 1) majú podlažie 3,05 m — teraz po celú výšku budovy.
      if(k.zone === 1 && k.h > 12){
        const floors = Math.max(1, Math.min(14, Math.floor((k.h - 1.6)/3.05)));
        pushBalconies(ch.wTrim, k, k.baseY, wv, floors, MCOL);
      }
      // STROJOVŤA VÝŤAHU: na každom paneláku s plochou strechou (silueta výškovky).
      if(k.zone === 1){
        pushRoofBulkhead(ch.wTrim, k, topY, wv);
      }
      // PRIEMYSEL: nakladacie brány na najdlhšej fasáde + HVAC jednotky na streche.
      if(k.zone === 2){
        pushDockDoors(ch.wTrim, k, k.baseY);
        pushHVAC(ch.wTrim, k.x, k.z, pts, topY, wPad, dPad, area2, rng);
      }
      // Horizontálne deliace rímsy medzi podlažiami (paneláky/historické domy).
      if((k.zone === 1 || k.zone === 3) && k.h > 7){
        const fh = k.zone === 1 ? 3.05 : 3.4;
        for(let fy = fh; fy < k.h - 1.2; fy += fh){
          pushCorniceRing(ch.wTrim, pts, k.baseY + fy - 0.08, k.baseY + fy + 0.06, 0.06,
            wv[0]*0.84, wv[1]*0.84, wv[2]*0.84);
        }
      }
      // Obchodný prístrešok / markíza na parteri (zóna 4).
      if(k.zone === 4 && k.h > 4.5){
        pushCorniceRing(ch.wTrim, pts, k.baseY + 3.05, k.baseY + 3.18, 0.55,
          wv[0]*0.58, wv[1]*0.58, wv[2]*0.60);
      }
      // OKNÁ ako 3D geometria — stará cesta (boxy pred stenou) OSTÁVA len ako
      // fallback pre degenerované obrysy; bežné budovy dostávajú skutočné
      // otvory už v pushFacadeWalls vyššie.
      if(g && k.zone !== 2 && k.h > 3.5){
        pushWindows(ch.wTrim, ch.wGlass, k, k.baseY, k.h, wv);
        if (k.zone === 0 || k.zone === 3 || k.zone === 4) {
          pushEntrance(ch.wTrim, ch.wGlass, k, k.baseY, wv);
        }
      }
    }
  }
  // Kostol sv. Michala: veža (sokel + teleso + zvonica + helma + kríž), inak je to len garáž
  let churchBuilt = false;
  for(let i=0;i<kept.length;i++){
    const k = kept[i];
    if(k.skipMesh || !k.fp || k.fp[3] !== "Kostol sv. Michala") continue;
    buildChurchTower(k);   // päta je vnútri kolízneho boxu kostola = koliduje automaticky
    churchBuilt = true;
    break;
  }
  // Malé kríže na ostatných kostoloch/kaplnkách (okrem sv. Michala, ktorý má vežu)
  for(let i=0;i<kept.length;i++){
    const k = kept[i];
    if(!k.fp || !k.fp[3]) continue;
    const nm = String(k.fp[3]).toLowerCase();
    if(nm.indexOf('kostol') < 0 && nm.indexOf('kaplnka') < 0) continue;
    if(k.fp[3] === 'Kostol sv. Michala') continue;
    const yb = (k.baseY != null ? k.baseY : getTerrainHeight(k.x, k.z)) + (k.h || 8);
    const mat = S.MAT.churchRoof || S.MAT.trim || S.MAT.dark;
    const gv = new THREE.BoxGeometry(0.22, 1.8, 0.22);
    const gh = new THREE.BoxGeometry(1.0, 0.22, 0.22);
    const mv = new THREE.Mesh(gv, mat);
    mv.position.set(k.x, yb + 0.9, k.z);
    S.scene.add(mv); staticDone(mv, false, false);
    const mh = new THREE.Mesh(gh, mat);
    mh.position.set(k.x, yb + 1.35, k.z);
    S.scene.add(mh); staticDone(mh, false, false);
    S.DYN_GEO.push(gv, gh);
  }
  // Strom patrí k hlohovskému kostolu; v Drahovciach kostol v mape nie je.
  if(churchBuilt) buildChristmasTree();
  // Hlohovský zámok (dominanta mesta)
  buildCastle();
  if(!S.MAT.towerSide){
    S.MAT.towerSide = S.MAT.concrete; // čisté PBR: betón, žiadna foto-textúra vodnej veže
  }
  const towerShaft = new THREE.CylinderGeometry(5, 6.5, 20, 18);
  const towerTank = new THREE.SphereGeometry(7, 18, 12);
  S.DYN_GEO.push(towerShaft, towerTank);
  for(let ti=0;ti<TOWERS.length;ti++){
    const tx = TOWERS[ti][0], tz = TOWERS[ti][1];
    const tb = getTerrainHeight(tx, tz)-0.5;
    const sh = new THREE.Mesh(towerShaft, S.MAT.towerSide);
    sh.position.set(tx, tb+10, tz);
    S.scene.add(sh);
    staticDone(sh, true, true);
    const sp = new THREE.Mesh(towerTank, S.MAT.concrete);
    sp.position.set(tx, tb+21.5, tz);
    S.scene.add(sp);
    staticDone(sp, true, true);
    regLabel("VODNÁ VEŽA", 0.8, tx, tb+32, tz, true);
  }
  // Komíny Manckovičova: zužený valec + tmavé ústa + sokel (podľa fotky: tehla vyšší)
  const chimBrick = new THREE.CylinderGeometry(1.7, 2.8, 60, 16);
  const chimConc = new THREE.CylinderGeometry(1.5, 2.4, 48, 16);
  const chimMouthB = new THREE.CylinderGeometry(1.55, 1.55, 0.6, 16);
  const chimMouthC = new THREE.CylinderGeometry(1.35, 1.35, 0.6, 16);
  const chimBase = new THREE.BoxGeometry(7, 3, 7);
  S.DYN_GEO.push(chimBrick, chimConc, chimMouthB, chimMouthC, chimBase);
  for(let ci=0;ci<CHIMNEYS.length;ci++){
    const cx = CHIMNEYS[ci][0], cz = CHIMNEYS[ci][1], ch = CHIMNEYS[ci][2];
    const brick = CHIMNEYS[ci][3] === "brick";
    const cb = getTerrainHeight(cx, cz)-0.5;
    const plinth = new THREE.Mesh(chimBase, brick ? S.MAT.chimneyBrick : S.MAT.chimneyConcrete);
    plinth.position.set(cx, cb+1.5, cz);
    S.scene.add(plinth);
    staticDone(plinth, true, true);
    const shaft = new THREE.Mesh(brick ? chimBrick : chimConc, brick ? S.MAT.chimneyBrick : S.MAT.chimneyConcrete);
    shaft.position.set(cx, cb+ch/2, cz);
    S.scene.add(shaft);
    staticDone(shaft, true, true);
    const mouth = new THREE.Mesh(brick ? chimMouthB : chimMouthC, S.MAT.chimneyDark);
    mouth.position.set(cx, cb+ch+0.1, cz);
    S.scene.add(mouth);
    staticDone(mouth, false, false);
  }
  regLabel("KOMÍNY MANCKOVIČOVA", 0.8, -1695.1, getTerrainHeight(-1695.1, -341.6)+66, -341.6, true);
  // ---------- GLOBÁLNE ZLÚČENIE BUDOV PODĽA MATERIÁLU (<10 DC) ----------
  // Predtým mal každý 250 m chunk až 6 meshov (omietka, plech, dve strechy,
  // trim, sklo) — na mape to bolo 100+ draw callov a CPU ich každý snímok
  // triedil. Všetky statické budovy sú nemenné, takže ich teraz zlepíme do
  // JEDNÉHO meshu na materiál: 6 draw callov pre celé mesto. Collision boxy
  // (S.BX/S.BF/S.BGRID) ostávajú nezmenené — fyzika sa nedotkne.
  // Vertex/index polia chunkov sa skopírujú do typed array bez alokácie
  // medziľahlých JS polí (3 109 budov = státisíce vrcholov).
  const BSPEC = [
    ['wPlaster', S.MAT.houseWall, true, true],
    ['wInd', S.MAT.indWall, true, true],
    ['rPitch', S.MAT.pitchedRoof, true, true],
    ['rFlat', S.MAT.flatRoof, true, true],
    ['wTrim', S.MAT.trim, true, true],
    ['wGlass', S.MAT.buildingGlass, false, true],
  ];
  const agg = BSPEC.map(function(){ return { v:0, ic:0 }; });
  cells.forEach(function(ch){
    for(let s=0;s<BSPEC.length;s++){
      const src = ch[BSPEC[s][0]];
      agg[s].v += src.v; agg[s].ic += src.i.length;
    }
  });
  for(let s=0;s<BSPEC.length;s++){
    const A = agg[s];
    if(!A.v || !A.ic) continue;
    const key = BSPEC[s][0];
    const pos = new Float32Array(A.v*3), nor = new Float32Array(A.v*3);
    const uv = new Float32Array(A.v*2), col = new Float32Array(A.v*3);
    const idx = new Uint32Array(A.ic);
    let vo = 0, io = 0;
    cells.forEach(function(ch){
      const src = ch[key];
      if(!src.v) return;
      pos.set(src.p, vo*3); nor.set(src.n, vo*3);
      uv.set(src.u, vo*2); col.set(src.c, vo*3);
      for(let k=0;k<src.i.length;k++) idx[io++] = src.i[k] + vo;
      vo += src.v;
    });
    const g = new THREE.BufferGeometry();
    g.setAttribute('position', new THREE.BufferAttribute(pos, 3));
    g.setAttribute('normal', new THREE.BufferAttribute(nor, 3));
    g.setAttribute('uv', new THREE.BufferAttribute(uv, 2));
    g.setAttribute('color', new THREE.BufferAttribute(col, 3));
    g.setIndex(new THREE.BufferAttribute(idx, 1));
    g.computeBoundingSphere();
    S.DYN_GEO.push(g);
    const m = new THREE.Mesh(g, BSPEC[s][1]);
    S.scene.add(m);
    staticDone(m, BSPEC[s][2], BSPEC[s][3]);
    // Budovy sú jeden veľký mesh, takže distance culling chunkov sa na ne už
    // nevzťahuje (frustum culling nechá mesh, kým je v zábere).
  }
  console.info('[budovy] zlúčené do ' + BSPEC.length + ' materiálových meshov ('
    + kept.length + ' budov)');
  // kolízne dáta budov do mriežky + exaktné footprinty (dvor test)
  const n = kept.length;
  S.BX.x = new Float32Array(n); S.BX.z = new Float32Array(n);
  S.BX.hw = new Float32Array(n); S.BX.hl = new Float32Array(n);
  S.BX.rot = new Float32Array(n); S.BX.by = new Float32Array(n); S.BX.bh = new Float32Array(n); S.BX.n = n;
  const bfP = [], bfO = [], bfN = [];
  let bfC = 0;
  S.BGRID.nx = Math.ceil((S.GB.x1-S.GB.x0)/S.BGRID.cs);
  S.BGRID.nz = Math.ceil((S.GB.z1-S.GB.z0)/S.BGRID.cs);
  S.BGRID.head = new Int32Array(S.BGRID.nx*S.BGRID.nz).fill(-1);
  // sloty = SÚČET vložení (bunky,budovy), nie počet budov: jedna budova je
  // vložená do všetkých buniek, ktoré zaberá, a jeden slot na budovicu by sa
  // pri každej bunke prepísal. Počítame ho presne (bez odhadu), aby sa
  // Int32Array nepretečil.
  let slots = 0;
  for(let i=0;i<n;i++){
    const k = kept[i];
    const c = Math.cos(k.a), s = Math.sin(k.a);
    const ex = Math.abs(k.w/2*c)+Math.abs(k.d/2*s), ez = Math.abs(k.w/2*s)+Math.abs(k.d/2*c);
    let x0 = Math.floor((k.x-ex-S.GB.x0)/S.BGRID.cs), x1 = Math.floor((k.x+ex-S.GB.x0)/S.BGRID.cs);
    let z0 = Math.floor((k.z-ez-S.GB.z0)/S.BGRID.cs), z1 = Math.floor((k.z+ez-S.GB.z0)/S.BGRID.cs);
    if(x0<0)x0=0; if(z0<0)z0=0;
    if(x1>=S.BGRID.nx)x1=S.BGRID.nx-1; if(z1>=S.BGRID.nz)z1=S.BGRID.nz-1;
    if(x1>=x0 && z1>=z0) slots += (x1-x0+1)*(z1-z0+1);
  }
  S.BGRID.next = new Int32Array(slots).fill(-1);
  S.BGRID.nid = new Int32Array(slots).fill(-1);
  S.BGRID.nn = 0;
  for(let i=0;i<n;i++){
    const k = kept[i];
    S.BX.x[i] = k.x; S.BX.z[i] = k.z;
    S.BX.hw[i] = k.w/2; S.BX.hl[i] = k.d/2; S.BX.rot[i] = k.a;
    S.BX.by[i] = k.baseY; S.BX.bh[i] = k.h+1;
    // (BoxCollider je nad základňou - zapustená časť je pod terénom)
    gridAddRect(k.x, k.z, k.w/2, k.d/2, Math.cos(k.a), Math.sin(k.a), i);
    bfO.push(bfC);
    const nb = (k.fp.length-5)/2;
    bfN.push(nb);
    for(let p=0;p<nb;p++){ bfP.push(k.fp[5+p*2], k.fp[5+p*2+1]); }
    bfC += nb;
  }
  S.BF.p = new Float32Array(bfP); S.BF.o = new Int32Array(bfO); S.BF.n = new Int32Array(bfN);
  if(!S.IS_MOBILE && S.terrainMesh && n > 0){
    let worst = 0;
    const step = Math.max(1, Math.floor(n/12));
    for(let vi=0;vi<n;vi+=step){
      const d = Math.abs(groundRayY(S.BX.x[vi], S.BX.z[vi], S.BX.by[vi])-(S.BX.by[vi]+0.3));
      if(d > worst) worst = d;
    }
    if(worst > 1.5) console.warn("odchýlka päty budovy od terénu:", worst.toFixed(2), "m");
  }
  // štítky len pre najväčšie dominanty
  named.sort(function(a,b){ return b[0]-a[0]; });
  for(let i=0;i<named.length && i<S.LABEL_MAX;i++){
    regLabel(named[i][3], 0.7, named[i][1], named[i][0]+4+getTerrainHeight(named[i][1], named[i][2]), named[i][2], false);
  }
  // tabule ulíc + POI (ďaleké: navigácia aj cez hmlu)
  for(let i=0;i<S.osm.streets.length;i++){
    const st = S.osm.streets[i];
    if(st[2] === "CESTA 513") continue;
    routePose((st[0]+st[1])/2, S._v1, S._hWrap, 14);
    regLabel(st[2], 0.9, S._v1.x, getTerrainHeight(S._v1.x, S._v1.z)+10, S._v1.z, true);
  }
  // mostovka — len ak most existuje (bridgeLen > 0)
  if(S.bridgeLen && S.bridgeLen > 0){
    routePose((S.bridgeS0+S.bridgeS1)/2, S._v1, S._hWrap, 0);
    regLabel("MOST VÁH " + Math.round(S.bridgeLen) + " m", 1.0, S._v1.x, 9, S._v1.z, true);
  }
  for(let i=0;i<S.osm.pois.length;i++){
    const p = S.osm.pois[i];
    regLabel(p[2], 0.8, p[0], getTerrainHeight(p[0], p[1])+9, p[1], true);
  }
  routePose(S.routeLen-8, S._v1, S._hWrap, 0);
  regLabel((S.osm.destLabel || "ÚNIK >> VON"), 1.0, S._v1.x, getTerrainHeight(S._v1.x, S._v1.z)+7, S._v1.z, true);
}
