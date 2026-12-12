// src/world/water.js — Váh: koryto + hladina + PBR vodný materiál (verbatim port).
import * as THREE from 'three';
import { S } from './shared.js';
import { resampleLine, riverWaterY, waterDist2 } from './height.js';

const BLOOM_LAYER = 5;   // selektívny bloom: žiarivky + okná + voda

const WAT = {
  mat:null, meshes:[], time:0, level:2, ready:false, live:false,
  nrmTex:null, reflRT:null, reflCam:null, texMat:new THREE.Matrix4(),
  every:2, tick:0, lastX:0, lastZ:0, planeY:0, dist:1e9,
  bb:{ x0:0, z0:0, x1:0, z1:0 },
  // predalokovaný scratch (v slučke sa nič nealokuje)
  _tgt:new THREE.Vector3()
};

const WAT_VS = [
"uniform mat4 uTexMat;",
"uniform float uTime;",
"attribute float aEdge;",
"varying vec3 vWPos;",
"varying vec4 vRefl;",
"varying float vEdge;",
"varying float vDist;",
// 3 nesúladné vlny: dve hlavné + jedna krížová (vlnenie s prúdnicou)
"float waveH(vec2 p, float t){",
"  return sin(p.x*0.42 + t*1.30)*0.55 + sin(p.y*0.31 - t*1.05)*0.40 + sin((p.x+p.y)*0.17 + t*0.63)*0.85;",
"}",
"void main(){",
"  vec3 pos = position;",
"  vec3 wp = (modelMatrix*vec4(pos, 1.0)).xyz;",
"  pos.y += waveH(wp.xz, uTime)*0.11*aEdge*aEdge;",   // brehy tuhé (aEdge=0)
"  wp.y = pos.y;",
"  vWPos = wp;",
"  vEdge = aEdge;",
"  vRefl = uTexMat*vec4(wp, 1.0);",
"  vec4 mv = modelViewMatrix*vec4(pos, 1.0);",
"  vDist = -mv.z;",
"  gl_Position = projectionMatrix*mv;",
"}"
].join("\n");

const WAT_FS = [
"uniform sampler2D tNormal;",
"uniform sampler2D tRefl;",
"uniform vec3 uCamPos, uSunDir, uSunCol, uSkyZen, uSkyHor, uFogCol, uDeep, uShallow;",
"uniform float uTime, uFogDensity, uReflMix, uSpec;",
"varying vec3 vWPos;",
"varying vec4 vRefl;",
"varying float vEdge;",
"varying float vDist;",
// rovnaká kupola ako buildSky(): analýza náhrada odrazu, keď je plánový
// odraz ďaleko/vypnutý (nulová cena, žiadne ďalšie vzorkovanie textúr)
"vec3 skyCol(vec3 d){",
"  float h = clamp(d.y, 0.0, 1.0);",
"  vec3 c = mix(uSkyHor, uSkyZen, pow(h, 0.55));",
"  if(d.y < 0.0) c = mix(uSkyHor, uSkyHor*0.9, clamp(-d.y*4.0, 0.0, 1.0));",
"  float s = max(dot(d, uSunDir), 0.0);",
"  c += uSunCol*(pow(s, 1200.0)*1.6 + pow(s, 24.0)*0.30 + pow(s, 6.0)*0.10);",
"  return c;",
"}",
"void main(){",
"  vec2 p1 = vWPos.xz*0.042 + vec2(uTime*0.020, uTime*0.013);",   // veľké vlnky
"  vec2 p2 = vWPos.xz*0.115 - vec2(uTime*0.031, uTime*0.020);",   // drobné vlnky
"  vec3 n1 = texture2D(tNormal, p1).xyz*2.0 - 1.0;",
"  vec3 n2 = texture2D(tNormal, p2).xyz*2.0 - 1.0;",
"  vec2 p3 = vWPos.xz*0.42  + vec2(uTime*0.050, uTime*0.040);",   // mikro-ľale (blízky pohľad)
"  vec3 n3 = texture2D(tNormal, p3).xyz*2.0 - 1.0;",
"  float detailFade = 1.0 - 0.85*smoothstep(5.0, 25.0, vDist);",
"  vec3 n = normalize(vec3(",
"    (n1.x+n2.x)*0.55 + n3.x*0.30*detailFade,",
"    2.2,",
"    (n1.y+n2.y)*0.55 + n3.y*0.30*detailFade",
"  ));",
"  vec3 V = normalize(uCamPos - vWPos);",
"  if(dot(n, V) < 0.0) n = -n;",                       // hladina sa neotočí pod hľadisko
"  float fres = 0.025 + 0.975*pow(1.0 - clamp(dot(n, V), 0.0, 1.0), 5.0);",
// vzdialenosť tlmií vlnenie: voľný priestor má len pár pixelov na vlnku a
// UV deformácie by tam plavali (plávanie textúry = štipľavý šum)
"  float dfade = 1.0 - 0.85*smoothstep(70.0, 300.0, vDist);",
"  vec3 refl = skyCol(reflect(-V, n));",
"  vec2 suv = vRefl.xy/max(vRefl.w, 1e-4);",
"  suv += n.xz*(0.030 + 0.055*(1.0 - vEdge))*dfade;",     // zrazenina odrazu vlnkami
"  vec3 pr = texture2D(tRefl, clamp(suv, vec2(0.004), vec2(0.996))).rgb;",
"  refl = mix(refl, pr, uReflMix);",
"  vec3 body = mix(uShallow, uDeep, smoothstep(0.02, 0.50, vEdge));",
"  body *= 0.30 + 0.70*max(dot(n, uSunDir), 0.0);",
"  body += uSkyHor*0.10;",
"  vec3 col = mix(body, refl, fres);",
"  vec3 Hv = normalize(V + uSunDir);",
"  float nh = max(dot(n, Hv), 0.0);",
// HDR lesk -> bloom zachytí slnko na hladine; dfade krotí ďaleké iskrzenie
"  col += uSunCol*uSpec*dfade*(pow(nh, 420.0)*8.5 + pow(nh, 34.0)*0.55);",
// PENA PRI BREHOCH: dva nezávislé pruhy (širší + úzky) a pomaly sa meniaca
// intenzita, aby breh nebol rovnomerná biela linka. Na diaľku ju dfade stlmí.
"  float foamA = smoothstep(0.20, 0.0, vEdge);",
"  float foamB = 0.55 + 0.45*sin(vWPos.x*0.55 + vWPos.z*0.42 + uTime*2.1",
"    + 1.9*sin(vWPos.x*0.11 - uTime*0.6));",
"  float foam = foamA*foamB;",
"  col = mix(col, uSkyHor*1.12, clamp(foam, 0.0, 1.0)*0.30*dfade);",
"  float fg = 1.0 - exp(-uFogDensity*uFogDensity*vDist*vDist);",
"  col = mix(col, uFogCol, clamp(fg, 0.0, 1.0));",
"  gl_FragColor = vec4(col, 1.0);",
"  #include <tonemapping_fragment>",
"  #include <colorspace_fragment>",
"}"
].join("\n");

// Procedurálna TILEABLE normalová dlaždice: 26 celočíselných vlnových vektorov
// (celočíselné k + presné TAU = bezšvový tiling), výška -> centrálna derivácia
// -> RGB. Žiadne externé assety (projekt je monolit bez načítania súborov).
const TAU = Math.PI*2;

export function buildRiver(){
  // Váh (široké línie) = hlboké koryto s vlnitou hladinou; potoky = plytké
  // úzke korytá. Geometria je teraz PODELNÁ aj PRIEČNE DELENÁ mriežka
  // (mergedStrips dával 2 vrcholy na bod -> žiadny priestor na vlny), každý
  // vrchol má aEdge = 0 na brehu / 1 v osi (hrany vlnenia + penový lem).
  // Materiál sa musí spraviť TU, pred geometriou - buildRiver beží pred initWater.
  WAT.nrmTex = buildWaterNormals(256);
  WAT.mat = makeWaterMaterial();
  WAT.mat.uniforms.tNormal.value = WAT.nrmTex;
  const vah = [], str = [];
  const wl = S.osm.water;
  for(let i=0;i<wl.length;i++){ if(wl[i][0] >= 10) vah.push(wl[i]); else str.push(wl[i]); }
  WAT.bb.x0 = WAT.bb.z0 = 1e18; WAT.bb.x1 = WAT.bb.z1 = -1e18;
  if(vah.length) buildRiverSurface(vah, 8, 8);   // Váh: 120 m široká, 8 priečnych stĺpcov
  if(str.length) buildRiverSurface(str, 12, 3);  // potoky: 8 m, 3 stĺpce (detaily zadarmo)
}

// ZMEROVANÁ vlnitá hladina z viacerých línií (jeden draw call, LEN v init).
// ways = [[halfW, x,z,x,z,...], ...]; step = dĺžka pozdĺžnej bunky (m);
// lat = počet priečnych delení (stĺpcov - 1) cez celú šírku.
// Úroveň Y = riverWaterY() teda presne ten istý koridor koryta, ktorý terén
// vyrezal do RBF/OSM výšek - rieka tečie z kopca a hladina nikdy neunikne.
export function buildRiverSurface(ways, step, lat){
  const rows = [];
  let nv = 0, ni = 0;
  for(let w=0; w<ways.length; w++){
    const src = ways[w];
    if(((src.length-1) & 1) !== 0) continue;   // lichý počet súradníc = chybný vstup
    const r = resampleLine(src.slice(1), step);
    const n = r.length/2;
    if(n < 2) continue;
    rows.push({ hw:src[0], r:r, n:n });
    nv += n*(lat+1);
    ni += (n-1)*lat*6;
    for(let k=0;k<n;k++){
      const x = r[k*2], z = r[k*2+1], hw = src[0];
      if(x-hw < WAT.bb.x0) WAT.bb.x0 = x-hw; if(x+hw > WAT.bb.x1) WAT.bb.x1 = x+hw;
      if(z-hw < WAT.bb.z0) WAT.bb.z0 = z-hw; if(z+hw > WAT.bb.z1) WAT.bb.z1 = z+hw;
    }
  }
  if(!nv) return null;
  const pos = new Float32Array(nv*3);
  const nor = new Float32Array(nv*3);   // hladina je rovina: (0,1,0) — RT prepass to číta
  const edge = new Float32Array(nv);
  const idx = new Uint32Array(ni);
  // Rozsahy indexov po úsekoch [start, end): hladina sa delí na ~WATER_CHUNK
  // metrové kusy, aby frustum culling (aj odrazový priechod) vedel rieku
  // ignorovať, keď nie je v zábere. Atribúty sú ZDIEĽANÉ, delí sa len index.
  const WATER_CHUNK = 400;
  const spans = [];
  let v = 0, ii = 0, ymin = 1e18, ymax = -1e18;
  for(let w=0; w<rows.length; w++){
    const R = rows[w], hw = R.hw, n = R.n, r = R.r;
    const base = v;
    for(let i=0;i<n;i++){
      const x = r[i*2], z = r[i*2+1];
      const a = (i > 0) ? i-1 : 0, b = (i < n-1) ? i+1 : n-1;
      let dx = r[b*2]-r[a*2], dz = r[b*2+1]-r[a*2+1];
      const L = Math.sqrt(dx*dx+dz*dz) || 1; dx /= L; dz /= L;
      const nx = -dz, nz = dx;                       // priečna jednotka v rovine (x,z)
      for(let j=0;j<=lat;j++){
        const u = j/lat;
        const off = (u-0.5)*2*hw;
        const px = x + nx*off, pz = z + nz*off;
        const py = riverWaterY(px, pz);
        if(py < ymin) ymin = py; if(py > ymax) ymax = py;
        const o3 = v*3;
        pos[o3] = px; pos[o3+1] = py; pos[o3+2] = pz;
        nor[o3+1] = 1;                              // (0,1,0)
        edge[v] = Math.sin(u*Math.PI);               // 0 na brehoch, 1 v osi rieky
        v++;
      }
    }
    for(let i=0;i<n-1;i++){
      const k = base + i*(lat+1);
      for(let j=0;j<lat;j++){
        // poradie CCQS zhora: normála smeruje nahor (hladina neodráža spodok)
        idx[ii++] = k+j;     idx[ii++] = k+j+1;   idx[ii++] = k+j+lat+1;
        idx[ii++] = k+j+1;   idx[ii++] = k+j+lat+2; idx[ii++] = k+j+lat+1;
      }
    }
    // Riadok zaberá lat*6 indexov, takže hranice úsekov sú presné násobky.
    const firstIdx = ii - (n-1)*lat*6;
    const rowsPerChunk = Math.max(1, Math.round(WATER_CHUNK / step));
    for(let i0=0;i0<n-1;i0+=rowsPerChunk){
      const i1 = Math.min(n-1, i0+rowsPerChunk);
      spans.push([firstIdx + i0*lat*6, firstIdx + i1*lat*6]);
    }
  }
  const posAttr = new THREE.BufferAttribute(pos, 3);
  const norAttr = new THREE.BufferAttribute(nor, 3);
  const edgeAttr = new THREE.BufferAttribute(edge, 1);
  let made = 0;
  for(let sp=0; sp<spans.length; sp++){
    const s = spans[sp][0], e = spans[sp][1];
    if(e <= s) continue;
    const g = new THREE.BufferGeometry();
    // Atribúty sú zdieľané (jeden upload do GPU), vlastný je len index.
    g.setAttribute("position", posAttr);
    g.setAttribute("normal", norAttr);
    g.setAttribute("aEdge", edgeAttr);
    g.setIndex(new THREE.BufferAttribute(idx.subarray(s, e), 1));
    // Atribúty sú zdieľané (celá rieka), takže computeBoundingSphere() by dal
    // každému úseku guľu celej rieky a frustum culling by bol bezúčinný. Počítame
    // guľu len z indexov tohto úseku, aby sa úseky cull-li samostatne.
    {
      let minX = Infinity, minY = Infinity, minZ = Infinity, maxX = -Infinity, maxY = -Infinity, maxZ = -Infinity;
      for (let i = s; i < e; i++) {
        const p = idx[i] * 3;
        const x = pos[p], y = pos[p + 1], z = pos[p + 2];
        if (x < minX) minX = x; if (y < minY) minY = y; if (z < minZ) minZ = z;
        if (x > maxX) maxX = x; if (y > maxY) maxY = y; if (z > maxZ) maxZ = z;
      }
      const cx = (minX + maxX) * 0.5, cy = (minY + maxY) * 0.5, cz = (minZ + maxZ) * 0.5;
      const r = Math.hypot(maxX - minX, maxY - minY, maxZ - minZ) * 0.5;
      g.boundingSphere = new THREE.Sphere(new THREE.Vector3(cx, cy, cz), Math.max(1, r));
    }
    S.DYN_GEO.push(g);
    const m = new THREE.Mesh(g, WAT.mat);
    m.frustumCulled = true;
    m.matrixAutoUpdate = false;
    m.updateMatrix();
    S.scene.add(m);
    WAT.meshes.push(m);
    m.layers.enable(BLOOM_LAYER);   // slnečný lesk na vode má svietiť
    made++;
  }
  console.log("[VODA] hladina " + (ymin+S.ELE_DATUM).toFixed(1) + ".." + (ymax+S.ELE_DATUM).toFixed(1)
    + " m n.m. · " + nv + " vrcholov · " + (ni/3) + " trojuholníkov · " + made + " úsekov");
  return made ? WAT.meshes[WAT.meshes.length - 1] : null;
}

export function buildWaterNormals(size){
  const h = new Float32Array(size*size);
  const wv = [];
  let sd = 20260901;
  const rnd = function(){ sd = (sd*1103515245 + 12345) & 0x7fffffff; return sd/0x7fffffff; };
  for(let i=0;i<26;i++){
    let kx = Math.round((rnd()*2-1)*6), ky = Math.round((rnd()*2-1)*6);
    if(kx === 0 && ky === 0) ky = 1;
    wv.push(kx, ky, (0.5+rnd())/Math.pow(Math.abs(kx)+Math.abs(ky), 1.4), rnd()*TAU);
  }
  for(let y=0;y<size;y++){
    const v = y/size;
    for(let x=0;x<size;x++){
      const u = x/size;
      let s = 0;
      for(let i=0;i<wv.length;i+=4){
        s += wv[i+2]*Math.sin(TAU*(wv[i]*u + wv[i+1]*v) + wv[i+3]);
      }
      h[y*size+x] = s;
    }
  }
  const c = document.createElement("canvas");
  c.width = size; c.height = size;
  const g = c.getContext("2d");
  if(!g){ if(typeof console!=="undefined") console.warn("[VODA] buildWaterNormals: getContext null"); return null; }
  const img = g.createImageData(size, size);
  const d = img.data;
  const sGrad = 3.2;   // zisk gradientu (sklon ~15-25°, ne prepäté vlnky)
  for(let y=0;y<size;y++){
    const yp = ((y+1)%size)*size, ym = ((y-1+size)%size)*size, y0 = y*size;
    for(let x=0;x<size;x++){
      const xp = (x+1)%size, xm = (x-1+size)%size;
      const dx = (h[y0+xp]-h[y0+xm])*0.5*sGrad;
      const dz = (h[yp+x]-h[ym+x])*0.5*sGrad;
      const nx = -dx, ny = 1.0, nz = -dz;
      const L = Math.sqrt(nx*nx+ny*ny+nz*nz);
      const o = (y0+x)*4;
      d[o]   = ((nx/L)*0.5+0.5)*255;
      d[o+1] = ((nz/L)*0.5+0.5)*255;
      d[o+2] = ((ny/L)*0.5+0.5)*255;
      d[o+3] = 255;
    }
  }
  if (g) g.putImageData(img, 0, 0);
  const t = new THREE.CanvasTexture(c);
  t.wrapS = t.wrapT = THREE.RepeatWrapping;
  t.anisotropy = Math.min(8, S.TEX_ANISO);
  return t;
}

export function makeWaterMaterial(){
  const m = new THREE.ShaderMaterial({
    uniforms:{
      tNormal:{ value:null },
      tRefl:{ value:null },
      uTexMat:{ value:new THREE.Matrix4() },
      uTime:{ value:0 },
      uCamPos:{ value:new THREE.Vector3() },
      uSunDir:{ value:new THREE.Vector3(S.SUN_OFF.x, S.SUN_OFF.y, S.SUN_OFF.z).normalize() },
      uSunCol:{ value:new THREE.Color(S.SKY_SUN) },
      uSkyZen:{ value:new THREE.Color(S.SKY_ZENITH) },
      uSkyHor:{ value:new THREE.Color(S.SKY_HORIZON) },
      uFogCol:{ value:new THREE.Color(S.SKY_FOG) },
      uDeep:{ value:new THREE.Color(0x0d2733) },
      uShallow:{ value:new THREE.Color(0x2c6159) },
      uFogDensity:{ value:0.0008 },
      uReflMix:{ value:0 },
      uSpec:{ value:1 }
    },
    vertexShader:WAT_VS, fragmentShader:WAT_FS,
    side:THREE.FrontSide, transparent:false, depthWrite:true, depthTest:true, fog:false
  });
  // hodnoty pre RT prepass (rtMatFor): voda nesmie byť zrkadlová pre SSR
  m.roughness = 0.95;
  m.metalness = 0.0;
  return m;
}

// Hladina v najbližšom bode osi rieky = rovina odrazu. Rieka má sklon, takže
// rovina od oblohy k brehu by nesedela; 300 m úseok rieky sa zdvihne len o ~0,3 m.
export function nearestWaterY(x, z){
  if(!S.WPT.x) return riverWaterY(x, z);
  let best = 1e18, bi = -1;
  const ccx = Math.floor((x-S.GB.x0)/S.WGRID.cs), ccz = Math.floor((z-S.GB.z0)/S.WGRID.cs);
  for(let ax=-2;ax<=2;ax++){
    for(let az=-2;az<=2;az++){
      const cx = ccx+ax, cz = ccz+az;
      if(cx < 0 || cz < 0 || cx >= S.WGRID.nx || cz >= S.WGRID.nz) continue;
      let id = S.WGRID.head[cz*S.WGRID.nx+cx];
      while(id >= 0){
        const dx = S.WPT.x[id]-x, dz = S.WPT.z[id]-z, d = dx*dx+dz*dz;
        if(d < best){ best = d; bi = id; }
        id = S.WGRID.next[id];
      }
    }
  }
  if(bi < 0) return riverWaterY(x, z);
  return riverWaterY(S.WPT.x[bi], S.WPT.z[bi]);
}

// Taktika brehov Váhu (Heat-únik): off-road pás pozdĺž rieky spomaľuje
// policajné SUV viac než hráčovo auto. Volá ho src/ai/police.js (mŕtvy modul,
// podľa AGENTS.md zámerne zachovaný) — preto ostáva.
export function riverbankSlowdown(x, z) {
  const d2 = waterDist2(x, z);
  if (d2 < 120 * 120) return 0.62; // v koryte / tesne pri brehu
  if (d2 < 260 * 260) return 0.8;  // rozbahnený pás
  return 1.0;
}

// STAGE-2 addition (nie verbatim): prepínač kvality vody pre nastavenia.
// 0 = lacný standard materiál, 1 = shader + normály 128, 2 = shader + normály 256.
let _cheapWaterMat = null;
export function setWaterQuality(q) {
  if (!WAT.mat || !WAT.meshes.length) return;
  WAT.level = q <= 0 ? 0 : q === 1 ? 1 : 2; // gating odrazu v updateWater
  if (q <= 0) {
    if (!_cheapWaterMat) {
      _cheapWaterMat = new THREE.MeshStandardMaterial({ color: 0x2a4a5a, roughness: 0.35, metalness: 0.4 });
    }
    for (const m of WAT.meshes) m.material = _cheapWaterMat;
    return;
  }
  const size = q === 1 ? 128 : 256;
  const cur = WAT.nrmTex?.image?.width || 0;
  if (cur !== size) {
    try { WAT.nrmTex?.dispose?.(); } catch { /* už uvoľnená */ }
    WAT.nrmTex = buildWaterNormals(size);
    WAT.mat.uniforms.tNormal.value = WAT.nrmTex;
  }
  for (const m of WAT.meshes) m.material = WAT.mat;
}

// --- Plánový odraz hladiny (adaptovaný port z monolitu 7332–7450) ---
// camera/renderer/scene/skyDome sa nečítajú z globálov ale injektujú cez initWater.
const REFL_LAYER = 6;    // obloha + terén + budovy + most (pre odraz vody)
const WAT_REACH_BY_LEVEL = [0, 170, 260];  // m: kedy sa ešte kreslí plánový odraz
let _wctx = { renderer: null, scene: null, camera: null, skyDome: null, viewDist: 220 };

function waterInitReflection() {
  const { scene, camera } = _wctx;
  const hi = (WAT.level >= 2) && !S.LOW_END;
  const rw = hi ? 512 : (S.LOW_END ? 128 : 256), rh = Math.round(rw * 0.5625);
  WAT.every = hi ? 2 : (S.LOW_END ? 4 : 3);
  WAT.reflRT = new THREE.WebGLRenderTarget(rw, rh, {
    type: THREE.HalfFloatType, minFilter: THREE.LinearFilter, magFilter: THREE.LinearFilter,
    depthBuffer: true, generateMipmaps: false,
  });
  WAT.reflRT.texture.wrapS = WAT.reflRT.texture.wrapT = THREE.ClampToEdgeWrapping;
  WAT.mat.uniforms.tRefl.value = WAT.reflRT.texture;
  WAT.reflCam = new THREE.PerspectiveCamera(68, camera.aspect, 0.5, 900);
  // svetlá MUSIA vidieť aj odrazovú vrstvu, inak by bol odraz čierny.
  // Odraz sa kreslí z pohľadu zrkadla: všetky vodorovné povrchy, ktoré
  // ležia nad hladinou, sa v nej zrkadlia — vrátane asfaltu, aby sa most
  // a nábrežie zrkadlili ako celok.
  const REFL_MATS = new Set([S.MAT.ground, S.MAT.houseWall, S.MAT.panelWall, S.MAT.histWall,
    S.MAT.indWall, S.MAT.pitchedRoof, S.MAT.flatRoof, S.MAT.bridge, S.MAT.rail, S.MAT.sidewalk,
    S.MAT.asphalt, S.MAT.routeAsphalt, S.MAT.lampOn, S.MAT.head]);
  scene.traverse(function (o) {
    if (o.isLight) { o.layers.enable(REFL_LAYER); return; }
    if (!(o.isMesh || o.isInstancedMesh)) return;
    if (o === _wctx.skyDome || REFL_MATS.has(o.material)) o.layers.enable(REFL_LAYER);
  });
  waterResize();
}

export function waterResize() {
  if (!WAT.reflCam) return;
  WAT.reflCam.aspect = _wctx.camera.aspect;
  WAT.reflCam.far = Math.min(900, Math.max(320, _wctx.viewDist * 2));
  WAT.reflCam.updateProjectionMatrix();
}

function renderWaterReflection() {
  const { renderer, scene, camera, skyDome } = _wctx;
  const rc = WAT.reflCam;
  const h = WAT.planeY;
  const cx = camera.position.x, cy = camera.position.y, cz = camera.position.z;
  if (rc.fov !== camera.fov) { rc.fov = camera.fov; rc.updateProjectionMatrix(); }
  rc.position.set(cx, 2 * h - cy, cz);
  S._v1.set(0, 0, -1).applyQuaternion(camera.quaternion);
  WAT._tgt.set(cx + S._v1.x, 2 * h - cy - S._v1.y, cz + S._v1.z);
  rc.up.set(0, 1, 0).applyQuaternion(camera.quaternion);
  rc.up.y = -rc.up.y;
  rc.lookAt(WAT._tgt);
  rc.updateMatrixWorld(true);
  WAT.texMat.set(0.5, 0, 0, 0.5, 0, 0.5, 0, 0.5, 0, 0, 0.5, 0.5, 0, 0, 0, 1);
  WAT.texMat.multiply(rc.projectionMatrix);
  WAT.texMat.multiply(rc.matrixWorldInverse);
  WAT.mat.uniforms.uTexMat.value.copy(WAT.texMat);
  // Odraz sa kreslí LEN vrstvou REFL_LAYER (inak feedback-loop + ťah celej scény).
  const mask = rc.layers.mask;
  rc.layers.set(REFL_LAYER);
  if (skyDome) skyDome.position.copy(rc.position);
  const prev = renderer.getRenderTarget();
  try {
    renderer.setRenderTarget(WAT.reflRT);
    renderer.render(scene, rc);
  } finally {
    renderer.setRenderTarget(prev);
    if (skyDome) skyDome.position.copy(camera.position);
    rc.layers.mask = mask;
  }
}

// TICK VODY: čas vĺn, uReflMix fade, throttlovaný odraz. Volá main loop PRED render.
const _reflFrustum = new THREE.Frustum();
const _reflPV = new THREE.Matrix4();
const _reflSphere = new THREE.Sphere();
let reflVisAt = -1e9, waterInView = true;

// Je aspoň jeden úsek hladiny v zábere kamery? Odraz stojí celý druhý priechod
// scény, takže v centre mesta (Váh 300+ m mimo záberu) je to čistá strata.
function waterVisibleFrom(camera) {
  if (!camera) return true;
  _reflPV.multiplyMatrices(camera.projectionMatrix, camera.matrixWorldInverse);
  _reflFrustum.setFromProjectionMatrix(_reflPV);
  for (let i = 0; i < WAT.meshes.length; i++) {
    const m = WAT.meshes[i];
    const g = m.geometry;
    if (!g.boundingSphere) g.computeBoundingSphere();
    if (!g.boundingSphere) continue;
    _reflSphere.copy(g.boundingSphere).applyMatrix4(m.matrixWorld);
    _reflSphere.radius += 24; // vlny + breh okolo geometrie
    if (_reflFrustum.intersectsSphere(_reflSphere)) return true;
  }
  return false;
}

export function updateWater(dt, viewDist) {
  if (!WAT.mat || !WAT.mat.uniforms) return;
  if (typeof viewDist === 'number') _wctx.viewDist = viewDist;
  const camera = _wctx.camera;
  const u = WAT.mat.uniforms;
  WAT.time += dt;
  u.uTime.value = WAT.time;
  if (camera) u.uCamPos.value.copy(camera.position);
  if (_wctx.scene?.fog) u.uFogDensity.value = _wctx.scene.fog.density;
  const bb = WAT.bb;
  const dx = Math.max(bb.x0 - camera.position.x, 0, camera.position.x - bb.x1);
  const dz = Math.max(bb.z0 - camera.position.z, 0, camera.position.z - bb.z1);
  WAT.dist = Math.sqrt(dx * dx + dz * dz);
  WAT.live = (WAT.dist < WAT_REACH_BY_LEVEL[WAT.level]);
  const want = (WAT.live && WAT.level > 0) ? 1 : 0;
  const mix = u.uReflMix.value;
  u.uReflMix.value = mix + (want - mix) * Math.min(1, dt * 2.5);
  if (!WAT.live || WAT.level < 1 || !WAT.reflRT) return;
  // Viditeľnosť hladiny preverujeme 4x za sekundu (frustum test je lacný, ale
  // nie zadarmo); keď sa rieka vráti do záberu, odraz sa vykreslí HNEĎ.
  if (WAT.time - reflVisAt > 0.25) {
    reflVisAt = WAT.time;
    waterInView = waterVisibleFrom(camera);
  }
  if (!waterInView) { WAT.tick = WAT.every; return; }
  WAT.tick++;
  const mx = camera.position.x - WAT.lastX, mz = camera.position.z - WAT.lastZ;
  if (WAT.tick < WAT.every && (mx * mx + mz * mz) <= 9) return;
  WAT.tick = 0;
  WAT.lastX = camera.position.x; WAT.lastZ = camera.position.z;
  WAT.planeY = nearestWaterY(camera.position.x, camera.position.z);
  renderWaterReflection();
}

export function initWater(renderer, scene, camera, skyDome, level = 2) {
  _wctx = { renderer, scene, camera, skyDome, viewDist: _wctx.viewDist };
  if (typeof level === 'number') WAT.level = level;
  if (!WAT.mat) return;
  try {
    waterInitReflection();
  } catch (e) {
    console.warn('[VODA] odraz vypnutý:', e);
    WAT.level = 0;
    try { WAT.mat.uniforms.uReflMix.value = 0; } catch { /* bez shaderu niet čo stíšiť */ }
  }
  WAT.ready = true;
}
