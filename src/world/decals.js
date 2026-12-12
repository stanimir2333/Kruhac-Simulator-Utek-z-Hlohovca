// src/world/decals.js — tire marks + crosswalks (GTA SA: opotrebovaný asfalt, crosstisky)
//
// Tire marks: inštancované biele krabice (road/tiremark.png) v križniciach, kde
// trasa prechádza cez cesty — miesta, kde sa doprava zastaví a buduje opotrebovanie.
// Crosswalks: inštancované biele štrajky (road/crosswalk.png) v rovnakých miestach —
// na najazdených komunálnych križniciach.
//
// Miestnik: používam len rutnú trasu (S.routeX/Z) — má dáta samotná; koryto (S.osm.water)
// a cesta sa v ňu nezapočítajú (crosstisky po asfaltu aj tam, kde ho vidiť).
import * as THREE from 'three';
import { S } from './shared.js';
import { getTerrainHeight } from './height.js';

// ---------- WAY GRID (mriežka bodov ciest — pre "cesta pri hotelskej ulice") ----------
// Vlastný grid celiest + nespevných ciest; cesta (hlavná trasa) sa NEzapočíta —
// križnice s ňou sú "iné cesty".
const WAY_CS = 10;
function wayGrid(){
  const m = new Map();
  const push = (x, z) => {
    const k = ((Math.floor(x/WAY_CS)+50000)*100000) + (Math.floor(z/WAY_CS)+50000);
    let a = m.get(k);
    if(!a){ a = []; m.set(k, a); }
    a.push(x, z);
  };
  const ways = S.osm.roads.concat(S.osm.dirt || []);
  for(const L of ways){
    const n = (L.length-1)/2;
    if(n < 2) continue;
    for(let i=0;i<n;i++){
      const ax=L[1+i*2], az=L[1+i*2+1], bx=L[1+(i+1)*2], bz=L[1+(i+1)*2+1];
      const seg = Math.hypot(bx-ax, bz-az) || 1;
      const steps = Math.max(1, Math.ceil(seg/4));
      for(let k=0;k<=steps;k++) push(ax+(bx-ax)*k/steps, az+(bz-az)*k/steps);
    }
  }
  return m;
}
function wayNear(map, x, z, r2){
  const gx = Math.floor(x/WAY_CS), gz = Math.floor(z/WAY_CS);
  for(let dy=-1;dy<=1;dy++) for(let dx=-1;dx<=1;dx++){
    const a = map.get(((gx+dx)+50000)*100000 + ((gz+dy)+50000));
    if(!a) continue;
    for(let i=0;i<a.length;i+=2){
      const dx2 = a[i]-x, dz2 = a[i+1]-z;
      if(dx2*dx2+dz2*dz2 < r2) return true;
    }
  }
  return false;
}

// Konvencia buildStrip(): h = atan2(dx, dz) — jednotkový krok cesty = (cos h, sin h).
function hDir(dx, dz){ return Math.atan2(dx, dz); }

// ---------- TIRE MARKS ----------
export function buildTireMarks(){
  const map = wayGrid();
  const busy = [];
  const push = (x, z, h) => {
    for(const p of busy) if((p.x-x)*(p.x-x) + (p.z-z)*(p.z-z) < 16) return; // min. 2 m od seba
    busy.push({ x, z, h });
  };
  // 1) križnice: miesta, kde trasa prechádza cez cesty
  for(let i=4;i<=S.ROUTE_N;i+=4){
    const x = S.routeX[i], z = S.routeZ[i];
    if(!wayNear(map, x, z, 100)) continue;
    const dx = i >= 8 ? S.routeX[i]-S.routeX[i-8] : 1;
    const dz = i >= 8 ? S.routeZ[i]-S.routeZ[i-8] : 1;
    push(x, z, hDir(dx, dz));
  }
  // 2) okolo kruháčov (GTA SA: štuka okolo najazdených kruháčov)
  const rbs = S.osm.roundabouts || [];
  for(const r of rbs){
    const R = r[2] || 8;
    for(let a=0;a<24;a++){
      const t = a/24*2*Math.PI;
      const x = r[0]+Math.cos(t)*(R+2.2), z = r[1]+Math.sin(t)*(R+2.2);
      // h = −t: smer dotyčnice, aby stopa ležala pozdĺž okruhu (h=+t ju pri
      // 45° postaví naprieč — atan2(dx,dz) je iná konvencia než uhol na kružnici)
      push(x, z, -t);
    }
  }
  if(!busy.length) return 0;
  // 3) inštancovaný mesh: PlaneGeometry(3.6 x 1.1), dlhá os po smere cesty.
  //    rotation.y = θ posiela lokálnu +X na (cos θ, −sin θ); aby +X sedela na
  //    smer jazdy (sin h, cos h), musí byť θ = h − 90°. Pôvodné −h stavalo
  //    stopu pri h = 45° naprieč vozovkou.
  const g = new THREE.PlaneGeometry(3.6, 1.1);
  g.rotateX(-Math.PI/2);
  const m = new THREE.InstancedMesh(g, S.MAT.tireMark, busy.length);
  m.castShadow = false; m.receiveShadow = false;
  const Q = new THREE.Quaternion(), E = new THREE.Euler(), P = new THREE.Vector3(), Sc = new THREE.Vector3(), M = new THREE.Matrix4();
  for(let i=0;i<busy.length;i++){
    const b = busy[i];
    E.set(0, b.h - Math.PI/2, 0); Q.setFromEuler(E);
    P.set(b.x, getTerrainHeight(b.x, b.z) + 0.18, b.z);
    Sc.set(1, 1, 1);
    M.compose(P, Q, Sc);
    m.setMatrixAt(i, M);
  }
  m.instanceMatrix.needsUpdate = true;
  S.scene.add(m);
  console.log('tire marks: ' + busy.length);
  return busy.length;
}

// ---------- CROSSWALKS ----------
// Zebry na križeniach trasy s mestskými cestami + na križovatkách mestských
// ulíc a pri vjazdoch do kruháčov (nie súvislý veniec okolo celého kruhu).
// Jeden InstancedMesh pre celý svet = 1 draw call.
function segD2(px, pz, ax, az, bx, bz){
  const ex = bx-ax, ez = bz-az, L2 = ex*ex + ez*ez;
  let t = L2 > 0 ? ((px-ax)*ex + (pz-az)*ez)/L2 : 0;
  if(t < 0) t = 0; else if(t > 1) t = 1;
  const qx = px-(ax+ex*t), qz = pz-(az+ez*t);
  return qx*qx + qz*qz;
}
export function buildCrosswalks(){
  const map = wayGrid();
  const spots = [];
  const push = (x, z, h, w) => {
    for(const p of spots) if((p.x-x)*(p.x-x) + (p.z-z)*(p.z-z) < 64) return; // min. 8 m od seba
    spots.push({ x, z, h, w: w || 1 });
  };
  for(let i=4;i<=S.ROUTE_N;i+=4){
    const x = S.routeX[i], z = S.routeZ[i];
    if(!wayNear(map, x, z, 100)) continue;
    const dx = i >= 8 ? S.routeX[i]-S.routeX[i-8] : 1;
    const dz = i >= 8 ? S.routeZ[i]-S.routeZ[i-8] : 1;
    push(x, z, hDir(dx, dz), 1);
  }
  // ---- križovatky mestských ulíc + vjazdy do kruháčov ----
  // Vlastná mriežka segmentov (16 m bunky) všetkých mestských ciest a okruhov
  // kruháčov; bod patriaci DVOM rôznym cestám je križovatka. Priechod sa kladie
  // 7 m pred ňu (na vozovku, nie do stredu), max. jeden na 24 m jednej cesty.
  const JG = new Map(), JCS = 16;
  const jkey = (cx, cz) => (cx+500)*1000 + (cz+500);
  const jAdd = (ax, az, bx, bz, li, hw) => {
    const x0 = Math.min(ax,bx)-8, x1 = Math.max(ax,bx)+8;
    const z0 = Math.min(az,bz)-8, z1 = Math.max(az,bz)+8;
    for(let cx=Math.floor((x0-S.GB.x0)/JCS); cx<=Math.floor((x1-S.GB.x0)/JCS); cx++)
      for(let cz=Math.floor((z0-S.GB.z0)/JCS); cz<=Math.floor((z1-S.GB.z0)/JCS); cz++){
        const k = jkey(cx,cz);
        let a = JG.get(k);
        if(!a){ a = []; JG.set(k, a); }
        a.push(ax, az, bx, bz, li, hw);
      }
  };
  for(let li=0; li<S.townRoads.length; li++){
    const R = S.townRoads[li];
    for(let i=1;i<R.n;i++) jAdd(R.pts[i*2-2], R.pts[i*2-1], R.pts[i*2], R.pts[i*2+1], li, R.hw);
  }
  const rbs = S.osm.rounds || [];
  for(let r=0;r<rbs.length;r++){
    for(let a=0;a<24;a++){
      const t0 = a/24*6.2832, t1 = (a+1)/24*6.2832;
      jAdd(rbs[r][0]+Math.cos(t0)*rbs[r][2], rbs[r][1]+Math.sin(t0)*rbs[r][2],
           rbs[r][0]+Math.cos(t1)*rbs[r][2], rbs[r][1]+Math.sin(t1)*rbs[r][2], -2, 3);
    }
  }
  const jNear = (x, z, pad, liEx) => {
    const cx = Math.floor((x-S.GB.x0)/JCS), cz = Math.floor((z-S.GB.z0)/JCS);
    for(let ax=-1;ax<=1;ax++) for(let az=-1;az<=1;az++){
      const a = JG.get(jkey(cx+ax, cz+az));
      if(!a) continue;
      for(let s=0;s<a.length;s+=6){
        if(a[s+4] === liEx) continue;
        const rr = a[s+5] + pad;
        if(segD2(x, z, a[s], a[s+1], a[s+2], a[s+3]) < rr*rr) return true;
      }
    }
    return false;
  };
  const MAXCW = 420;
  for(let li=0; li<S.townRoads.length && spots.length < MAXCW; li++){
    const R = S.townRoads[li];
    if(R.hw < 2.6 || R.n < 2) continue;
    let lx = 1e9, lz = 1e9;
    for(let i=1;i<R.n && spots.length < MAXCW;i++){
      const ax = R.pts[i*2-2], az = R.pts[i*2-1], bx = R.pts[i*2], bz = R.pts[i*2+1];
      const ex = bx-ax, ez = bz-az, L = Math.hypot(ex, ez);
      if(L < 1) continue;
      const ux = ex/L, uz = ez/L;
      let s = 0;
      while(s < L && spots.length < MAXCW){
        const x = ax+ux*s, z = az+uz*s;
        if(s > 7 && jNear(x, z, 1.5, li)){
          const px = x-ux*7, pz = z-uz*7;
          const ddx = px-lx, ddz = pz-lz;
          if(ddx*ddx + ddz*ddz > 24*24){
            push(px, pz, Math.atan2(ux, uz), Math.min(1, (R.hw*2 + 0.8)/7.2));
            lx = px; lz = pz;
          }
          s += 12;   // skoč cez križovatku
        } else s += 3;
      }
    }
  }
  if(!spots.length) return 0;
  // PlaneGeometry(7.2 x 4): 7,2 m po šírke vozovky (pásy sa v UV opakujú po
  // šírke), 4 m v smere jazdy — tak je priechod hlboký ako v skutočnosti.
  // rotation.y = h: lokálna +X je (cos h, −sin h) = priečne na smer cesty,
  // takže pásy ležia pozdĺž vozovky a opakujú sa po jej šírke.
  const g = new THREE.PlaneGeometry(7.2, 4.0);
  g.rotateX(-Math.PI/2);
  const m = new THREE.InstancedMesh(g, S.MAT.crosswalk, spots.length);
  m.castShadow = false; m.receiveShadow = false;
  const Q = new THREE.Quaternion(), E = new THREE.Euler(), P = new THREE.Vector3(), Sc = new THREE.Vector3(), M = new THREE.Matrix4();
  for(let i=0;i<spots.length;i++){
    const b = spots[i];
    E.set(0, b.h, 0); Q.setFromEuler(E);
    P.set(b.x, getTerrainHeight(b.x, b.z) + 0.17, b.z);
    // užšie ulice: priechod sa zmrští po šírke vozovky (pásy ostanú pásmi)
    Sc.set(b.w, 1, 1);
    M.compose(P, Q, Sc);
    m.setMatrixAt(i, M);
  }
  m.instanceMatrix.needsUpdate = true;
  S.scene.add(m);
  console.log('crosstisky: ' + spots.length);
  return spots.length;
}

// ---------- DYNAMICKÉ STOPY (drift / ručná brzda) ----------
// Kruhový buffer inštancovaných segmentov pod zadnými kolesami. Drift necháva
// na asfalte čierne pruhy, ktoré sa po čase prepíšu novými (GTA SA správanie).
// Jeden InstancedMesh = 1 draw call; materiál je zdieľaný so statickými
// stopami (S.MAT.tireMark), takže žiadna ďalšia textúra ani shader.
const SKID_MAX = 600;
let skidIM = null, skidHead = 0;
const skidPrev = [null, null];
const _skQ = new THREE.Quaternion(), _skE = new THREE.Euler();
const _skP = new THREE.Vector3(), _skS = new THREE.Vector3(), _skM = new THREE.Matrix4();

export function initDynamicSkids(){
  if (skidIM) return;
  const g = new THREE.PlaneGeometry(1, 1);
  g.rotateX(-Math.PI / 2);           // leží na vozovke; lokálna +Z = smer jazdy
  skidIM = new THREE.InstancedMesh(g, S.MAT.tireMark, SKID_MAX);
  skidIM.castShadow = false;
  skidIM.receiveShadow = false;
  skidIM.frustumCulled = false;      // stopy sú roztrúsené po celej mape
  skidIM.renderOrder = 1;
  const zero = new THREE.Matrix4().makeScale(0, 0, 0);
  for (let i = 0; i < SKID_MAX; i++) skidIM.setMatrixAt(i, zero);
  skidIM.instanceMatrix.setUsage(THREE.DynamicDrawUsage);
  skidIM.instanceMatrix.needsUpdate = true;
  S.scene.add(skidIM);
  S.DYN_IM.push(skidIM);
}

// Volá main každý snímok. active = drift/ručná brzda/hard brake.
// Stopy sa emitujú po ~18 cm pohybu, aby hustota nezávisela od FPS.
export function updateSkidMarks(car, active){
  if (!skidIM) return;
  if (!active) { skidPrev[0] = null; skidPrev[1] = null; return; }
  const fx = Math.sin(car.h), fz = Math.cos(car.h);
  const y = car.y + 0.022;
  for (let w = 0; w < 2; w++) {
    const side = w === 0 ? -1 : 1;
    const wx = car.x + side * 0.78 * fz - 1.28 * fx;
    const wz = car.z - side * 0.78 * fx - 1.28 * fz;
    const p = skidPrev[w];
    if (!p) { skidPrev[w] = { x: wx, z: wz }; continue; }
    const dx = wx - p.x, dz = wz - p.z;
    const d = Math.sqrt(dx * dx + dz * dz);
    if (d < 0.18) continue;
    if (d > 3.0) { skidPrev[w] = { x: wx, z: wz }; continue; } // teleport/reset
    // stred segmentu, dĺžka = prejdená vzdialenosť + malý presah
    _skE.set(0, Math.atan2(dx, dz), 0);
    _skQ.setFromEuler(_skE);
    _skP.set((p.x + wx) * 0.5, y, (p.z + wz) * 0.5);
    _skS.set(0.26, 1, Math.min(1.4, d + 0.10));
    _skM.compose(_skP, _skQ, _skS);
    skidIM.setMatrixAt(skidHead, _skM);
    skidHead = (skidHead + 1) % SKID_MAX;
    skidIM.instanceMatrix.needsUpdate = true;
    p.x = wx; p.z = wz;
  }
}
