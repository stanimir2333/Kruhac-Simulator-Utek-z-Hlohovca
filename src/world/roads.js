// src/world/roads.js — vozovky, trasa 513, kruháče, most, koľaje, zeleň (verbatim port).
// Nové detaily mesta (chodníky, stredové čiary) sú na konci: buildRoadDetails().
import * as THREE from 'three';
import { S } from './shared.js';
import { getTerrainHeight, riverBedY, meshSample, wheelGroundY, sxNoise } from './height.js';
import { groundRayY, staticDone, gridAdd, gridQuery, GQ_MAX } from './ground.js';
import { makeLabel } from './textures.js';
import { regLabel } from './labels.js';

// ---------- VOZOVKA: opotrebovanie pruhov (tire wear) ----------
// Lane-wear (stred vozovky tmavší/matnejší) bol vypnutý: `onBeforeCompile`
// injekcie menili fragment shader asfaltových materiálov a vozovka sa
// nekreslila. Efekt je čisto kozmetický, matné PBR vozovky aj bez neho vyzerá
// v poriadku. Keď sa niekedy vráti, musí byť rozdelený správne — `wear` sa
// deklaruje v <color_fragment> a použije až v <roughnessmap_fragment>.
export function patchLaneWear(mat){
  if(!mat || mat.userData.laneWearPatched) return;
  mat.userData.laneWearPatched = true;
}

export function putBox(mat, sx, sy, sz, x, y, z, ry){
  const m = new THREE.Mesh(S.GEO.box, mat);
  m.scale.set(sx, sy, sz);
  m.position.set(x, y, z);
  if(ry){ m.rotation.y = ry; }
  S.scene.add(m);
  staticDone(m, true, true);
  return m;
}

export function buildStrip(ptsFlat, halfW, y, mat, lat, sArr){
  if (!ptsFlat || ptsFlat.length < 4) return null;
  const n = ptsFlat.length/2;
  const LO = lat || 0;
  const pos = new Float32Array(n*2*3);
  const uv = new Float32Array(n*2*2);
  const idx = [];
  let dist = 0;
  for(let i=0;i<n;i++){
    const x = ptsFlat[2*i], z = ptsFlat[2*i+1];
    const a = Math.max(0,i-1)*2, b = Math.min(n-1,i+1)*2;
    let dx = ptsFlat[b]-ptsFlat[a], dz = ptsFlat[b+1]-ptsFlat[a+1];
    const L = Math.sqrt(dx*dx+dz*dz) || 1; dx/=L; dz/=L;
    const h = Math.atan2(dx, dz);
    const rx = -Math.cos(h), rz = Math.sin(h);
    const nx = -dz, nz = dx;
    const ox = x+rx*LO, oz = z+rz*LO;
    const sv = sArr ? sArr[i] : 0;
    const yL = (typeof y === "function") ? y(ox+nx*halfW, oz+nz*halfW, sv) : y;
    const yR = (typeof y === "function") ? y(ox-nx*halfW, oz-nz*halfW, sv) : y;
    pos[i*6]=ox+nx*halfW; pos[i*6+1]=yL; pos[i*6+2]=oz+nz*halfW;
    pos[i*6+3]=ox-nx*halfW; pos[i*6+4]=yR; pos[i*6+5]=oz-nz*halfW;
    if(i>0) dist += Math.sqrt((x-ptsFlat[2*i-2])*(x-ptsFlat[2*i-2])+(z-ptsFlat[2*i-1])*(z-ptsFlat[2*i-1]));
    // UV v METROCH (U = cela sirka pasu, V = najazdena dlzka). Tiling uz NIE JE
    // v UV, ale v texture.repeat (1/dlažka) - tak ma jedna zdieľana textúra
    // spravne meradlo na kazdej sirke cesty aj na dlhej trasovej usecke.
    const v = dist, u1 = halfW*2;
    uv[i*4]=0; uv[i*4+1]=v; uv[i*4+2]=u1; uv[i*4+3]=v;
    if(i<n-1){ const k=i*2; idx.push(k, k+1, k+2, k+1, k+3, k+2); }
  }
  const g = new THREE.BufferGeometry();
  g.setAttribute("position", new THREE.BufferAttribute(pos,3));
  g.setAttribute("uv", new THREE.BufferAttribute(uv,2));
  // Materiál s vertexColors (chodník) potrebuje color atribút na KAŽDEJ
  // geometrii, inak by mostné chodníky zostali čierne. Tu je základ biela,
  // mestské chodníky si farby prepíšu v buildRoadDetails.
  if(mat && mat.vertexColors){
    g.setAttribute("color", new THREE.BufferAttribute(new Float32Array(n*2*3).fill(1),3));
  }
  g.setIndex(idx);
  g.computeVertexNormals();
  S.DYN_GEO.push(g);
  const m = new THREE.Mesh(g, mat);
  S.scene.add(m);
  staticDone(m, false, true); // vozovka: len prijíma tiene (tenký pás nekreslí tiene)
  return m;
}

export function buildWall(ptsFlat, lateral, y0, y1, mat, sArr){
  const n = ptsFlat.length/2;
  const pos = new Float32Array(n*2*3);
  const uv = new Float32Array(n*2*2);
  const idx = [];
  let dist = 0;
  for(let i=0;i<n;i++){
    if(i>0) dist += Math.sqrt((ptsFlat[2*i]-ptsFlat[2*i-2])*(ptsFlat[2*i]-ptsFlat[2*i-2]) + (ptsFlat[2*i+1]-ptsFlat[2*i-1])*(ptsFlat[2*i+1]-ptsFlat[2*i-1]));
    // UV v metroch/4 (dlažba betónu 2 m) — stena bez UV by pri textúre
    // betónu vzorkovala jediný texel a vyzerala ako jednofarebná fólia.
    uv[i*4] = dist*0.25; uv[i*4+1] = 0;
    uv[i*4+2] = dist*0.25; uv[i*4+3] = 1;
    const x = ptsFlat[2*i], z = ptsFlat[2*i+1];
    const a = Math.max(0,i-1)*2, b = Math.min(n-1,i+1)*2;
    let dx = ptsFlat[b]-ptsFlat[a], dz = ptsFlat[b+1]-ptsFlat[a+1];
    const L = Math.sqrt(dx*dx+dz*dz) || 1; dx/=L; dz/=L;
    const h = Math.atan2(dx, dz);
    const rx = -Math.cos(h), rz = Math.sin(h);
    const sv = sArr ? sArr[i] : 0;
    const y0v = (typeof y0 === "function") ? y0(x+rx*lateral, z+rz*lateral, sv) : y0;
    const y1v = (typeof y1 === "function") ? y1(x+rx*lateral, z+rz*lateral, sv) : y1;
    pos[i*6]=x+rx*lateral; pos[i*6+1]=y0v; pos[i*6+2]=z+rz*lateral;
    pos[i*6+3]=x+rx*lateral; pos[i*6+4]=y1v; pos[i*6+5]=z+rz*lateral;
    if(i<n-1){ const k=i*2; idx.push(k, k+1, k+2, k+1, k+3, k+2); }
  }
  const g = new THREE.BufferGeometry();
  g.setAttribute("position", new THREE.BufferAttribute(pos,3));
  g.setAttribute("uv", new THREE.BufferAttribute(uv,2));
  g.setIndex(idx);
  g.computeVertexNormals();
  S.DYN_GEO.push(g);
  const m = new THREE.Mesh(g, mat);
  S.scene.add(m);
  staticDone(m, true, true);
  return m;
}

const ROUTE_BB = { x0:0, z0:0, x1:0, z1:0 };

export function routeDist2(x, z){
  let best = 1e18;
  for(let i=1;i<=S.ROUTE_N;i++){
    const ax = S.routeX[i-1], az = S.routeZ[i-1];
    const dx = S.routeX[i]-ax, dz = S.routeZ[i]-az;
    const l2 = dx*dx+dz*dz;
    let t = l2 > 0 ? ((x-ax)*dx+(z-az)*dz)/l2 : 0;
    t = t < 0 ? 0 : (t > 1 ? 1 : t);
    const ex = x-(ax+dx*t), ez = z-(az+dz*t);
    const d = ex*ex+ez*ez;
    if(d < best) best = d;
  }
  return best;
}

export function routeBB(){
  ROUTE_BB.x0 = ROUTE_BB.z0 = 1e18; ROUTE_BB.x1 = ROUTE_BB.z1 = -1e18;
  for(let i=0;i<=S.ROUTE_N;i++){
    const x = S.routeX[i], z = S.routeZ[i];
    if(x < ROUTE_BB.x0) ROUTE_BB.x0 = x; if(x > ROUTE_BB.x1) ROUTE_BB.x1 = x;
    if(z < ROUTE_BB.z0) ROUTE_BB.z0 = z; if(z > ROUTE_BB.z1) ROUTE_BB.z1 = z;
  }
}

export function clipWayRoute(L, r, out){
  const hw = L[0], MAXL = 4, r2 = r*r, n = (L.length-1)/2;
  if(n < 2) return;
  let run = null;
  const close = () => { if(run && run.length >= 5) out.push(run); run = null; };
  const push = (x, z) => { if(!run) run = [hw, x, z]; else run.push(x, z); };
  // počiatočný stav MUSÍ byť z prvého vrcholu - inak by sa prvý bod vo vnútri
  // koridoru vykreslil (bol by to zvyšok starej cesty priamo na trase)
  let pin = routeDist2(L[1], L[2]) <= r2;
  let sx = L[1], sz = L[2];
  for(let i=0;i<n-1;i++){
    const ax = L[1+i*2], az = L[1+i*2+1], bx = L[1+(i+1)*2], bz = L[1+(i+1)*2+1];
    // úsek celý mimo koridorovej obdľážnejšiny: bez delenia a bez dotazov na trasu
    if(!(Math.min(ax,bx) <= ROUTE_BB.x1+r && Math.max(ax,bx) >= ROUTE_BB.x0-r &&
         Math.min(az,bz) <= ROUTE_BB.z1+r && Math.max(az,bz) >= ROUTE_BB.z0-r)){
      if(!pin) push(bx, bz);
      sx = bx; sz = bz;
      continue;
    }
    const seg = Math.hypot(bx-ax, bz-az);
    const k = Math.max(1, Math.ceil(seg/MAXL));
    for(let t=1;t<=k;t++){
      const qx = ax+(bx-ax)*t/k, qz = az+(bz-az)*t/k;
      const qin = routeDist2(qx, qz) <= r2;
      if(qin !== pin){                       // priesečík hranice koridoru (bisekcia)
        let lo = 0, hi = 1;
        for(let it=0; it<9; it++){
          const m = (lo+hi)*0.5;
          if((routeDist2(sx+(qx-sx)*m, sz+(qz-sz)*m) <= r2) === pin) lo = m; else hi = m;
        }
        const ix = sx+(qx-sx)*hi, iz = sz+(qz-sz)*hi;
        if(pin) close(); else push(ix, iz);
        pin = qin;
      }
      if(!pin) push(qx, qz);
      sx = qx; sz = qz;
    }
  }
  close();
}

export function mergedStrips(lists, y, mat, lat, cutR){
  const LO = lat || 0;
  let paths = lists;
  if(cutR > 0){
    routeBB();
    const cut = [], r = cutR+2;
    for(let li=0;li<lists.length;li++){
      const L = lists[li], n = (L.length-1)/2;
      let bx0=1e18, bz0=1e18, bx1=-1e18, bz1=-1e18;
      for(let k=1;k<L.length;k+=2){
        const x = L[k], z = L[k+1];
        if(x<bx0) bx0=x; if(x>bx1) bx1=x; if(z<bz0) bz0=z; if(z>bz1) bz1=z;
      }
      if(n < 2 || bx0 > ROUTE_BB.x1+r || bx1 < ROUTE_BB.x0-r || bz0 > ROUTE_BB.z1+r || bz1 < ROUTE_BB.z0-r){
        cut.push(L); continue;   // way celý mimo koridoru - bez zásahu
      }
      clipWayRoute(L, cutR, cut);
    }
    paths = cut;
  }
  let nv = 0, ni = 0;
  for(let li=0;li<paths.length;li++){
    const n = (paths[li].length-1)/2;
    nv += n*2; ni += (n-1)*6;
  }
  const pos = new Float32Array(nv*3);
  const uv = new Float32Array(nv*2);
  const idx = new Uint32Array(ni);
  let v = 0, ii = 0;
  for(let li=0;li<paths.length;li++){
    const L = paths[li], n = (L.length-1)/2;
    let dist = 0;
    for(let i=0;i<n;i++){
      const x = L[1+i*2], z = L[1+i*2+1];
      const a = Math.max(0,i-1), b = Math.min(n-1,i+1);
      let dx = L[1+b*2]-L[1+a*2], dz = L[1+b*2+1]-L[1+a*2+1];
      const Ll = Math.sqrt(dx*dx+dz*dz) || 1; dx/=Ll; dz/=Ll;
      const h = Math.atan2(dx, dz);
      const rx = -Math.cos(h), rz = Math.sin(h);
      const nx = -dz, nz = dx;
      const ox = x+rx*LO, oz = z+rz*LO;
      const yA = (typeof y === "function") ? y(ox+nx*L[0], oz+nz*L[0], L[0]) : y;
      const yB = (typeof y === "function") ? y(ox-nx*L[0], oz-nz*L[0], L[0]) : y;
      pos[v*3]=ox+nx*L[0]; pos[v*3+1]=yA; pos[v*3+2]=oz+nz*L[0];
      pos[v*3+3]=ox-nx*L[0]; pos[v*3+4]=yB; pos[v*3+5]=oz-nz*L[0];
      if(i>0) dist += Math.sqrt((x-L[1+(i-1)*2])*(x-L[1+(i-1)*2])+(z-L[1+(i-1)*2+1])*(z-L[1+(i-1)*2+1]));
      const vv = dist, uu = L[0]*2;   // UV v metroch (vysvetlenie v buildStrip)
      uv[v*2]=0; uv[v*2+1]=vv; uv[v*2+2]=uu; uv[v*2+3]=vv;
      if(i<n-1){ const k=v; idx[ii++]=k; idx[ii++]=k+1; idx[ii++]=k+2; idx[ii++]=k+1; idx[ii++]=k+3; idx[ii++]=k+2; }
      v += 2;
    }
  }
  const g = new THREE.BufferGeometry();
  g.setAttribute("position", new THREE.BufferAttribute(pos,3));
  g.setAttribute("uv", new THREE.BufferAttribute(uv,2));
  g.setIndex(new THREE.BufferAttribute(idx,1));
  g.computeVertexNormals();
  S.DYN_GEO.push(g);
  const m = new THREE.Mesh(g, mat);
  S.scene.add(m);
  staticDone(m, false, true);
  return m;
}

export function mergedBoxes(list, mat, tpl){
  tpl = tpl || S.GEO.box;
  const tp = tpl.attributes.position.array;
  const tn = tpl.attributes.normal.array;
  const tu = tpl.attributes.uv.array;
  const ti = tpl.index.array;
  const n = list.length, NV = tpl.attributes.position.count, NI = tpl.index.count;
  const pos = new Float32Array(n*NV*3);
  const nor = new Float32Array(n*NV*3);
  const uv = new Float32Array(n*NV*2);
  const idx = new Uint32Array(n*NI);
  for(let i=0;i<n;i++){
    const b = list[i];
    const c = Math.cos(b[6]||0), s = Math.sin(b[6]||0);
    for(let v=0;v<NV;v++){
      const lx = tp[v*3]*b[3], ly = tp[v*3+1]*b[4], lz = tp[v*3+2]*b[5];
      const o3 = (i*NV+v)*3, o2 = (i*NV+v)*2;
      pos[o3] = b[0] + lx*c + lz*s;
      pos[o3+1] = b[1] + ly;
      pos[o3+2] = b[2] - lx*s + lz*c;
      let nx = tn[v*3]/b[3], ny = tn[v*3+1]/b[4], nz = tn[v*3+2]/b[5];
      let wx = nx*c + nz*s, wy = ny, wz = -nx*s + nz*c;
      const L = Math.sqrt(wx*wx+wy*wy+wz*wz) || 1;
      nor[o3] = wx/L; nor[o3+1] = wy/L; nor[o3+2] = wz/L;
      uv[o2] = tu[v*2]; uv[o2+1] = tu[v*2+1];
    }
    for(let k=0;k<NI;k++){ idx[i*NI+k] = i*NV + ti[k]; }
  }
  const g = new THREE.BufferGeometry();
  g.setAttribute("position", new THREE.BufferAttribute(pos,3));
  g.setAttribute("normal", new THREE.BufferAttribute(nor,3));
  g.setAttribute("uv", new THREE.BufferAttribute(uv,2));
  g.setIndex(new THREE.BufferAttribute(idx,1));
  S.DYN_GEO.push(g);
  const m = new THREE.Mesh(g, mat);
  S.scene.add(m);
  staticDone(m, true, true);
  return m;
}

// Vracia [pts, sArr] — s-vzorky POČTALI ako modulový `RS`, takže dva body
// volania v buildRoads (`preS`/`postS`) odkazovali na TOTÁŽ pole; druhé volanie
// prepísalo dáta prvého a `pre` dostal s-vzorky z mosta. deckBlend() ich potom
// vytiahol na úroveň DECK_Y a prvých ~45 m trasy od štartu viselo vo vzduchu.
// Vracia sa preto obe polia naraz — žiadny zdieľaný stav medzi volaniami.
export function routeSamplesFlat(s0, s1, step){
  const pts = [];
  const sArr = [];
  if (s1 < 0 || s0 > S.routeLen) return [pts, sArr];
  const i0 = Math.max(0, Math.floor(s0/S.routeLen*S.ROUTE_N));
  const i1 = Math.min(S.ROUTE_N, Math.ceil(s1/S.routeLen*S.ROUTE_N));
  if (i1 < i0) return [pts, sArr];
  for(let i=i0;i<=i1;i+=step){ pts.push(S.routeX[i], S.routeZ[i]); sArr.push(i*S.routeLen/S.ROUTE_N); }
  if(pts.length < 4){ pts.push(S.routeX[i1], S.routeZ[i1]); sArr.push(i1*S.routeLen/S.ROUTE_N); }
  return [pts, sArr];
}

// Deleguje na jediný kanonický vzorec v height.js (wheelGroundY). Cesta
// nemá lat obmedzenie (kreslí sa aj mimo osi), ale Nájazd musí sedieť s fyzikou,
// preto sa nepoužíva vlastná kópia vzorca — inak sa obe rozšli.
export function routeDeckY(x, z, s){
  return wheelGroundY(x, z, s, 0);
}

export function buildRoads(){
  // Tire-wear na vozovke: stredy pruhov sú opotrebované (mätšie, tmavšejšie).
  patchLaneWear(S.MAT.routeAsphalt);
  patchLaneWear(S.MAT.asphalt);

  // Nájazdy mosta sa kreslia presne po fyzike (terén -> DECK_Y), žiadne skoky.
  // (roadY/lineY odstránené: nepoužívali sa — rY/lY volajú routeDeckY, ktorý
  //  je delegát na fyzikálny wheelGroundY.)
  const rY = function(x, z, s){ return routeDeckY(x, z, s); };
  const lY = function(x, z, s){ return routeDeckY(x, z, s)+0.05; };
  const [pre, preS] = routeSamplesFlat(0, S.bridgeS0-2, 4);
  const [post, postS] = routeSamplesFlat(S.bridgeS1+2, S.routeLen, 4);
  buildStrip(pre, S.ROAD_HW, rY, S.MAT.routeAsphalt, 0, preS);   // vozovka 7 m (bias proti miestnym cestám)
  buildStrip(pre, 0.15, lY, S.MAT.white, 0, preS);             // stredová čiara
  buildStrip(post, S.ROAD_HW, rY, S.MAT.routeAsphalt, 0, postS);
  buildStrip(post, 0.15, lY, S.MAT.white, 0, postS);
  // mostovka, zábradlá a piliere — len ak existuje skutočný most (dĺžka > 0)
  if(S.bridgeS1 > S.bridgeS0){
    const [deck, deckS] = routeSamplesFlat(S.bridgeS0-2, S.bridgeS1+2, 2);
    buildStrip(deck, 4.5, S.DECK_Y, S.MAT.bridge);          // mostovka 9 m, tmavý asfalt
    buildStrip(deck, 0.45, S.DECK_Y+0.03, S.MAT.cycle, 2.85); // červené cyklopruhy
    buildStrip(deck, 0.45, S.DECK_Y+0.03, S.MAT.cycle, -2.85);
    buildStrip(deck, 0.5, S.DECK_Y+0.06, S.MAT.sidewalk, 3.8); // svetlé chodníky
    buildStrip(deck, 0.5, S.DECK_Y+0.06, S.MAT.sidewalk, -3.8);
    // Rímsa mosta: betónový pás 0,55 m pod okrajom mostovky. Mostovka je len
    // rovina s nulovou hrúbkou — zospodu a z brehu bola vidieť otvorená hrana.
    // Materiál obrubníka je DoubleSide, takže rímsa je viditeľná z oboch strán
    // (buildWall robí jednu stenu s normálou dovnútra).
    const fasBot = function(x, z, s){ return routeDeckY(x, z, s)-0.55; };
    const fasTop = function(x, z, s){ return routeDeckY(x, z, s)+0.04; };
    buildWall(deck, 4.5, fasBot, fasTop, S.MAT.curb, deckS);
    buildWall(deck, -4.5, fasBot, fasTop, S.MAT.curb, deckS);
    // zábradlá sprevádzajú aj nájazdy (y0 = terén, y1 = vozovka + 1 m)
    const [rail, railS] = routeSamplesFlat(S.bridgeS0-S.RAMP_LEN, S.bridgeS1+S.RAMP_LEN, 2);
    const railTop = function(x, z, s){ return routeDeckY(x, z, s)+1.0; };
    buildWall(rail, 4.35, rY, railTop, S.MAT.rail, railS);  // modré zábradlá
    buildWall(rail, -4.35, rY, railTop, S.MAT.rail, railS);
    // piliere POD mostovkou až na dno koryta Váhu (dno z OSM koryta)
    for(let k=0;k<5;k++){
      const s = S.bridgeS0 + (S.bridgeS1-S.bridgeS0)*(0.12 + k*0.19);
      routePose(s, S._v1, S._hWrap, 0);
      const bot = riverBedY(S._v1.x, S._v1.z)-1.2;
      putBox(S.MAT.pillar, 7, S.DECK_Y-bot, 3, S._v1.x, (S.DECK_Y+bot)/2, S._v1.z, S._hWrap.v);
    }
  }
  const [esc] = routeSamplesFlat(S.routeLen-14, S.routeLen-4, 1); // úniková brána
  buildStrip(esc, 4, function(x, z){ return getTerrainHeight(x, z)+0.21; }, S.MAT.escape);
  buildTownRoads(); // celá sieť (ramená kryje priamo)
  buildRoadDetails(); // chodníky + stredové čiary (potrebujú RGRID/mriežky z townRoads)
}

const RGRID = { cs:10, nx:0, nz:0, head:null, next:null };
const RGRID_GQ = new Int32Array(GQ_MAX);   // vlastný výstupný buffer (pozri gridQuery)

const RPTS = { a:null };

export function buildTownRoads(){
  // koridor = polovica šírky trasy: pod mission asfaltom už užiaden zvyšok starej cesty
  const CUT = S.ROAD_HW;
  mergedStrips(S.osm.roads, function(x, z){ return getTerrainHeight(x, z)+0.15; }, S.MAT.asphalt, 0, CUT);
  mergedStrips(S.osm.dirt, function(x, z){ return getTerrainHeight(x, z)+0.13; }, S.MAT.dirt, 0, CUT);
  const all = S.osm.roads.concat(S.osm.dirt);
  const alinks = S.osm.links;
  for(let li=0;li<all.length;li++){
    const L = all[li], n = (L.length-1)/2;
    if(n < 2) continue; // v dátach sa nevyskytuje (indexy musia sedieť s links)
    const pts = new Float32Array(n*2), cum = new Float32Array(n);
    let dist = 0;
    for(let i=0;i<n;i++){
      pts[i*2] = L[1+i*2]; pts[i*2+1] = L[1+i*2+1];
      if(i>0) dist += Math.hypot(pts[i*2]-pts[i*2-2], pts[i*2+1]-pts[i*2-1]);
      cum[i] = dist;
    }
    S.townRoads.push({ pts:pts, cum:cum, len:dist, n:n, hw:L[0],
      l0: alinks[li] ? alinks[li][0] : [], l1: alinks[li] ? alinks[li][1] : [] });
  }
  // vzorky každého povrchu do mriežky (trasa + mesto + okruhy kruháčov)
  // POZOR: interpolácia po 3 m pozdĺž segmentov (vrcholy OSM sú riedke!)
  const samples = [];
  for(let i=0;i<=S.ROUTE_N;i+=2){ samples.push(S.routeX[i], S.routeZ[i]); }
  for(let li=0;li<all.length;li++){
    const L = all[li], n = (L.length-1)/2;
    for(let i=1;i<n;i++){
      const ax = L[1+(i-1)*2], az = L[1+(i-1)*2+1];
      const bx = L[1+i*2], bz = L[1+i*2+1];
      const segL = Math.sqrt((bx-ax)*(bx-ax)+(bz-az)*(bz-az));
      const steps = Math.max(1, Math.round(segL/3));
      for(let k=(i===1?0:1);k<=steps;k++){
        samples.push(ax+(bx-ax)*k/steps, az+(bz-az)*k/steps);
      }
    }
  }
  const rbs = S.osm.rounds;
  for(let r=0;r<rbs.length;r++){
    for(let a=0;a<24;a++){
      const t = a/24*Math.PI*2;
      samples.push(rbs[r][0]+Math.cos(t)*rbs[r][2], rbs[r][1]+Math.sin(t)*rbs[r][2]);
    }
  }
  const ns = samples.length/2;
  RPTS.a = new Float32Array(samples);
  RGRID.nx = Math.ceil((S.GB.x1-S.GB.x0)/RGRID.cs);
  RGRID.nz = Math.ceil((S.GB.z1-S.GB.z0)/RGRID.cs);
  RGRID.head = new Int32Array(RGRID.nx*RGRID.nz).fill(-1);
  RGRID.next = new Int32Array(ns);
  for(let i=0;i<ns;i++){ gridAdd(RGRID, RPTS.a[i*2], RPTS.a[i*2+1], i); }
}

export function roadDist2(x, z){
  const n = gridQuery(RGRID, x, z, 1, RGRID_GQ);
  let best = 1e18;
  for(let i=0;i<n;i++){
    const id = RGRID_GQ[i];
    const dx = RPTS.a[id*2]-x, dz = RPTS.a[id*2+1]-z;
    const d = dx*dx+dz*dz;
    if(d < best) best = d;
  }
  return best;
}

export function buildRoundabouts(){
  const numerals = ["I", "II", "III", "IV"];
  const order = [];
  for(let i=0;i<S.osm.roundabouts.length;i++){ order.push([S.osm.roundabouts[i][3], i]); }
  order.sort(function(a,b){ return a[0]-b[0]; });
  const rank = [];
  for(let k=0;k<order.length;k++){ rank[order[k][1]] = k; }
  // Obrubník ostrovčeka: prstenec + valcová stena, všetky kruháče v JEDNOM
  // merge (1 draw call). Bez neho tráva končí 30 cm nad asfaltom otvorenou
  // hranou a zospodu je vidieť dieru do terénu.
  const cbPos = [], cbUV = [], cbIdx = [];
  const curbRing = (cx, cz, rOut, band, yTop, yBot, seg) => {
    const base = cbPos.length/3;
    for(let k=0;k<=seg;k++){
      const a = k/seg*Math.PI*2, ca = Math.cos(a), sa = Math.sin(a);
      cbPos.push(cx+ca*(rOut-band), yTop, cz+sa*(rOut-band),
                 cx+ca*rOut,         yTop, cz+sa*rOut);
      cbUV.push(k/seg*Math.PI*2*rOut*0.25, 0, k/seg*Math.PI*2*rOut*0.25, band*0.25);
    }
    for(let k=0;k<seg;k++){
      const b = base + k*2;
      cbIdx.push(b, b+2, b+1, b+1, b+2, b+3);
    }
    // vonkajšia stena prstenca (normála von z kruháča)
    const base2 = cbPos.length/3, h = yTop - yBot;
    for(let k=0;k<=seg;k++){
      const a = k/seg*Math.PI*2, ca = Math.cos(a), sa = Math.sin(a);
      cbPos.push(cx+ca*rOut, yTop, cz+sa*rOut,
                 cx+ca*rOut, yBot, cz+sa*rOut);
      cbUV.push(k*rOut*Math.PI*2/seg*0.25, 0, k*rOut*Math.PI*2/seg*0.25, h*0.25);
    }
    for(let k=0;k<seg;k++){
      const b = base2 + k*2;
      cbIdx.push(b, b+2, b+1, b+1, b+2, b+3);
    }
  };
  // okruhy + ostrovčeky VŠETKÝCH kruháčov mesta
  const all = S.osm.rounds;
  for(let i=0;i<all.length;i++){
    // B31: okruh na 80 segmentov obvodu (56 dalo pri 14 m priemere viditelnú
    // viditeľnú mnohouholníkovú hranu na vozovke). UV v metroch a posuny po meshSample
    // zostávajú nezmenené.
    const ring = new THREE.RingGeometry(all[i][2]-3, all[i][2]+3, 80);
    ring.rotateX(-Math.PI/2);
    S.DYN_GEO.push(ring);
    const rgy = getTerrainHeight(all[i][0], all[i][1]);
    const rp = ring.attributes.position;
    for(let v=0;v<rp.count;v++){
      rp.setY(v, meshSample(all[i][0]+rp.getX(v), all[i][1]+rp.getZ(v))-rgy);
    }
    ring.computeVertexNormals(); // správne PBR svetlo na sklopenom okruhu
    // UV okruhu v METROCH (RingGeometry dáva 0..1 cez celý obdĺžnik, takže pri
    // tilingu 1/4 by sa asfalt roztiahol na 40 m dlhú dlažbu). Radiálne aj
    // obvodovo od stredu v centroch - mriežka asfaltu na kruháči je tak v
    // rovnakom meradle ako na vozovkách.
    const ru = ring.attributes.uv, rpp = ring.attributes.position;
    for(let v=0;v<ru.count;v++) ru.setXY(v, rpp.getX(v), rpp.getZ(v));
    ru.needsUpdate = true;
    const m = new THREE.Mesh(ring, S.MAT.asphalt);
    m.position.set(all[i][0], rgy+0.16, all[i][1]);
    S.scene.add(m);
    staticDone(m, false, true);
    // ostrovček: vlastná kruhová platňa namiesto zdieľaného valca — tak dostane
    // plánarne UV v metroch/16 a vertex-tint (rovnaká tráva ako parky) namiesto
    // roztiahnutej dlažby z texelov valca.
    const ir = all[i][2]-2.9;
    const islGeo = new THREE.CircleGeometry(ir, 40);
    islGeo.rotateX(-Math.PI/2);
    const iu = islGeo.attributes.uv, ip = islGeo.attributes.position;
    const ivc = new Float32Array(ip.count*3);
    for(let v=0;v<ip.count;v++){
      const wx = all[i][0]+ip.getX(v), wz = all[i][1]+ip.getZ(v);
      iu.setXY(v, wx/16, wz/16);
      const nv = 0.92+(sxNoise(wx*0.013+9.1, wz*0.013-4.4)*0.5+0.5)*0.16;
      ivc[v*3] = 0.967*nv; ivc[v*3+1] = 1.473*nv; ivc[v*3+2] = 0.920*nv;
    }
    iu.needsUpdate = true;
    islGeo.setAttribute("color", new THREE.BufferAttribute(ivc, 3));
    islGeo.computeVertexNormals();
    S.DYN_GEO.push(islGeo);
    // Raycaster zhora nadol: ostrovček presne na terén
    const islY = groundRayY(all[i][0], all[i][1], rgy)+0.30;
    const isl = new THREE.Mesh(islGeo, S.MAT.island);
    isl.position.set(all[i][0], islY, all[i][1]);
    S.scene.add(isl);
    staticDone(isl, true, true);
    // obrubník okolo ostrovčeka (0,35 m široký, 2 cm nad trávou). Stena ide
    // 0,35 m POD terén, aby na svahu nič netrčalo ani neviselo.
    curbRing(all[i][0], all[i][1], ir, 0.35, islY+0.02, rgy-0.35, 40);
  }
  if (cbPos.length){
    const cbg = new THREE.BufferGeometry();
    cbg.setAttribute("position", new THREE.BufferAttribute(new Float32Array(cbPos), 3));
    cbg.setAttribute("uv", new THREE.BufferAttribute(new Float32Array(cbUV), 2));
    cbg.setIndex(cbIdx);
    cbg.computeVertexNormals();
    S.DYN_GEO.push(cbg);
    const cbm = new THREE.Mesh(cbg, S.MAT.curb);
    S.scene.add(cbm);
    staticDone(cbm, false, true);
  }
  // pamätník stojacej kolóny na jednotke (prvý v smere úniku) — len ak existuje kruháč
  if (S.osm.roundabouts && S.osm.roundabouts.length) {
    const r0 = S.osm.roundabouts[order[0][1]];
    const mgy = groundRayY(r0[0], r0[1], getTerrainHeight(r0[0], r0[1])); // Raycaster kotva
    const mon = new THREE.Mesh(S.GEO.cone, S.MAT.concrete);
    mon.scale.set(3, 5, 3);
    mon.position.set(r0[0], mgy+3.0, r0[1]);
    S.scene.add(mon);
    staticDone(mon, true, true);
    const ball = new THREE.Mesh(S.GEO.box, S.MAT.brakeOn);
    ball.scale.set(0.8,0.8,0.8);
    ball.position.set(r0[0], mgy+5.8, r0[1]);
    S.scene.add(ball);
    staticDone(ball, false, false);
    for(let i=0;i<S.osm.roundabouts.length;i++){
      const r = S.osm.roundabouts[i];
      regLabel("KRUHÁČ " + (numerals[rank[i]] || "?"), 0.9, r[0], getTerrainHeight(r[0], r[1])+9.5, r[1], true);
    }
  }
}

export function buildRails(){
  // štrk + koľaje + železničné mosty ponad vodu
  const rl = S.osm.rails;
  if(rl && rl.length){
    const ball = [], tops = [];
    for(let i=0;i<rl.length;i++){ ball.push([2].concat(rl[i])); tops.push([0.8].concat(rl[i])); }
    mergedStrips(ball, function(x, z){ return getTerrainHeight(x, z)+0.12; }, S.MAT.ballast);
    mergedStrips(tops, function(x, z){ return getTerrainHeight(x, z)+0.17; }, S.MAT.dark);
  }
  const rb = S.osm.rbridges;
  if(rb){
    for(let i=0;i<rb.length;i++){
      putBox(S.MAT.concrete, 6, 2.5, rb[i][3]+8, rb[i][0], -1.0, rb[i][1], rb[i][2]);
    }
  }
}

export function pointInRing(px, pz, ring, mar){
  const n = ring.length/2;
  if(n < 3) return false;
  const m2 = mar*mar;
  let inside = false;
  for(let i=0, j=n-1;i<n;j=i++){
    const ax = ring[i*2], az = ring[i*2+1], bx = ring[j*2], bz = ring[j*2+1];
    // vzdialenosť bodu od úsečky AB
    const ex = bx-ax, ez = bz-az;
    const t = Math.max(0, Math.min(1, ((px-ax)*ex+(pz-az)*ez)/(ex*ex+ez*ez || 1)));
    const dx = px-(ax+ex*t), dz = pz-(az+ez*t);
    if(dx*dx+dz*dz <= m2) return true;
    if(((az > pz) !== (bz > pz)) && (px < (bx-ax)*(pz-az)/(bz-az)+ax)) inside = !inside;
  }
  return inside;
}

export function buildGreens(){
  // parky + cintoríny: fľaky + tabule (mimo korýt vôd, mimo Námestia)
  const gs = S.osm.greens;
  if(!gs) return;
  let sqX = -1165, sqZ = -644; // fallback: Námestie sv. Michala
  const tl = S.osm.tlabels;
  for(let ti=0;ti<tl.length;ti++){
    if(tl[ti][2].indexOf("Námestie") === 0){ sqX = tl[ti][0]; sqZ = tl[ti][1]; break; }
  }
  const wl = S.osm.water;
  const CELL = 8;       // jemnejšie než bunka terénu: overlay nepretína jej trojuholníky
  const LIFT = 0.12;    // nad terénom, aby neblikalo (zvýšené proti z-fighting)
  for(let i=0;i<gs.length;i++){
    const g = gs[i], ring = g[5], flag = g[6]|0;
    if(!ring || ring.length < 6) continue;
    if(flag & 1) continue;   // súkromné obytné záhrady (access=private) sa nekreslia
    // voda: preskočiť len keď koryto rieky (os vody) pretína SAMOTNÝ obrys parku,
    // nie keď je park blízko brehu - inak by zmizol aj cintorín pri brehu Váhu
    let wet = false;
    for(let wI=0;wI<wl.length && !wet;wI++){
      const L = wl[wI];
      for(let k=1;k+1<L.length && !wet;k+=2){
        if(pointInRing(L[k], L[k+1], ring, 0)) wet = true;
      }
    }
    if(wet) continue;
    // trávniky na Námestí: celé zmazané (levitovali nad dláždeným námestím)
    const sdx = g[0]-sqX, sdz = g[1]-sqZ;
    if(sdx*sdx+sdz*sdz < 150*150) continue;
    // 1) triangulácia skutočného obrysu (ShapeUtils = earcut, drží aj vykrojené plochy)
    const cont = [];
    for(let k=0;k<ring.length;k+=2) cont.push(new THREE.Vector2(ring[k], ring[k+1]));
    let tris = [];
    try{ tris = THREE.ShapeUtils.triangulateShape(cont, []) || []; }
    catch(e){ tris = []; }
    if(tris.length && tris[0].length === undefined){   // staršie three vracalo plochý zoznam
      const f = [];
      for(let k=0;k+2<tris.length;k+=3) f.push([tris[k], tris[k+1], tris[k+2]]);
      tris = f;
    }
    // 2) delenie na trojuholníky s hranou <= CELL, každý vrchol zavesený na terén
    // Trávniková paleta = GCPAL.grass (ground.js: tcol(0x4a7c36) = 0.967/1.473/0.920),
    // rovnaký svetelný tint ako terén; UV v metroch/16 sedí na parkGrass klon
    // (repeat 1,1 = jedna dlažba na 16 m, zátka rovnaká ako na ostrovčekoch).
    const pos = [], idx = [], vmap = new Map();
    const uv = [], vc = [];
    const GRASS_TONE = [0.967, 1.473, 0.920];
    const vtx = (x, z) => {
      const kk = ((x*8)|0)+'|'+((z*8)|0);   // 12.5 cm raster: spoločné vrcholy sa spoja
      let id = vmap.get(kk);
      if(id === undefined){
        id = pos.length/3;
        vmap.set(kk, id);
        pos.push(x, getTerrainHeight(x, z)+LIFT, z);
        uv.push(x/16, z/16);
        const nv = 0.92+(sxNoise(x*0.013+9.1, z*0.013-4.4)*0.5+0.5)*0.16;
        vc.push(GRASS_TONE[0]*nv, GRASS_TONE[1]*nv, GRASS_TONE[2]*nv);
      }
      return id;
    };
    for(let t=0;t<tris.length;t++){
      const A = cont[tris[t][0]], B = cont[tris[t][1]], C = cont[tris[t][2]];
      if(!A || !B || !C) continue;
      const stack = [[A.x, A.y, B.x, B.y, C.x, C.y]];
      let guard = 0;
      while(stack.length && guard++ < 100000){
        const q = stack.pop();
        const ax=q[0], az=q[1], bx=q[2], bz=q[3], cx=q[4], cz=q[5];
        const m = Math.max(Math.hypot(bx-ax,bz-az), Math.hypot(cx-bx,cz-bz), Math.hypot(ax-cx,az-cz));
        if(m > CELL){   // delenie na 4 podtroj.
          const mx=(ax+bx)/2, mz=(az+bz)/2, nx=(bx+cx)/2, nz=(bz+cz)/2, ox=(cx+ax)/2, oz=(cz+az)/2;
          stack.push([ax,az,mx,mz,ox,oz], [mx,mz,bx,bz,nx,nz], [ox,oz,nx,nz,cx,cz], [mx,mz,nx,nz,ox,oz]);
        }else{
          const i0 = vtx(ax,az), i1 = vtx(bx,bz), i2 = vtx(cx,cz);
          if(i0 !== i1 && i1 !== i2 && i0 !== i2) idx.push(i0, i1, i2);
        }
      }
    }
    if(idx.length){
      // poradie vrcholov: 2D kontúra v rovine (x,z) dáva normálu dole - otočiť, nech
      // plocha svieti zhora a nepodlieha zadným stenám
      let a2 = 0;
      for(let t=0;t<idx.length;t+=3){
        const a = idx[t]*3, b = idx[t+1]*3, c = idx[t+2]*3;
        a2 += (pos[b]-pos[a])*(pos[c+2]-pos[a+2]) - (pos[b+2]-pos[a+2])*(pos[c]-pos[a]);
      }
      if(a2 > 0){
        for(let t=0;t<idx.length;t+=3){ const s = idx[t+1]; idx[t+1] = idx[t+2]; idx[t+2] = s; }
      }
      const geo = new THREE.BufferGeometry();
      geo.setAttribute("position", new THREE.Float32BufferAttribute(pos, 3));
      geo.setAttribute("uv", new THREE.Float32BufferAttribute(uv, 2));
      geo.setAttribute("color", new THREE.Float32BufferAttribute(vc, 3));
      geo.setIndex(idx);
      geo.computeVertexNormals();
      const mesh = new THREE.Mesh(geo, S.MAT.park);
      S.scene.add(staticDone(mesh, false, true));
    }
    if(g[4]){
      const pgy = getTerrainHeight(g[0], g[1]);
      const lbl = makeLabel(g[4], 0.8);
      lbl.position.set(g[0], pgy+8, g[1]);
      S.scene.add(lbl);
      lbl.updateMatrix(); lbl.matrixAutoUpdate = false;
    }
  }
}

export function buildCemetery(){
  let cx = -583, cz = -266, hw = 180, hl = 166;
  const gs = S.osm.greens;
  for(let gi=0;gi<gs.length;gi++){
    if(gs[gi][4] && gs[gi][4].indexOf("Cintor") === 0){ cx = gs[gi][0]; cz = gs[gi][1]; hw = gs[gi][2]/2; hl = gs[gi][3]/2; break; }
  }
  let seed = 424242;
  function rnd(){ seed = (seed*1103515245 + 12345) & 0x7fffffff; return seed/0x7fffffff; }
  const crossV = [], crossH = [], posts = [];
  for(let gx=0;gx<8;gx++){
    for(let gz=0;gz<6;gz++){
      const x = cx-hw+40+gx*((hw*2-80)/7)+(rnd()-0.5)*8;
      const z = cz-hl+40+gz*((hl*2-80)/5)+(rnd()-0.5)*8;
      if(roadDist2(x, z) < 40) continue;
      const gy = getTerrainHeight(x, z);
      const s = 0.9+rnd()*0.4;
      crossV.push([x, gy+0.55*s, z, 0.25, 1.1*s, 0.25, rnd()*3.14]);
      crossH.push([x, gy+0.75*s, z, 0.7, 0.18, 0.18, 0]);
    }
  }
  const per = 2*(hw*2+hl*2);
  const nP = Math.floor(per/8);
  for(let pi=0;pi<nP;pi++){
    const t = pi/nP*per;
    const w2 = hw*2, h2 = hl*2;
    let x, z;
    if(t < w2){ x = cx-hw+t; z = cz-hl; }
    else if(t < w2+h2){ x = cx+hw; z = cz-hl+(t-w2); }
    else if(t < 2*w2+h2){ x = cx+hw-(t-w2-h2); z = cz+hl; }
    else { x = cx-hw; z = cz+hl-(t-2*w2-h2); }
    x = Math.max(cx-hw+3, Math.min(cx+hw-3, x));
    z = Math.max(cz-hl+3, Math.min(cz+hl-3, z));
    posts.push([x, getTerrainHeight(x, z)+0.55, z, 0.3, 1.1, 0.3, 0]);
  }
  if(crossV.length) mergedBoxes(crossV, S.MAT.concrete, S.GEO.box);
  if(crossH.length) mergedBoxes(crossH, S.MAT.concrete, S.GEO.box);
  if(posts.length) mergedBoxes(posts, S.MAT.concrete, S.GEO.box);
}

export function buildRoute(){
  const flat = S.osm.route;
  const n = flat.length/2;
  const pts = [];
  for(let i=0;i<n;i++){ pts.push(new THREE.Vector3(flat[2*i], 0, flat[2*i+1])); }
  // centripetalná parametrizácia: žiadne slučky/špičky v zákrutách
  const curve = new THREE.CatmullRomCurve3(pts, false, "centripetal");
  S.routeLen = curve.getLength();
  const spaced = curve.getSpacedPoints(S.ROUTE_N);
  for(let i=0;i<=S.ROUTE_N;i++){
    S.routeX[i] = spaced[i].x;
    S.routeZ[i] = spaced[i].z;
  }
  for(let i=0;i<=S.ROUTE_N;i++){
    const a = Math.max(0, i-1), b = Math.min(S.ROUTE_N, i+1);
    S.routeH[i] = Math.atan2(S.routeX[b]-S.routeX[a], S.routeZ[b]-S.routeZ[a]);
  }
  // rozbal uhly do spojitej vetvy + kĺzavý priemer: riadenie bez trhnutí
  // (pozície ostávajú presne na krivke, vyhladzuje sa len kurz áut)
  let prev = S.routeH[0];
  const uw = new Float64Array(S.ROUTE_N+1);
  uw[0] = prev;
  for(let i=1;i<=S.ROUTE_N;i++){
    let d = S.routeH[i]-prev;
    if(d > Math.PI) d -= Math.PI*2; else if(d < -Math.PI) d += Math.PI*2;
    prev += d; uw[i] = prev;
  }
  for(let i=0;i<=S.ROUTE_N;i++){
    let s = 0, c = 0;
    for(let j=Math.max(0,i-4);j<=Math.min(S.ROUTE_N,i+4);j++){ s += uw[j]; c++; }
    S.routeH[i] = s/c;
  }
  // preškáluj OSM staničenia na dĺžku vyhladenej krivky
  const k = S.routeLen / S.osm.length;
  S.bridgeS0 = S.osm.bridge[0]*k; S.bridgeS1 = S.osm.bridge[1]*k;
  S.bridgeLen = S.osm.bridge[2];
  S.roundS.length = 0;
  for(let i=0;i<S.osm.roundabouts.length;i++){ S.roundS.push(S.osm.roundabouts[i][3]*k); }
  S.streetS.length = 0;
  for(let i=0;i<S.osm.streets.length;i++){
    const st = S.osm.streets[i];
    S.streetS.push([st[0]*k, st[1]*k, st[2]]);
  }
}

export function routePose(s, out, outH, lat){
  let f = (s / S.routeLen) * S.ROUTE_N;
  if(f < 0) f = 0;
  if(f > S.ROUTE_N - 1) f = S.ROUTE_N - 1;
  const i = Math.floor(f), t = f - i;
  const cx = S.routeX[i] + (S.routeX[i+1]-S.routeX[i])*t;
  const cz = S.routeZ[i] + (S.routeZ[i+1]-S.routeZ[i])*t;
  let d = S.routeH[i+1]-S.routeH[i];
  if(d > Math.PI) d -= Math.PI*2; else if(d < -Math.PI) d += Math.PI*2;
  const h = S.routeH[i] + d*t;
  const L = lat || 0;
  out.set(cx + (-Math.cos(h))*L, 0, cz + (Math.sin(h))*L);
  outH.v = h;
  return h;
}

// ---------- MESTSKÉ DETAILY CEST: chodníky a stredové čiary ----------
// Dva merged meshe (jeden chodníky, jeden čiary). Detaily:
//  - chodníky na OBOCH stranách asfaltových ciest hw >= 2.8: stred v osi
//    + (hw+1.6), pol šírky 0.8 (celý pás 1.6 m), y = terén + 0.16;
//  - stredové čiary 3 m dlhé s 6 m medzerou, šírka 0.14 m, y = terén+0.16.
// FILTRÁCIA KRIŽOVATIEK: roadDist2 je NEPOUŽITEĽNÉ (vzorky vlastnej osi sú
// vždy v nule, takže by test zahodil celú cestu). Namiesto toho sa buduje
// vlastná mriežka SEGMENTOV (20 m bunky) a meria sa vzdialenosť bodu k
// úsečkám INÝCH ciest (vrátane trasy 513 a okruhov kruháčov).
// Idempotentné: volá sa raz z buildRoads.
const DGRID = new Map();
let DGRID_ON = false;
function dSegD2(px, pz, ax, az, bx, bz){
  const ex = bx-ax, ez = bz-az;
  const L2 = ex*ex+ez*ez;
  let t = L2 > 0 ? ((px-ax)*ex+(pz-az)*ez)/L2 : 0;
  if(t < 0) t = 0; else if(t > 1) t = 1;
  const qx = px-(ax+ex*t), qz = pz-(az+ez*t);
  return qx*qx+qz*qz;
}
function dGridAdd(ax, az, bx, bz, hw, li){
  const x0 = Math.min(ax,bx)-4, x1 = Math.max(ax,bx)+4;
  const z0 = Math.min(az,bz)-4, z1 = Math.max(az,bz)+4;
  for(let cx=Math.floor((x0-S.GB.x0)/20); cx<=Math.floor((x1-S.GB.x0)/20); cx++){
    for(let cz=Math.floor((z0-S.GB.z0)/20); cz<=Math.floor((z1-S.GB.z0)/20); cz++){
      const k = (cx+500)*1000 + (cz+500);
      let a = DGRID.get(k);
      if(!a){ a = []; DGRID.set(k, a); }
      a.push(ax,az,bx,bz,hw,li);
    }
  }
}
// true, ak je bod bližie než (hw segmentu + pad) k úsečke inej cesty ako liEx
function dGridNear(x, z, pad, liEx){
  const cx = Math.floor((x-S.GB.x0)/20), cz = Math.floor((z-S.GB.z0)/20);
  let any = false;
  for(let ax=-1;ax<=1 && !any;ax++){ for(let az=-1;az<=1 && !any;az++){
    const a = DGRID.get((cx+ax+500)*1000 + (cz+az+500));
    if(!a) continue;
    for(let s=0;s<a.length;s+=6){
      if(a[s+5] === liEx) continue;
      const rr = a[s+4]+pad;
      if(dSegD2(x, z, a[s], a[s+1], a[s+2], a[s+3]) < rr*rr){ any = true; break; }
    }
  }}
  return any;
}
// ostrovčeky kruháčov: nič (chodník/čiara) nestojí v strede okruhu ani láme
// uličku tesne pri okruhu
function detailRoundSkip(x, z){
  const rbs = S.osm.rounds;
  for(let r2=0;r2<rbs.length;r2++){
    const dx = x-rbs[r2][0], dz = z-rbs[r2][1], lim = rbs[r2][2]+3.5;
    if(dx*dx+dz*dz < lim*lim) return true;
  }
  return false;
}
// ---------- POMOCNÉ FUNKCIE PRE CLUTTER ----------
function addStreetClutter(R, manholes, bollards) {
  for (let i = 1; i < R.n; i++) {
    const ax = R.pts[i * 2 - 2], az = R.pts[i * 2 - 1];
    const bx = R.pts[i * 2], bz = R.pts[i * 2 + 1];
    const ex = bx - ax, ez = bz - az;
    const L = Math.hypot(ex, ez);
    if (L < 0.5) continue;

    const nx = -ez / L, nz = ex / L;
    const midX = (ax + bx) / 2, midZ = (az + bz) / 2;
    const y = getTerrainHeight(midX, midZ) + 0.16;

    // 1. Obrubníky tu zámerne NIE sú: box mal dlhú os lokálne Z, ale rotácia
    // Math.atan2(nx, nz) ho natočila pozdĺž NORMÁLY — každý diel tak ležal
    // naprieč vozovkou ako biela priečka. Skutočný obrubník kreslí kernáč
    // (kbPos nižšie) presne po okraji chodníka.

    // 3. Kanalizačné poklopy (Manholes) - náhodne na vozovke
    if (Math.random() < 0.05) {
      manholes.push([midX, y + 0.01, midZ, 0.6, 0.05, 0.6, 0]);
    }

    // 4. Stĺpiky (Bollards) - pri chodníku
    if (Math.random() < 0.1) {
      for (let side = -1; side <= 1; side += 2) {
        bollards.push([midX + nx * side * (R.hw + 1.2), y + 0.25, midZ + nz * side * (R.hw + 1.2), 0.1, 0.5, 0.1, 0]);
      }
    }

    // Lampy tu zámerne NIE sú: 4 m žiariace valce v MAT.lampOn vyzerali ako
    // žlté piliere po oboch stranách každej ulice. Pouličné lampy stavia
    // props.js (addLamp) s kovovým stĺpom, ramenom a hlavou.
  }
}

export function buildRoadDetails(){
  if(!S.townRoads.length || DGRID_ON) return;
  DGRID_ON = true;
  // Kolektory pre clutter
  const manholes = [], bollards = [];

  // 1) mriežka segmentov: mestské (asfalt + špina), trasa 513 a okruhy kruháčov
  for(let li=0;li<S.townRoads.length;li++){
    const R = S.townRoads[li];
    for(let i=1;i<R.n;i++){
      dGridAdd(R.pts[i*2-2], R.pts[i*2-1], R.pts[i*2], R.pts[i*2+1], R.hw, li);
    }
    // Pridať clutter
    addStreetClutter(R, manholes, bollards);
  }
  for(let i=0;i<S.ROUTE_N;i++){
    dGridAdd(S.routeX[i], S.routeZ[i], S.routeX[i+1], S.routeZ[i+1], S.ROAD_HW, -1);
  }
  const rbs = S.osm.rounds;
  for(let r2=0;r2<rbs.length;r2++){
    for(let a2=0;a2<24;a2++){
      const t0 = a2/24*6.2832, t1 = (a2+1)/24*6.2832;
      dGridAdd(rbs[r2][0]+Math.cos(t0)*rbs[r2][2], rbs[r2][1]+Math.sin(t0)*rbs[r2][2],
               rbs[r2][0]+Math.cos(t1)*rbs[r2][2], rbs[r2][1]+Math.sin(t1)*rbs[r2][2], 3, -1);
    }
  }
  // 2) CHODNÍKY — pásmo po celých asfaltových cestách hw >= 2.8, obe strany.
  // Rohy quadu: A1/A2 (vnútro/vonko) na začiatku segmentu, B1/B2 na konci;
  // poradie indexov volí strana, aby normál vychádzal zhora (+y).
  const swPos = [], swUV = [], swCol = [], swIdx = [];
  let swQ = 0;
  // Špina na chodníku: pri budove (vonkajší okraj pásu) je najtmavšia, pri
  // obrubníku ju drží stekaná voda. Dve oktávy šumu = škvrny aj jemné zrno.
  const walkGrime = function(x, z, edge){
    const n1 = sxNoise(x*0.33 + 7.3, z*0.33 - 2.1)*0.5 + 0.5;
    const n2 = sxNoise(x*1.7 - 4.7, z*1.7 + 6.9)*0.5 + 0.5;
    const base = edge ? 0.70 : 0.90;
    return Math.max(0.50, Math.min(0.98, base + (n1 - 0.5)*0.22 + (n2 - 0.5)*0.07));
  };
  // KERNÁČE (obrubníky): široký pohľadový plech kotvený na vozovke v šírke
  // mestnej cesty — valcům klesá k vozovke, nosí sa na hodnote komory
  // (terén + 0,28) priečne od okraja vozovky (vozovka + 0,15). Rohy na teréne
  // zvlášť, aby kernáč vzlal mikroreliéf ako chodník.
  const kbPos = [], kbUV = [], kbCol = [], kbIdx = [];
  let kbQ = 0;
  for(let li=0;li<S.osm.roads.length && li<S.townRoads.length;li++){
    const R = S.townRoads[li];
    if(R.hw < 2.8) continue;
    for(let side=-1;side<=1;side+=2){
      for(let i=1;i<R.n;i++){
        const ax = R.pts[i*2-2], az = R.pts[i*2-1], bx = R.pts[i*2], bz = R.pts[i*2+1];
        const ex = bx-ax, ez = bz-az;
        const L = Math.hypot(ex, ez);
        if(L < 0.3) continue;
        const nx = -ez/L, nz = ex/L;
        const o1 = side*(R.hw+0.8), o2 = side*(R.hw+2.4);
        const mx = (ax + bx)/2 + nx*(o1+o2)/2, mz = (az + bz)/2 + nz*(o1+o2)/2;
        // križovatka: stred offsetového segmentu blízko inej cesty = preskočiť
        if(dGridNear(mx, mz, 0.5, li)) continue;
        if(detailRoundSkip(mx, mz)) continue;
        // SUBDIVÍZIA: jeden segment sa rozdelí na menšie kúsky (max ~4 m),
        // aby chodník nasledoval terén a neplával. Každý kúsok sa samostatne
        // pritiahne k terénu (getTerrainHeight na všetkých 4 rohoch).
        const steps = Math.max(1, Math.ceil(L/4));
        const v0 = R.cum[i-1], v1 = R.cum[i];
        for(let st=0; st<steps; st++){
          const t0 = st/steps, t1 = (st+1)/steps;
          const a0x = ax + ex*t0, a0z = az + ez*t0;
          const a1x = ax + ex*t1, a1z = az + ez*t1;
          const i0x = a0x + nx*o1, i0z = a0z + nz*o1;
          const i1x = a1x + nx*o1, i1z = a1z + nz*o1;
          const o0x = a0x + nx*o2, o0z = a0z + nz*o2;
          const o1x = a1x + nx*o2, o1z = a1z + nz*o2;
          const yI0 = getTerrainHeight(i0x, i0z) + 0.16;
          const yI1 = getTerrainHeight(i1x, i1z) + 0.16;
          const yO0 = getTerrainHeight(o0x, o0z) + 0.16;
          const yO1 = getTerrainHeight(o1x, o1z) + 0.16;
          // UV v metroch: u 0 (vnútro) .. 1.6 (vonko), v = celková dĺžka po ceste
          const vv0 = v0 + (v1-v0)*t0;
          const vv1 = v0 + (v1-v0)*t1;
          swPos.push(i0x, yI0, i0z, i1x, yI1, i1z, o0x, yO0, o0z, o1x, yO1, o1z);
          swUV.push(0, vv0, 0, vv1, 1.6, vv0, 1.6, vv1);
          // Farba: vnútro (obrubník) svetlejšie, vonkajšok (budovy) so špinou.
          const gI0 = walkGrime(i0x, i0z, 0), gI1 = walkGrime(i1x, i1z, 0);
          const gO0 = walkGrime(o0x, o0z, 1), gO1 = walkGrime(o1x, o1z, 1);
          swCol.push(gI0, gI0, gI0, gI1, gI1, gI1, gO0, gO0, gO0, gO1, gO1, gO1);
          // poradie indexov: side +1 → [0,2,1, 1,2,3]; side −1 → zrkadlo [0,1,2, 1,3,2]
          const b4 = swQ*4;
          if(side > 0){
            swIdx.push(b4, b4+2, b4+1, b4+1, b4+2, b4+3);
          } else {
            swIdx.push(b4, b4+1, b4+2, b4+1, b4+3, b4+2);
          }
          swQ++;
          // KERNÁČ: nosí sa na hodnote komory (+0,28 nad terén), front face klesá
          // k vozovke (+0,15) na okraji cesty. Rohy na teréne zvlášť.
          const cIn = side*R.hw, cOut = side*(R.hw + 0.8);
          const t0x = a0x + nx*cIn, t0z = a0z + nz*cIn;
          const t1x = a1x + nx*cIn, t1z = a1z + nz*cIn;
          const u0x = a0x + nx*cOut, u0z = a0z + nz*cOut;
          const u1x = a1x + nx*cOut, u1z = a1z + nz*cOut;
          const yT0 = getTerrainHeight(t0x, t0z) + 0.28;
          const yT1 = getTerrainHeight(t1x, t1z) + 0.28;
          const yD0 = getTerrainHeight(t0x, t0z) + 0.15;
          const yD1 = getTerrainHeight(t1x, t1z) + 0.15;
          const yU0 = getTerrainHeight(u0x, u0z) + 0.28;
          const yU1 = getTerrainHeight(u1x, u1z) + 0.28;
          const yIS0 = getTerrainHeight(u0x, u0z) + 0.16;
          const yIS1 = getTerrainHeight(u1x, u1z) + 0.16;
          const kq = kbQ*4;
          // 1) horná doska kernáča: P0..P3 = (t0, t1, u1, u0), UV u 0..0.8
          kbPos.push(t0x, yT0, t0z, t1x, yT1, t1z, u1x, yU1, u1z, u0x, yU0, u0z);
          kbUV.push(0, vv0, 0.8, vv1, 0.8, vv1, 0, vv0);
          kbIdx.push(kq, kq+1, kq+3, kq+1, kq+2, kq+3);
          // Žula: horná doska svetlá (obrúsaná), čelná stena k vozovke tmavšia
          // (mokrý kameň + špina od pneumatík), vnútorná stredná.
          const cn0 = 0.88 + (sxNoise(t0x*0.5, t0z*0.5)*0.5 + 0.5)*0.12;
          const cn1 = 0.88 + (sxNoise(t1x*0.5, t1z*0.5)*0.5 + 0.5)*0.12;
          const cf0 = 0.48 + (sxNoise(t0x*0.9 + 3.0, t0z*0.9 - 1.0)*0.5 + 0.5)*0.12;
          const cf1 = 0.48 + (sxNoise(t1x*0.9 + 3.0, t1z*0.9 - 1.0)*0.5 + 0.5)*0.12;
          kbCol.push(cn0,cn0,cn0, cn1,cn1,cn1, cn1,cn1,cn1, cn0,cn0,cn0);
          // 2) čelná stena k vozovke: rohy (t0,t1) vyskočené, spodky +0,15 na teréne
          kbPos.push(t0x, yT0, t0z, t1x, yT1, t1z, t0x, yD0, t0z, t1x, yD1, t1z);
          kbUV.push(0, vv0, 0.15, vv1, 0.15, vv1, 0, vv0);
          kbIdx.push(kq+4, kq+5, kq+7, kq+5, kq+6, kq+7);
          kbCol.push(cf0,cf0,cf0, cf1,cf1,cf1, cf0*0.78,cf0*0.78,cf0*0.78, cf1*0.78,cf1*0.78,cf1*0.78);
          // 3) vnútorná stena k chodníku (uzatvára obrubník)
          kbPos.push(u0x, yU0, u0z, u1x, yU1, u1z, u0x, yIS0, u0z, u1x, yIS1, u1z);
          kbUV.push(0.8, vv0, 0.8, vv1, 0.95, vv0, 0.95, vv1);
          kbIdx.push(kq+8, kq+9, kq+10, kq+9, kq+11, kq+10);
          kbCol.push(0.74,0.74,0.74, 0.74,0.74,0.74, 0.62,0.62,0.62, 0.62,0.62,0.62);
          kbQ += 3;
        }
      }
    }
  }
  // 3) STREDOVÉ ČIARY — po celej dĺžke cesty: čiarka 3 m, medzera 6 m, šírka 0.14 m.
  // Test križovatky proti úsečke inej cesty (pad 0.6): vlastné úsečky (liEx=li)
  // sa nepočítajú — vlastná os nie je prekážkou sama pre seba.
  const dsPos = [], dsCol = [], dsIdx = [];
  let dsQ = 0;
  // Ošúchaná vápenná biela: každá čiarka má inú svetlosť (0,62–0,95), takže
  // značenie po zime nevyzerá ako nastriekaný plast.
  const markTone = function(x, z, base){
    return base + Math.abs(Math.sin(x*0.37 + z*0.73))*0.22;
  };
  for(let li=0;li<S.osm.roads.length && li<S.townRoads.length;li++){
    const R = S.townRoads[li];
    if(R.hw < 2.8) continue;
    for(let i=1;i<R.n;i++){
      const ax = R.pts[i*2-2], az = R.pts[i*2-1], bx = R.pts[i*2], bz = R.pts[i*2+1];
      const ex = bx-ax, ez = bz-az;
      const L = Math.hypot(ex, ez);
      if(L < 1.2) continue;
      const exu = ex/L, ezu = ez/L;
      const pnx = -ezu, pnz = exu;   // kolmica na čiarku
      let s = 0;
      while(s < L){
        const tot = R.cum[i-1] + s;
        const ph = ((tot % 9) + 9) % 9;
        if(ph >= 3){ s += 9 - ph; continue; }   // medzera medzi čiarkami
        const seg = Math.min(3 - ph, L - s);
        const t0 = s/L, t1 = (s+seg)/L;
        const m1x = ax+ex*t0, m1z = az+ez*t0, m2x = ax+ex*t1, m2z = az+ez*t1;
        const mx = (m1x+m2x)/2, mz = (m1z+m2z)/2;
        if(dGridNear(mx, mz, 0.6, li)){ s += seg; continue; }   // križovatka/trasa/kruháč
        if(detailRoundSkip(mx, mz)){ s += seg; continue; }
        const y = getTerrainHeight(mx, mz)+0.16;
        const H = 0.07;
        // vrcholy: A(+n), A(−n), B(+n), B(−n) → tri [0,1,2],[1,3,2] dajú normál +y
        dsPos.push(m1x+pnx*H, y, m1z+pnz*H,  m1x-pnx*H, y, m1z-pnz*H,
                   m2x+pnx*H, y, m2z+pnz*H,  m2x-pnx*H, y, m2z-pnz*H);
        const mt = markTone(mx, mz, 0.62);
        dsCol.push(mt,mt,mt, mt,mt,mt, mt,mt,mt, mt,mt,mt);
        const b4 = dsQ*4;
        dsIdx.push(b4, b4+1, b4+2, b4+1, b4+3, b4+2);
        dsQ++;
        s += seg;
      }
    }
  }
  // 4) OKRAJOVÉ ČIARY — súvislá tenká biela čiara pri okraji vozovky (obidve strany).
  // Jemný detail, ktorý opticky "ukončí" asfalt a sedí na európskych mestských uliciach.
  for(let li=0;li<S.osm.roads.length && li<S.townRoads.length;li++){
    const R = S.townRoads[li];
    if(R.hw < 3.0) continue;
    for(let side=-1;side<=1;side+=2){
      for(let i=1;i<R.n;i++){
        const ax = R.pts[i*2-2], az = R.pts[i*2-1], bx = R.pts[i*2], bz = R.pts[i*2+1];
        const ex = bx-ax, ez = bz-az;
        const L = Math.hypot(ex, ez);
        if(L < 0.8) continue;
        const exu = ex/L, ezu = ez/L;
        const pnx = -ezu, pnz = exu;
        const off = side * (R.hw - 0.22);
        const m1x = ax + pnx*off, m1z = az + pnz*off;
        const m2x = bx + pnx*off, m2z = bz + pnz*off;
        const mx = (m1x+m2x)/2, mz = (m1z+m2z)/2;
        if(dGridNear(mx, mz, 0.35, li)) continue;
        if(detailRoundSkip(mx, mz)) continue;
        const y = getTerrainHeight(mx, mz) + 0.155;
        const H = 0.06;
        dsPos.push(m1x+pnx*H, y, m1z+pnz*H,  m1x-pnx*H, y, m1z-pnz*H,
                   m2x+pnx*H, y, m2z+pnz*H,  m2x-pnx*H, y, m2z-pnz*H);
        const mt = markTone(mx, mz, 0.52);
        dsCol.push(mt,mt,mt, mt,mt,mt, mt,mt,mt, mt,mt,mt);
        const b4 = dsQ*4;
        dsIdx.push(b4, b4+1, b4+2, b4+1, b4+3, b4+2);
        dsQ++;
      }
    }
  }
  // 5) MERGE + mesh: chodník ako dlažba (MAT.sidewalk), čiarky ako biely náter
  if(dsQ){
    const gds = new THREE.BufferGeometry();
    gds.setAttribute("position", new THREE.BufferAttribute(new Float32Array(dsPos), 3));
    gds.setAttribute("color", new THREE.BufferAttribute(new Float32Array(dsCol), 3));
    gds.setIndex(dsIdx);
    S.DYN_GEO.push(gds);
    const mds = new THREE.Mesh(gds, S.MAT.white);
    S.scene.add(mds);
    staticDone(mds, false, true);
  }
  if(swQ){
    const gsl = new THREE.BufferGeometry();
    gsl.setAttribute("position", new THREE.BufferAttribute(new Float32Array(swPos), 3));
    gsl.setAttribute("uv", new THREE.BufferAttribute(new Float32Array(swUV), 2));
    gsl.setAttribute("color", new THREE.BufferAttribute(new Float32Array(swCol), 3));
    gsl.setIndex(swIdx);
    gsl.computeVertexNormals();
    S.DYN_GEO.push(gsl);
    const msl = new THREE.Mesh(gsl, S.MAT.sidewalk);
    S.scene.add(msl);
    staticDone(msl, false, true);
  }
  if(kbQ){
    const gkb = new THREE.BufferGeometry();
    gkb.setAttribute("position", new THREE.BufferAttribute(new Float32Array(kbPos), 3));
    gkb.setAttribute("uv", new THREE.BufferAttribute(new Float32Array(kbUV), 2));
    gkb.setAttribute("color", new THREE.BufferAttribute(new Float32Array(kbCol), 3));
    gkb.setIndex(kbIdx);
    S.DYN_GEO.push(gkb);
    const mkb = new THREE.Mesh(gkb, S.MAT.curbGranite);
    S.scene.add(mkb);
    staticDone(mkb, false, true);
  }
  // ---------- 6) POVRCH ULIC: vpuste, záplaty asfaltu, opotrebenie pruhov ----------
  // Prechádza cestu po krokoch a volá cb(x,z,ux,uz,nx,nz,k). Vlastná kópia
  // walkRoad z props.js (roads nesmie importovať props — props importuje roads).
  const walkSegs = function(R, spacing, cb){
    let rem = spacing*0.5, k = 0;
    for(let i=1;i<R.n;i++){
      const ax = R.pts[i*2-2], az = R.pts[i*2-1], bx = R.pts[i*2], bz = R.pts[i*2+1];
      const ex = bx-ax, ez = bz-az, L = Math.hypot(ex, ez);
      if(L < 0.25) continue;
      const ux = ex/L, uz = ez/L, nx = -uz, nz = ux;
      let s = rem;
      while(s < L){ cb(ax+ex*(s/L), az+ez*(s/L), ux, uz, nx, nz, k++); s += spacing; }
      rem = s - L;
    }
  };

  // 6a) VPUSTE: liatinová mreža v žľabe pri obrubníku, striedavo po stranách.
  const drains = [];
  for(let li=0; li<S.osm.roads.length && li<S.townRoads.length; li++){
    const R = S.townRoads[li];
    if(R.hw < 2.8) continue;
    walkSegs(R, 27, function(x, z, _ux, _uz, nx, nz, k){
      const side = (k % 2) ? 1 : -1;
      const px = x + nx*side*(R.hw - 0.30), pz = z + nz*side*(R.hw - 0.30);
      if(dGridNear(px, pz, 0.35, li)) return;
      if(detailRoundSkip(px, pz)) return;
      // mreža je takmer v rovine vozovky (+0,15) - 6 mm nad ňou, nie 2,5 cm
      const y = getTerrainHeight(px, pz) + 0.156;
      drains.push([px, y, pz, 0.78, 0.012, 0.36, Math.atan2(nx, nz)]);
    });
  }
  if(drains.length) mergedBoxes(drains, S.MAT.grate, S.GEO.box);

  // 6b) ZÁPLATY ASFALTU: nepravidelné tmavšie polygóny po vozovke (živica,
  // výtlk, prekopávka). Jeden mergnutý mesh, 1 draw call, DoubleSide.
  const patchPos = [], patchUV = [], patchIdx = [];
  let patchV = 0;
  const addPatch = function(cx, cz, ux, uz, len, wid, seed){
    const n = 6 + (seed % 3);
    const cy = getTerrainHeight(cx, cz) + 0.162;
    patchPos.push(cx, cy, cz); patchUV.push(cx, cz);
    let hs = seed >>> 0;
    const rrnd = function(){ hs = (Math.imul(hs, 1103515245) + 12345) >>> 0; return hs/4294967296; };
    for(let k=0;k<n;k++){
      const a = k/n*Math.PI*2;
      const rr = 0.66 + rrnd()*0.44;
      const lx = Math.cos(a)*len*0.5*rr, lz = Math.sin(a)*wid*0.5*rr;
      const px = cx + ux*lx - uz*lz, pz = cz + uz*lx + ux*lz;
      patchPos.push(px, getTerrainHeight(px, pz) + 0.162, pz); patchUV.push(px, pz);
    }
    for(let k=0;k<n;k++) patchIdx.push(patchV, patchV + 1 + k, patchV + 1 + ((k + 1) % n));
    patchV += n + 1;
  };
  for(let li=0; li<S.osm.roads.length && li<S.townRoads.length; li++){
    const R = S.townRoads[li];
    if(R.hw < 2.8) continue;
    let hs = (Math.imul(li + 17, 2654435761)) >>> 0;
    const rrnd = function(){ hs = (Math.imul(hs, 1103515245) + 12345) >>> 0; return hs/4294967296; };
    walkSegs(R, 34, function(x, z, ux, uz, nx, nz, k){
      if(rrnd() > 0.42) return;
      const off = (rrnd() - 0.5)*R.hw*1.1;
      const px = x + nx*off, pz = z + nz*off;
      if(dGridNear(px, pz, 0.5, li)) return;
      if(detailRoundSkip(px, pz)) return;
      addPatch(px, pz, ux, uz, 1.8 + rrnd()*2.8, 0.9 + rrnd()*1.6, (hs ^ (k*2654435761)) >>> 0);
    });
  }
  if(patchV){
    const gp = new THREE.BufferGeometry();
    gp.setAttribute("position", new THREE.BufferAttribute(new Float32Array(patchPos), 3));
    gp.setAttribute("uv", new THREE.BufferAttribute(new Float32Array(patchUV), 2));
    gp.setIndex(patchIdx);
    gp.computeVertexNormals();
    S.DYN_GEO.push(gp);
    const mp = new THREE.Mesh(gp, S.MAT.roadPatch);
    S.scene.add(mp);
    staticDone(mp, false, true);
  }

  // 6c) OPOTREBENIE PRUHOV: dva mäkké tmavé pásy na cestu (stred každého pruhu).
  // Len hlavné ulice (hw >= 3,2) a trasa 513 — inak by geometria rástla na
  // každej poľnej cestičke. UV: u naprieč pásom, v = metre/8 (textúra sa opakuje).
  const wearPos = [], wearUV = [], wearIdx = [];
  let wearV = 0;
  for(let li=0; li<S.townRoads.length; li++){
    const R = S.townRoads[li];
    if(R.hw < 3.2 || R.n < 2) continue;
    for(let side=-1; side<=1; side+=2){
      const base = wearV;
      for(let i=0;i<R.n;i++){
        const x = R.pts[i*2], z = R.pts[i*2+1];
        const a = Math.max(0, i-1), b = Math.min(R.n-1, i+1);
        let dx = R.pts[b*2]-R.pts[a*2], dz = R.pts[b*2+1]-R.pts[a*2+1];
        const L = Math.hypot(dx, dz) || 1; dx /= L; dz /= L;
        const nx = -dz, nz = dx;
        const yL = getTerrainHeight(x + nx*R.hw, z + nz*R.hw);
        const yR = getTerrainHeight(x - nx*R.hw, z - nz*R.hw);
        const lane = side*R.hw*0.45;
        const o1 = lane - 0.55, o2 = lane + 0.55;
        const yAt = function(off){
          const t = (off + R.hw)/(2*R.hw);
          return yL + (yR - yL)*Math.max(0, Math.min(1, t));
        };
        wearPos.push(x + nx*o1, yAt(o1) + 0.008, z + nz*o1,
                     x + nx*o2, yAt(o2) + 0.008, z + nz*o2);
        const vv = R.cum[i]/8;
        wearUV.push(0, vv, 1, vv);
        if(i>0){
          const q = base + (i-1)*2;
          wearIdx.push(q, q+1, q+2, q+1, q+3, q+2);
        }
      }
      wearV += R.n*2;
    }
  }
  // trasa 513: dva pruhy po celej dĺžke (najčastejšie jazdený povrch)
  for(let side=-1; side<=1; side+=2){
    const base = wearV;
    for(let i=0;i<=S.ROUTE_N;i++){
      const x = S.routeX[i], z = S.routeZ[i];
      const a = Math.max(0, i-1), b = Math.min(S.ROUTE_N, i+1);
      let dx = S.routeX[b]-S.routeX[a], dz = S.routeZ[b]-S.routeZ[a];
      const L = Math.hypot(dx, dz) || 1; dx /= L; dz /= L;
      const nx = -dz, nz = dx;
      const s = i*S.routeLen/S.ROUTE_N;
      const lane = side*S.ROAD_HW*0.45;
      const o1 = lane - 0.62, o2 = lane + 0.62;
      wearPos.push(x + nx*o1, routeDeckY(x + nx*o1, z + nz*o1, s) + 0.010, z + nz*o1,
                   x + nx*o2, routeDeckY(x + nx*o2, z + nz*o2, s) + 0.010, z + nz*o2);
      wearUV.push(0, s/8, 1, s/8);
      if(i>0){ const q = base + (i-1)*2; wearIdx.push(q, q+1, q+2, q+1, q+3, q+2); }
    }
    wearV += (S.ROUTE_N + 1)*2;
  }
  if(wearV){
    const gw = new THREE.BufferGeometry();
    gw.setAttribute("position", new THREE.BufferAttribute(new Float32Array(wearPos), 3));
    gw.setAttribute("uv", new THREE.BufferAttribute(new Float32Array(wearUV), 2));
    gw.setIndex(wearIdx);
    S.DYN_GEO.push(gw);
    const mw = new THREE.Mesh(gw, S.MAT.laneWear);
    mw.receiveShadow = false; mw.castShadow = false;
    mw.renderOrder = 2;
    S.scene.add(mw);
    staticDone(mw, false, false);
  }

  // 5) MERGE + mesh pre nový clutter (poklopy, stĺpiky)
  if (manholes.length) mergedBoxes(manholes, S.MAT.dark, S.GEO.box);
  if (bollards.length) mergedBoxes(bollards, S.MAT.concrete, S.GEO.cyl);

  console.log("[cesty] chodníky: " + swQ + " pásov, čiary: " + dsQ + " čiarok, kernáče: " + Math.round(kbQ/2));
}
