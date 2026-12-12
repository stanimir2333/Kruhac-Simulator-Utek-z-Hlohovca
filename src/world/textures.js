// src/world/textures.js — procedurálne PBR textúry + AssetManager (verbatim port z monolitu, js 4109–4842).
import * as THREE from 'three';
import { S } from './shared.js';
// B31: zaoblené hranové hmoty pre AI autá (pozri buildShared nižšie).
import { RoundedBoxGeometry } from 'three/addons/geometries/RoundedBoxGeometry.js';

// Hra beží CELÁ aj keď assets/textures/ neexistuje (pozri assets/textures/README.md).
// Každý slot si hneď vytvorí syntetickú CanvasTexture, takže buildShared() môže bežať
// synchrónne, build nikdy neblikne a scéna nikdy nie je čierna. Ak sa súbor podarí
// načítať, prepíšeme IBA source.data tej istej textúry -> GPU prepíše existujúci
// upload (rovnaké POT rozmery), materiály ostanú napojené, nevzniká nový objekt ani
// leak. Chýbajúci, pokazený alebo ne-power-of-two súbor = tichý fallback na procedúru.
const ASSET_ROOT = "assets/textures/";
// Desktop zvládne 2K (fasáda má 2048px fotku), mobil/raspberry ostáva na 1024.
// Väčšie súbory sa NEODMIETAJÚ — adoptAsset() ich zmenší na canvas v pomere
// 1/2, takže 2K assety fungujú aj na zariadeniach s nižším stropom.
const ASSET_MAX_PX = S.LOW_END ? 1024 : 2048;
const TEX_SLOTS = [];                         // [{key, path, tex, size, src}]
let TEX_PENDING = 0;                          // sloty, ktoré ešte čakajú na súbor
const ASSET_LOADER = new THREE.TextureLoader();

export function isPOT(n){ return n > 0 && (n & (n - 1)) === 0; }

// --- PERIODICKÝ value / fBm / ridged noise -----------------------------------
// Šum MUSÍ byť tileable: mriežka sa zvlná po svojom bode, takže ľavý == pravý a
// horný == spodný okraj. Bez toho je na každej dlažbe vidieť švík a mipmapy ho
// zosilňujú. (Pôvodný speckle() robil mriežku s krokom ~7,4 px - to bolo moiré.)

export function thash(ix, iy, n, seed){
  ix = ((ix % n) + n) % n; iy = ((iy % n) + n) % n;
  let h = Math.imul(ix, 374761393) ^ Math.imul(iy, 668265263) ^ Math.imul(seed | 0, 2246822519);
  h = Math.imul(h ^ (h >>> 13), 1274126177);
  return ((h ^ (h >>> 16)) >>> 0) * 2.3283064365386963e-10;   // /2^32
}

export function tval(x, y, n, seed){
  const xi = Math.floor(x), yi = Math.floor(y);
  const xf = x - xi, yf = y - yi;
  const u = xf*xf*(3 - 2*xf), v = yf*yf*(3 - 2*yf);
  const a = thash(xi, yi, n, seed), b = thash(xi + 1, yi, n, seed);
  const c = thash(xi, yi + 1, n, seed), d = thash(xi + 1, yi + 1, n, seed);
  const ab = a + (b - a)*u, cd = c + (d - c)*u;
  return ab + (cd - ab)*v;
}

export function tfbm(u, v, n, oct, seed){
  let a = 1, sum = 0, norm = 0, c = n;
  for(let o = 0; o < oct; o++){ sum += a*tval(u*c, v*c, c, seed + o*101); norm += a; a *= 0.5; c *= 2; }
  return sum / norm;
}
// ridged: 1-|2n-1| -> ostré hrebene = prirodzené trhliny a porezy povrchu

export function tridge(u, v, n, oct, seed){
  let a = 1, sum = 0, norm = 0, c = n;
  for(let o = 0; o < oct; o++){
    sum += a*(1 - Math.abs(2*tval(u*c, v*c, c, seed + o*211) - 1));
    norm += a; a *= 0.5; c *= 2;
  }
  return sum / norm;
}

export function ss01(t){ return t < 0 ? 0 : (t > 1 ? 1 : t); }

export function sstep(a, b, t){ t = ss01((t - a)/(b - a)); return t*t*(3 - 2*t); }

// --- canvas -> THREE.Texture (POT + mipmapy + anizotropia + tiling) ----------

export function newCanvas(size){
  const c = document.createElement("canvas");
  c.width = size; c.height = size;              // power-of-two = mipmapy sú povolené
  return c;
}

export function paintCanvas(size, painter){
  const c = newCanvas(size);
  const g = c.getContext("2d");
  if(g) painter(g, size);
  else if(typeof console !== "undefined") console.warn("[TEX] paintCanvas: getContext null (" + size + ")");
  return c;
}

export function texFromCanvas(c, srgb, repeat){
  const t = new THREE.CanvasTexture(c);
  t.colorSpace = srgb ? THREE.SRGBColorSpace : THREE.NoColorSpace;  // normály/roughness = lineárne
  t.wrapS = THREE.RepeatWrapping; t.wrapT = THREE.RepeatWrapping;
  t.generateMipmaps = true;                      // minifikácia v diaľke bez šípkov
  t.minFilter = THREE.LinearMipmapLinearFilter;  // trilinear
  t.magFilter = THREE.LinearFilter;
  t.anisotropy = S.TEX_ANISO;                      // ostré aj pri ostrom uhle (clamped to getMaxAnisotropy in main.js)
  if(repeat) t.repeat.set(repeat[0], repeat[1]);
  return t;
}

// Detailná normálová mapa pre mikro-detail povrchov (asfalt, betón, chodníky).
// Snímková vysokofrekvenčná normálová perturbácia, ktorú shadery blends-pnú
// s povrchovou normálovou mapou pri bližskom pohľade (pixel footprints < ~2 texely).
// Tileable, bez žiadnych externých súborov — čisto procedurálna.
export function fDetailNormal(SZ){
  const c = newCanvas(SZ), g = c.getContext("2d");
  if(!g){ if(typeof console!=="undefined") console.warn("[TEX] fDetailNormal: getContext null"); return c; }
  const img = g.createImageData(SZ, SZ), d = img.data;
  for(let y = 0; y < SZ; y++){
    for(let x = 0; x < SZ; x++){
      const u = x/SZ, v = y/SZ, i = (y*SZ + x)*4;
      // Nízka frekvencia = hrudky/kamienky (~6 cm), vysoká = jemné zrno (~1,5 cm).
      // 256 px na 4 m dlažbu = 1,56 cm/px, takže obe frekvencie sú rozlíšiteľné.
      const n1 = tfbm(u, v, 24, 2, 5001);
      const n2 = tfbm(u, v, 96, 1, 5002);
      const nx = (n1 - 0.5) * 0.30 + (n2 - 0.5) * 0.18;
      const ny = (n1 - 0.5) * 0.30 + (n2 - 0.5) * 0.18;
      const nz = 0.92 + (n1 - 0.5) * 0.08;
      const L = 1/Math.sqrt(nx*nx + ny*ny + nz*nz);
      d[i]   = ((nx*L)*0.5 + 0.5)*255;
      d[i+1] = ((ny*L)*0.5 + 0.5)*255;
      d[i+2] = ((nz*L)*0.5 + 0.5)*255;
      d[i+3] = 255;
    }
  }
  g.putImageData(img, 0, 0);
  return c;
}

// ---------- GTA SA DEKALTY: fallbacky (platí aj vtedy, keď dochádza k LOW_END) ----------
// tiremark = biely opotrebovaný kolieskom asfalt (krátke výstupky, radiaca alfa);
// crosswalk = biely štrajkpolia; shrubs = sprite z trstin + kvetináčov.

export function fTireMark(SZ){
  const f = newField(SZ), g = f.g;
  if(!g){ if(typeof console!=="undefined") console.warn("[TEX] fTireMark: getContext null"); return f; }
  const img = g.createImageData(SZ, SZ), d = img.data;
  const cx = SZ/2, cy = SZ/2;
  for(let y = 0; y < SZ; y++) for(let x = 0; x < SZ; x++){
    const i = (y*SZ + x)*4;
    const u = x/SZ;
    const r = Math.sqrt((x-cx)*(x-cx) + (y-cy)*(y-cy)) / SZ;
    // pás gumy: jadro plné, okraje rozstrapkané (decal sa otáča po smere jazdy)
    let a = sstep(0.40, 0.05, r);
    // vzorka behúňa: pozdĺžne drážky (ležia v smere šmyku), aby stopa nebola
    // jednoliata škvrna. Drážky sú rovnobežné s dlhou osou decalu.
    const tread = 0.5 + 0.5*Math.sin((y/SZ)*Math.PI*2*7);
    a *= 0.62 + 0.38*tread;
    for(let k = 0; k < 3; k++)
      a += sstep(0.10, 0.36, Math.abs(y/SZ - 0.35 - k*0.12)) * sstep(0.5, 0.85, r) * 0.32;
    // zodraté hrany: šum uberá alfu, aby stopa nekončila presnou elipsou
    const wear = tfbm(u, y/SZ, 48, 2, 73);
    a *= 0.55 + wear*0.65;
    a += (thash(x, y, SZ, 77) - 0.5) * 0.16;
    d[i] = 240; d[i+1] = 235; d[i+2] = 218;
    d[i+3] = Math.max(0, Math.min(1, a)) * 255;
  }
  g.putImageData(img, 0, 0);
  return f;
}

export function fCrosswalk(SZ){
  const f = newField(SZ), g = f.g;
  if(!g){ if(typeof console!=="undefined") console.warn("[TEX] fCrosswalk: getContext null"); return f; }
  const img = g.createImageData(SZ, SZ), d = img.data;
  // Priechod pre chodcov (Z 1a): pásy idú v smere jazdy a opakujú sa po šírke
  // vozovky — na 7,2 m širokom decali je to 8 pásov po 0,43 m s 0,47 m
  // medzerou. Pôvodný painter miešal `max` z jednostranných smoothstepov, takže
  // celá textúra vyšla biela (žiadne medzery).
  const NB = 8, HALF = 0.030, EDGE = 0.010;
  for(let y = 0; y < SZ; y++) for(let x = 0; x < SZ; x++){
    const u = x/SZ, v = y/SZ, i = (y*SZ + x)*4;
    let a = 0;
    for(let c = 0; c < NB; c++){
      const cc = (c + 0.5)/NB;
      const b = sstep(cc - HALF - EDGE, cc - HALF, u) * (1 - sstep(cc + HALF, cc + HALF + EDGE, u));
      if(b > a) a = b;
    }
    // Vápenná farba po zime: pukliny, odlupnuté miesta a špina v každej
    // štrajke. Bez toho vyzerá prechod ako čerstvo nastriekaný plast.
    const chip = sstep(0.60, 0.80, tfbm(u, v, 32, 2, 71));      // odlupnuté plochy
    const grain = tfbm(u, v, 192, 2, 73);                        // zrnitosť farby
    a *= 1 - chip*0.75;
    a *= 0.72 + grain*0.34;
    const dirt = sstep(0.62, 0.92, tfbm(u, v, 8, 2, 79));
    const j = (thash(x, y, SZ, 83) - 0.5)*10;
    d[i] = 250 - chip*40 - dirt*34 + j; d[i+1] = 246 - chip*40 - dirt*30 + j; d[i+2] = 234 - chip*38 - dirt*22 + j;
    d[i+3] = Math.max(0, Math.min(1, a*0.90 + 0.015))*255;
  }
  g.putImageData(img, 0, 0);
  return f;
}

export function fShrubs(SZ){
  const f = newField(SZ), g = f.g;
  if(!g){ if(typeof console!=="undefined") console.warn("[TEX] fShrubs: getContext null"); return f; }
  const img = g.createImageData(SZ, SZ), d = img.data;
  const put = (x, y, r, col) => {
    for(let yy = Math.max(0, Math.round(y)-r); yy <= Math.min(SZ-1, Math.round(y)+r); yy++)
      for(let xx = Math.max(0, Math.round(x)-r); xx <= Math.min(SZ-1, Math.round(x)+r); xx++){
        const t = Math.min(1, Math.hypot(xx-x, yy-y)/r);
        const m = (1-t)*(1-t)*(3-2*t);
        if(m <= 0) continue;
        const i = (yy*SZ + xx)*4;
        d[i] = col[0]*m*255; d[i+1] = col[1]*m*255; d[i+2] = col[2]*m*255;
        d[i+3] = Math.max(d[i+3], m*255);
      }
  };
  const ybase = SZ*0.65;
  for(let k = 0; k < 3; k++){
    const x = SZ*(0.25+k*0.25) + (k-1)*12;
    const top = SZ*0.14 + k*SZ*0.13 + (k%2 ? -6 : 6);
    const bw = SZ*0.045;
    for(let y = Math.min(ybase, top); y <= ybase; y++){
      const t = (ybase - y)/Math.max(1, ybase - top);
      const w = Math.max(1, Math.round(bw*t));
      for(let xx = Math.round(x)-w/2; xx <= Math.round(x)+w/2; xx++){
        const i = (Math.round(y)*SZ + Math.round(xx))*4;
        d[i] = 52; d[i+1] = 66; d[i+2] = 30; d[i+3] = 255;
      }
    }
    put(x, top-10, 3, [205, 176, 40]);
    put(x, top-7, 2, [238, 232, 206]);
    for(let j = 0; j < 4; j++) put(x + SZ*0.18*(j-1.5), ybase - 10 + j*4, 2.2, [170, 30, 40]);
  }
  g.putImageData(img, 0, 0);
  return f;
}

export function makeTex(size, painter){ return texFromCanvas(paintCanvas(size, painter), true); }

// Slot = hotový canvas: založí textúru a POZADIA ju nahradiť súborom z disku.
// path === null -> čisto procedurálny slot (žiadny sieťový pokus).

export function texSlotCanvas(key, path, canvas, srgb, repeat, onAdopt){
  const tex = texFromCanvas(canvas, srgb, repeat);
  // onAdopt(tex) sa zavola, keď súbor z disku nahradí procedurálny canvas - sloty
  // so sprievodnými mapami odvodenými z obrázka (napr. fasáda) si tak prepočítajú
  // sprievodné mapy z tej istej fotografie, ktorá je práve naviazaná.
  const slot = { key:key, path:path, tex:tex, size:canvas.width, onAdopt:onAdopt, srgb:srgb,
                 src: path ? "caka" : "procedural" };
  S.TEX[key] = tex;
  TEX_SLOTS.push(slot);
  if(path){
    TEX_PENDING++;
    const done = function(){ TEX_PENDING--; if(TEX_PENDING === 0) texReport(); };
    try{
      ASSET_LOADER.load(ASSET_ROOT + path,
        function(loaded){ adoptAsset(slot, loaded); done(); },
        undefined,
        function(){ slot.src = "procedural (subor chyba)"; done(); });
    }catch(e){ slot.src = "procedural (subor chyba)"; done(); }
  }
  return tex;
}

export function texSlot(key, path, size, srgb, repeat, painter, onAdopt){
  return texSlotCanvas(key, path, paintCanvas(size, painter), srgb, repeat, onAdopt);
}
// TextureLoader posiela callbacku TEXTURE, nie HTMLImageElement. Kým by sme čítali
// img.naturalWidth priamo, dostali by sme undefined a každý súbor by skončil ako
// "0x0, nie je POT" - teda by sa nikdy nenačítal nič.

export function adoptAsset(slot, loaded){
  const img = loaded.image || loaded;             // ImageLoader dá img, TextureLoader texture
  const w = (img.naturalWidth  || img.width  || 0) | 0;
  const h = (img.naturalHeight || img.height || 0) | 0;
  if(!isPOT(w) || !isPOT(h)){
    slot.src = "procedural (odmietnuté " + w + "x" + h + ", nie je POT)";
    if(typeof console !== "undefined") console.warn("[TEX] " + slot.key + ": " + slot.src + " -> ostáva procedúra");
    return;
  }
  // 2K/4K súbor: zmenši na POT strop (pomer strán ostáva, obe strany sú mocniny 2).
  // Normal/roughness mapy stačí polovica: pri normalScale 0.5–0.9 a dlažbe 4–8 m
  // nesú 14 megapixelov detail, ktorý sa na obrazovke nikdy nezobrazí. Šetrí ~56 MB.
  const cap = (slot.srgb === false) ? (S.LOW_END ? 256 : 512) : ASSET_MAX_PX;
  let iw = w, ih = h;
  while(iw > cap || ih > cap){ iw >>= 1; ih >>= 1; }
  if(iw !== w || ih !== h){
    const c = newCanvas(iw);
    c.height = ih;
    const g = c.getContext("2d");
    if(g){
      g.imageSmoothingEnabled = true;
      g.imageSmoothingQuality = "high";
      g.drawImage(img, 0, 0, iw, ih);
      slot.tex.image = c;
      slot.tex.needsUpdate = true;
      slot.src = "subor " + w + "x" + h + " -> " + iw + "x" + ih;
      if(slot.onAdopt){ try{ slot.onAdopt(slot.tex); }catch(e){} }
      return;
    }
  }
  slot.tex.image = img;           // r160: image je setter na source.data
  slot.tex.needsUpdate = true;    // GPU prepíše ten istý upload - žiadny nový objekt, žiadny leak
  slot.src = "subor " + w + "x" + h;
  if(slot.onAdopt){ try{ slot.onAdopt(slot.tex); }catch(e){} }
}

// --- polia na canvas ---------------------------------------------------------
// Jeden alokovaný RGBA buffer + výškové pole: všetky mapy z jedného prechodu po
// texeli (žiadne tri canvas prepisy, žiadne alokácie vo vykresľovacích slučkách).

export function newField(size){
  const c = newCanvas(size);
  const g = c.getContext("2d");
  if(!g){
    if(typeof console !== "undefined") console.warn("[TEX] newField: getContext('2d') vrátil null (" + size + " px) - textúra bude prázdna");
    return { size:size, c:c, g:null, img:null, d:null, hf:new Float32Array(size*size) };
  }
  const img = g.createImageData(size, size);
  return { size:size, c:c, g:g, img:img, d:img.data, hf:new Float32Array(size*size) };
}

export function putField(f, i, r, gr, b){
  if(!f || !f.d) return;
  const j = i*4;
  f.d[j] = r; f.d[j+1] = gr; f.d[j+2] = b; f.d[j+3] = 255;
}

export function commitField(f){
  // fRoofTile/fPave/fTrim (z remote merge) už samé volajú commitField(f) a
  // vrátia objekt { S, dif, hf, rg } — ak príde taký, vráť hotový .dif, aby
  // sa pri omyle vrátil existujúci canvas namiesto crashu "reading 'width'".
  if(f && !f.c && f.dif) return f.dif;
  if(!f || !f.c) return f ? f.c : null;
  // f.g môže byť null (kontext sa nepodarilo získať) - získaj čerstvý kontext
  let g = f.g;
  if(!g) g = f.c.getContext("2d");
  if(g && f.img){ g.putImageData(f.img, 0, 0); f.g = g; }
  else if(g && f.d){
    try { const img = g.createImageData(f.size, f.size); img.data.set(f.d); g.putImageData(img, 0, 0); f.g = g; } catch(_e){}
  }
  return f.c;
}
// výškové pole -> tangent-space normálová mapa (sobel zo zabaleného poľa)

export function normalCanvas(size, hf, strength){
  const c = newCanvas(size), g = c.getContext("2d");
  if(!g){ if(typeof console!=="undefined") console.warn("[TEX] normalCanvas: getContext null"); return c; }
  const img = g.createImageData(size, size), d = img.data;
  for(let y = 0; y < size; y++){
    const row = y*size, ym = ((y - 1 + size) % size)*size, yp = ((y + 1) % size)*size;
    for(let x = 0; x < size; x++){
      const xm = (x - 1 + size) % size, xp = (x + 1) % size;
      const nx = (hf[row + xm] - hf[row + xp])*strength;
      const ny = (hf[ym + x] - hf[yp + x])*strength;
      const inv = 1/Math.sqrt(nx*nx + ny*ny + 1);
      const i = (row + x)*4;
      d[i] = (nx*inv*0.5 + 0.5)*255;
      d[i+1] = (ny*inv*0.5 + 0.5)*255;
      d[i+2] = (inv*0.5 + 0.5)*255;
      d[i+3] = 255;
    }
  }
  g.putImageData(img, 0, 0);
  return c;
}
// ľubovoľné pole -> sivá (lineárna) mapa, napr. roughness

export function grayCanvas(size, f){
  const c = newCanvas(size), g = c.getContext("2d");
  if(!g){ if(typeof console!=="undefined") console.warn("[TEX] grayCanvas: getContext null"); return c; }
  const img = g.createImageData(size, size), d = img.data;
  for(let i = 0, n = size*size; i < n; i++){
    const j = i*4, v = ss01(f[i])*255;
    d[j] = v; d[j+1] = v; d[j+2] = v; d[j+3] = 255;
  }
  g.putImageData(img, 0, 0);
  return c;
}

// ŠKVRNTY MUSIA BYŤ ROZMIESTNENÉ NÁHODNE, nie aritmetickou postupnosťou.
// Pôvodne to bolo g.fillRect((i*37)%size, (i*91)%size, 2, 2). Keďže gcd(37,256)=1,
// postupnosť (i*37)%size prejde všetkých 256 stĺpcov a každý stĺpec dostane
// takmer rovnaký počet škvrnt (4-5). Výsledok preto NIE JE šum, ale mriežka s krokom
// ~7.4 texela, ktorá bije proti mriežke pixelov a po minifikácii robí PRAVIDELNÉ
// MOIRÉ PRUHY. Náhodná (hash) rozmiestnenie sa dá správne vyfiltrovať mipmapami.

export function speckleHash(i){
  let x = (i + 0x9e3779b9) | 0;
  x ^= x >>> 16; x = Math.imul(x, 0x21f0aaad);
  x ^= x >>> 15; x = Math.imul(x, 0x735a2d97);
  x ^= x >>> 15;
  return x >>> 0;
}

export function speckle(g, size, n, alpha){
  for(let i=0;i<n;i++){
    const v = speckleHash(i*4) % 256;
    const x = speckleHash(i*4+1) % size, y = speckleHash(i*4+2) % size;
    const w = 1 + (speckleHash(i*4+3) % 2);
    g.fillStyle = "rgba(" + v + "," + v + "," + v + "," + alpha + ")";
    g.fillRect(x, y, w, w);
  }
}

// ---------- PROCEDURÁLNE PBR TEXTÚRY (fallback pre assets/textures/**) ----------
// Veľkosť 512 pri dlažbe 4 m = 128 px/m: zrno asfaltu je čitateľné z kabíny aj zo
// 300 m a anizotropia (TEX_ANISO) to udrží ostré namiesto rozmazanej šedej plochy.

// ASFALT (GTA:SA look): jeden prechod po texeli vyrobí VŠETKY tri mapy naraz -
// výšku (normálová mapa), svetlosť (difúzia) a drsnost. Žiadny druhý prechod.

export function fAsphalt(SZ){
  const f = newField(SZ), rg = new Float32Array(SZ*SZ);
  for(let y = 0; y < SZ; y++) for(let x = 0; x < SZ; x++){
    const u = x/SZ, v = y/SZ, i = y*SZ + x;
    const grain = tfbm(u, v, 64, 3, 11);                          // hrubé zrno
    const fine  = tfbm(u, v, 256, 2, 29);                         // jemné zrno
    const stone = sstep(0.58, 0.82, tfbm(u, v, 96, 2, 47));       // svetlé kamienky
    const crack = 1 - sstep(0.02, 0.13, tridge(u, v, 24, 3, 83)); // trhliny
    // zalievané škáry: tmavé, hladké pásy živice — vidno ich na každej
    // staršej ceste a v GTA:SA držia pocit "opravovanej" vozovky
    const seam  = 1 - sstep(0.10, 0.18, tridge(u, v, 9, 2, 149));
    const patch = tfbm(u, v, 4, 2, 131);                          // fliaky živice
    // mastné škvrny od oleja: veľké mäkké mapy, ktoré sú hladšie než okolitý asfalt
    const oil   = sstep(0.66, 0.88, tfbm(u, v, 5, 2, 157));
    const h = grain*0.40 + fine*0.22 + stone*0.50 - crack*0.60 - seam*0.30;
    f.hf[i] = h;
    let l = 38 + h*52 + (patch - 0.5)*13 + (thash(x, y, SZ, 7) - 0.5)*7;
    if(stone > 0.55) l += (stone - 0.55)*46;                      // svetlý štrk
    if(crack > 0.25) l -= (crack - 0.25)*34;                      // tieň v trhline
    l -= seam*26;                                                 // čierna živica
    l -= oil*20;                                                  // olejová škvrna
    l = Math.max(13, Math.min(118, l));
    putField(f, i, l*0.92, l*0.94, l*0.98);                       // asfalt tmavší, menej modrý
    // drsnost: vyleštený štrk 0,70 / matné jamky 0,97; živica a olej sú hladké
    rg[i] = 0.90 - stone*0.20 + (crack > 0.25 ? 0.07 : 0) + seam*0.06 + (patch - 0.5)*0.10 - oil*0.30;
  }
  return { S:SZ, dif:commitField(f), hf:f.hf, rg:rg };
}

// TRÁVNIK. Priemerná svetlosť MUSÍ sedieť na GCPAL (tint je vo vertexColors a
// násobí mapu), inak terén zosilnie alebo stmavne. Base je držaný na ~#4a5238.

export function fGrass(SZ){
  const f = newField(SZ);
  for(let y = 0; y < SZ; y++) for(let x = 0; x < SZ; x++){
    const u = x/SZ, v = y/SZ, i = y*SZ + x;
    const clump = tfbm(u, v, 16, 3, 5);                          // zhluky rastliny
    const blade = tfbm(u, v, 128, 2, 61);                        // steblá
    const dry   = sstep(0.58, 0.86, tfbm(u, v, 6, 2, 97));       // vyschnuté škvrny
    const bare  = sstep(0.74, 0.92, tfbm(u, v, 48, 2, 131));     // holá pôda medzi zhlukmi
    f.hf[i] = clump*0.55 + blade*0.30 + dry*0.10 - bare*0.35;
    const t = ss01(clump*1.15 + blade*0.35 - 0.25);
    let r = 58 + t*30 + dry*16 + bare*22;
    let g = 70 + t*30 + dry*10 + bare*14;
    let b = 42 + t*22 + dry*6  + bare*4;
    const j = (thash(x, y, SZ, 17) - 0.5)*8;
    putField(f, i, r + j, g + j, b + j);
  }
  return f;
}

// HLINA / POĎ: rovnaká priemerná svetlosť ako trávnik (aby sa pri prelínaní
// terénu nerozsvietil), len hnedá a s kamienkami.

export function fDirt(SZ){
  const f = newField(SZ);
  for(let y = 0; y < SZ; y++) for(let x = 0; x < SZ; x++){
    const u = x/SZ, v = y/SZ, i = y*SZ + x;
    const base = tfbm(u, v, 12, 3, 313);                         // základ pôdy
    const grit = tfbm(u, v, 160, 2, 331);                        // zrno
    const peb  = sstep(0.72, 0.92, tfbm(u, v, 80, 2, 347));     // kamienky
    const wet  = sstep(0.70, 0.94, tfbm(u, v, 5, 2, 359));      // vlhké kaluže
    f.hf[i] = base*0.45 + grit*0.25 + peb*0.45;
    const t = ss01(base*1.2 + grit*0.3 - 0.25);
    let r = 74 + t*34 - wet*16, g = 62 + t*26 - wet*14, b = 46 + t*18 - wet*12;
    r += peb*26; g += peb*24; b += peb*20;
    const j = (thash(x, y, SZ, 23) - 0.5)*8;
    putField(f, i, r + j, g + j, b + j);
  }
  return f;
}

// ZVLNENIE TERÉNU: nízkoamplitúdové fBm. Terén má 20 m bunky a dlažbu 32 m, takže
// mapa smie byť len jemný reliéf - zodpovedá skalám a hrbkám, nie makro-vlnám.

export function fTerrainN(){
  const SZ = 256, hf = new Float32Array(SZ*SZ);
  for(let y = 0; y < SZ; y++) for(let x = 0; x < SZ; x++){
    const u = x/SZ, v = y/SZ;
    hf[y*SZ + x] = tfbm(u, v, 8, 3, 401)*0.7 + tfbm(u, v, 32, 2, 409)*0.3;
  }
  return hf;
}

// BETÓN: bezfarebný izotropný povrch (mydlý, takže sa zneskutočne ani na vertikálne
// stiahnutých UV nepozná). Priemerná svetlosť ~150/255 = lineárne 0,30.

export function fConcrete(SZ){
  const f = newField(SZ);
  for(let y = 0; y < SZ; y++) for(let x = 0; x < SZ; x++){
    const u = x/SZ, v = y/SZ, i = y*SZ + x;
    const base  = tfbm(u, v, 24, 3, 211);
    const grit  = tfbm(u, v, 192, 2, 223);
    const pit   = sstep(0.80, 0.95, tfbm(u, v, 96, 2, 227));    // dierky v zmesi
    const agg   = sstep(0.62, 0.80, tfbm(u, v, 64, 2, 229));    // kamienky
    const stain = sstep(0.60, 0.92, tfbm(u, v, 5, 3, 233));     // voda stekajúca z fasády
    f.hf[i] = base*0.35 + grit*0.30 + agg*0.35 - pit*0.55;
    const l = 150 + f.hf[i]*44 - stain*32 + (thash(x, y, SZ, 19) - 0.5)*7;
    putField(f, i, l, l*1.00, l*1.03);
  }
  return f;
}

// DREVO: kôra (zvislé vlákna + hrčové očká) a doskové drážky. Použije sa na
// kmeny stromov (MAT.trunk) a neskôr na drevené fasády / ploty.

export function fWood(SZ){
  const f = newField(SZ), plankH = SZ/6;
  for(let y=0;y<SZ;y++) for(let x=0;x<SZ;x++){
    const u = x/SZ, v = y/SZ, i = y*SZ + x;
    // kôra: ťahané zvislé vlákna (fBm so silne stlačenou osou x) + hrčové očká
    const fib  = tfbm(u*3, v, 128, 3, 617);
    const fib2 = tfbm(u*3, v, 32, 2, 619);
    const knot = sstep(0.80, 0.95, tfbm(u*0.5, v*0.5, 8, 2, 631));
    const rough= tfbm(u, v, 192, 2, 641);
    f.hf[i] = fib*0.45 + fib2*0.35 + rough*0.20 + knot*0.30;
    const t = ss01(fib*1.3 + fib2*0.5 - 0.35);
    let r = 92 + t*54, g = 66 + t*42, b = 44 + t*26;
    r -= knot*34; g -= knot*26; b -= knot*16;                 // tmavé očko
    const j = (thash(x, y, SZ, 31) - 0.5)*8;
    putField(f, i, r + j, g + j, b + j);
  }
  return f;
}

// TEHLA: 8 courses / 4 tehly na dlažku + väzba o pol tehly. Smerová textúra, preto
// ide na vlastný slot s vlastným tilingom (komíny sú 3 x 60 m).

export function fBrick(){
  const SZ = 256, f = newField(SZ), bw = SZ/4, bh = SZ/8;
  for(let y = 0; y < SZ; y++) for(let x = 0; x < SZ; x++){
    const u = x/SZ, v = y/SZ, i = y*SZ + x;
    const row = Math.floor(y/bh);
    const xs = x + ((row % 2) ? bw*0.5 : 0);       // väzba tehly o pol tehly
    const fx = ((xs % SZ) + SZ) % SZ;
    const mortar = ((y % bh) < bh*0.80) && ((fx % bw) < bw*0.86) ? 0 : 1;
    const bid = (row*17 + Math.floor(fx/bw)*29) % 5;
    const grain = tfbm(u, v, 128, 2, 307);
    f.hf[i] = mortar ? 0.10 : (0.5 + grain*0.3);
    let r, g, b;
    if(mortar){ r = 176; g = 172; b = 162; }
    else{
      const tone = 0.80 + bid*0.09, j = (grain - 0.5)*30;
      r = 158*tone + j; g = 86*tone + j; b = 64*tone + j;
    }
    putField(f, i, r, g, b);
  }
  return f;
}

// ŠTRK / BALLAST (železničné lôžko, ploché strechy). Jeden prechod = výška
// (normálová mapa), svetlosť (difúzia) a drsnosť — vzor fAsphalt: kamene sú
// menej drsné (vyhĺtené) a zmes medzi nimi matná s prachom.

export function fBallast(){
  const SZ = 256, f = newField(SZ), rg = new Float32Array(SZ*SZ);
  for(let y = 0; y < SZ; y++) for(let x = 0; x < SZ; x++){
    const u = x/SZ, v = y/SZ, i = y*SZ + x;
    const st = sstep(0.52, 0.74, tfbm(u, v, 72, 2, 503));       // jednotlivé kamene
    const base = tfbm(u, v, 16, 2, 509);
    const grit = tfbm(u, v, 144, 2, 521);                      // prach medzi kameňmi
    f.hf[i] = base*0.25 + st*0.75;
    const l = 96 + base*26 + st*56 + (grit - 0.5)*10;
    putField(f, i, l*1.0, l*0.99, l*0.96);
    rg[i] = 0.97 - st*0.22 + (grit - 0.5)*0.06;                // kameň 0.75 / zmes 0.97
  }
  return { S:SZ, dif:commitField(f), hf:f.hf, rg:rg };
}

// VLNITÝ PLECH (Kat. C — priemysel/obchody). Doteraz boli len farebné pruhy
// bez normálovej mapy → povrch vyzeral ako natretý plast. Teraz plnohodnotné
// PBR z jedného prechodu (vzor fAsphalt): sínusové rebríky po X (perioda
// SZ/8 px = 1,0 m pri dlažbe 8 m — UV plechu je v metriach×0.125, repeat 1),
// špinenie, prach a hrdza stékajúca VODOM (streaks sú zúžené v u).
export function fSheet(SZ){
  const f = newField(SZ), rg = new Float32Array(SZ*SZ);
  const RIB = SZ/8;                                  // px na jednu vlnu (1 m)
  for(let y = 0; y < SZ; y++) for(let x = 0; x < SZ; x++){
    const u = x/SZ, v = y/SZ, i = y*SZ + x;
    const rib  = Math.sin((x/RIB)*6.2832);           // -1 priehlbina .. +1 hrebeň
    const grime= sstep(0.55, 0.90, tfbm(u, v, 24, 3, 751));      // špinenie
    const rust = sstep(0.66, 0.88, tfbm(u*5, v, 48, 2, 761));    // hrdzavé stoky
    const grit = tfbm(u, v, 192, 2, 771);
    f.hf[i] = rib*0.5 + grit*0.06;
    let l = 196 + rib*30 - grime*46 - rust*52 + (grit - 0.5)*10;
    let r = l*0.97, g = l*1.00, b = l*1.04;          // zinočnatý plech je studený
    if(rust > 0.15){                                  // hrdza: teplá hnedočervená
      const t = rust*0.85;
      r = r*(1-t) + 128*t; g = g*(1-t) + 62*t; b = b*(1-t) + 38*t;
    }
    const j = (thash(x, y, SZ, 73) - 0.5)*6;
    putField(f, i, r + j, g + j, b + j);
    rg[i] = 0.44 + (1 - rib)*0.14 + grime*0.16 + rust*0.30;      // hrebeň lesklý
  }
  return { S:SZ, dif:commitField(f), hf:f.hf, rg:rg };
}

// TERRAKOTOVÁ ŠKRIDLA: rady valcových doštičiek s posunom o pol doštičky,
// svetlé čelo a tmavý kus medzi radmi. Jeden prechod = výška (normálová
// mapa), svetlosť (difúzia) a drsnosť, rovnaký vzor ako fAsphalt. Dlažba
// textúry = 2,4 m (repeat 8/2,4 pri UV v metriach×0.125), takže rada aj
// stĺpec škridlice je 0,30 m — vecná miera predkrytovej škridlice.

export function fRoofTile(SZ){
  const f = newField(SZ), rg = new Float32Array(SZ*SZ);
  const ROWS = 8, COLS = 8, RH = SZ/ROWS, CW = SZ/COLS;
  for(let y = 0; y < SZ; y++) for(let x = 0; x < SZ; x++){
    const u = x/SZ, v = y/SZ, i = y*SZ + x;
    const row = Math.floor(y/RH);
    const xs = x + ((row % 2) ? CW*0.5 : 0);          // väzba o pol doštičky
    const col = Math.floor((((xs % SZ) + SZ) % SZ)/CW);
    const xp = (((xs % SZ) + SZ) % SZ)/CW;            // 0..1 naprieč doštičkou
    const vp = (y % RH)/RH;                           // 0..1 od hornej hrany rady
    // valec doštičky: polkruhový profil + stred tvrdší
    const t = (xp*2) - 1;                             // -1..1
    const arc = Math.sqrt(Math.max(0, 1 - t*t*0.62)); // výška profilu
    const grain = tfbm(u, v, 128, 2, 701);
    const mossy = sstep(0.62, 0.82, tfbm(u, v, 5, 2, 709));
    const glaze = sstep(0.66, 0.86, tfbm(u, v, 64, 2, 719));
    // výška: profil doštičky + tmavý krok medzi radmi (horzóntna drážka)
    f.hf[i] = arc*0.55 + sstep(0.0, 0.38, vp)*0.30 + grain*0.15;
    // svetlosť: čelo valca svetlé (svieti odhora), kus medzi radmi tmavý
    // (tieň hornej doštičky)
    const tone = 0.82 + (thash(col, row, 4096, 29)*0.36);    // rozdiel doštičiek
    let l = 96 + arc*54 + vp*36 - (1 - vp)*30;               // profil + krok
    l += (grain - 0.5)*22 + (thash(x, y, SZ, 37) - 0.5)*6;
    l *= tone;
    let r = l*1.00, gg = l*0.55, b = l*0.40;
    if(mossy > 0.15){                                        // múchová patina
      r = r*0.78 + 22; gg = gg*1.05 + 30; b = b*0.72 + 16;
    }
    l = Math.max(34, Math.min(215, l));
    putField(f, i, Math.max(30, Math.min(215, r)), Math.max(26, Math.min(200, gg)), Math.max(20, Math.min(160, b)));
    rg[i] = 0.92 - glaze*0.14 + mossy*0.05;                  // matná hlinka + glazúra
  }
  return { S:SZ, dif:commitField(f), hf:f.hf, rg:rg };
}

// DLÁŽDENIE CHODNÍKOV: betónové kocky 0,3 m v mriežke 8×8 na dlažbu 2,4 m,
// väzba o pol kocky, škáry hlboké a tmavé.
// Škáry sú hlboké zárezy - normálová mapa dŕži hranu, difúzia má tmavú jazvu.

export function fPave(SZ){
  const f = newField(SZ), rg = new Float32Array(SZ*SZ);
  const N = 8, PW = SZ/N;
  for(let y = 0; y < SZ; y++) for(let x = 0; x < SZ; x++){
    const u = x/SZ, v = y/SZ, i = y*SZ + x;
    const row = Math.floor(y/PW);
    const xs = x + ((row % 2) ? PW*0.5 : 0);
    const col = Math.floor((((xs % SZ) + SZ) % SZ)/PW);
    const xp = (((xs % SZ) + SZ) % SZ)/PW, yp = (y % PW)/PW;
    const gritX = tfbm(u, v, 192, 2, 811);
    const grit2 = tfbm(u, v, 64, 2, 831);
    const damp  = sstep(0.58, 0.88, tfbm(u, v, 4, 2, 853));  // vlhké fliahy
    // kocky: škáry 8,5 % okraje kocky mierne zaoblené (chámfer)
    const ej = Math.min(xp, 1 - xp, yp, 1 - yp);
    const joint = ej < 0.085 ? 1 : (ej < 0.20 ? (0.20 - ej)/0.115 : 0);
    const id = (thash(col, row, 4096, 41) - 0.5);            // per-kocka tonalita
    f.hf[i] = -joint*0.85 + (1 - joint)*sstep(0, 0.5, ej)*0.30 + gritX*0.12;
    let l = 172 + id*36 + gritX*14 + grit2*10 - joint*92 - damp*46;
    l += (thash(x, y, SZ, 43) - 0.5)*7;
    l = Math.max(20, Math.min(215, l));
    putField(f, i, l, l*0.99, l*0.965);                      // kocky teplé
    rg[i] = 0.93 + id*0.05 + joint*0.05 - damp*0.06;         // škáry drsnejšie
  }
  return { S:SZ, dif:commitField(f), hf:f.hf, rg:rg };
}

// OMOK PRE TRIMY (rímsy, partáče, štíty, komíny): svetlá hladká omietka
// s jemným hrubým žula- zrnom. Neutrálny základ, vertex-tint odvedie farbu.

export function fTrim(SZ){
  const f = newField(SZ), rg = new Float32Array(SZ*SZ);
  for(let y = 0; y < SZ; y++) for(let x = 0; x < SZ; x++){
    const u = x/SZ, v = y/SZ, i = y*SZ + x;
    const blot   = tfbm(u, v, 10, 3, 907);
    const grit   = tfbm(u, v, 128, 2, 911);
    const streak = tfbm(u*3, v, 32, 2, 929);                 // horizontálne striekance
    f.hf[i] = blot*0.35 + grit*0.30 + streak*0.15;
    let l = 214 + (blot - 0.5)*34 + (grit - 0.5)*14 + (streak - 0.5)*12;
    l += (thash(x, y, SZ, 47) - 0.5)*8;
    l = Math.max(40, Math.min(255, l));
    putField(f, i, l, l*0.995, l*0.985);
    rg[i] = 0.86 + (blot - 0.5)*0.07;
  }
  return { S:SZ, dif:commitField(f), hf:f.hf, rg:rg };
}

// ---------- ULICA: opotrebenie pruhov, vpust, značky, EČV ----------

// OPOTREBENIE PRUHU (tire wear): mäkký pás tmavej gumy v strede pruhu.
// Alpha klesá k okrajom, zrno a škvrny ho rozbíjajú, aby nebol rovný pruh.
// Dlažba pozdĺž cesty je 8 m (UV v metroch/8), takže vzor je tileable v V.
export function fLaneWear(SZ){
  const f = newField(SZ);
  for(let y = 0; y < SZ; y++) for(let x = 0; x < SZ; x++){
    const u = x/SZ, v = y/SZ, i = y*SZ + x;
    const band  = sstep(0.5, 0.18, Math.abs(u - 0.5));          // 1 v strede, 0 na okraji
    const grain = tfbm(u*3, v, 64, 2, 1201);
    const patchy= sstep(0.40, 0.78, tfbm(u*2, v*2, 12, 2, 1207));
    // max ~0,46: pás má stmaviť, nie premaľovať vozovku na čierno
    const a = band * (0.12 + grain*0.16 + patchy*0.18);
    putField(f, i, 26, 25, 23);
    f.d[i*4+3] = Math.max(0, Math.min(1, a))*255;
  }
  return f;
}

// VPUST (uličný kanál): liatinová mreža s pozdĺžnymi štrbinami a hrdzou.
export function fGrate(SZ){
  const f = newField(SZ);
  for(let y = 0; y < SZ; y++) for(let x = 0; x < SZ; x++){
    const u = x/SZ, v = y/SZ, i = y*SZ + x;
    const frame = (u < 0.07 || u > 0.93 || v < 0.09 || v > 0.91) ? 1 : 0;
    const sl = Math.abs((((u - 0.07)/0.86)*7) % 1 - 0.5);
    const slot = sl < 0.28 ? 1 : 0;
    const rust = sstep(0.62, 0.90, tfbm(u, v, 24, 2, 1301));
    const grain = tfbm(u, v, 128, 2, 1303);
    let l = frame ? 86 : (slot ? 13 : 62);
    l += (grain - 0.5)*16 + rust*22;
    putField(f, i, l, l*0.995, l*0.975);
    f.hf[i] = l/255;
  }
  return f;
}

// DOPRAVNÉ ZNAČKY: atlas 4×4 buniek (128 px), mimo bunky priehľadné pozadie.
// Alpha test na materiáli vyreže tvar značky (kruh/trojuholník/štvorec), takže
// rovina 0,64 m stačí na všetky typy. Poradie buniek = typ značky v props.js
// (0 prednosť, 1 kruháč, 2 priechod, 3 rýchlosť 50, 4 zákaz vjazdu, 5 P,
//  6 hlavná cesta, 7 STOP).
export function paintSignAtlas(g, s){
  const cs = s/4;
  const disc = (x, y, r, fill) => { g.beginPath(); g.arc(x, y, r, 0, 6.2832); g.fillStyle = fill; g.fill(); };
  const poly = (pts, fill) => {
    g.beginPath(); g.moveTo(pts[0], pts[1]);
    for(let i = 2; i < pts.length; i += 2) g.lineTo(pts[i], pts[i+1]);
    g.closePath(); g.fillStyle = fill; g.fill();
  };
  const rrect = (x, y, w, h, r, fill) => {
    g.beginPath();
    g.moveTo(x + r, y); g.lineTo(x + w - r, y); g.quadraticCurveTo(x + w, y, x + w, y + r);
    g.lineTo(x + w, y + h - r); g.quadraticCurveTo(x + w, y + h, x + w - r, y + h);
    g.lineTo(x + r, y + h); g.quadraticCurveTo(x, y + h, x, y + h - r);
    g.lineTo(x, y + r); g.quadraticCurveTo(x, y, x + r, y);
    g.closePath(); g.fillStyle = fill; g.fill();
  };
  const text = (t, x, y, px, fill) => {
    g.fillStyle = fill; g.textAlign = "center"; g.textBaseline = "middle";
    g.font = "bold " + Math.round(px) + "px Arial, Helvetica, sans-serif";
    g.fillText(t, x, y);
  };
  for(let ci = 0; ci < 16; ci++){
    const ox = (ci % 4)*cs, oy = Math.floor(ci/4)*cs;
    g.save(); g.translate(ox, oy);
    g.beginPath(); g.rect(0, 0, cs, cs); g.clip();
    const q = cs;
    if(ci === 0){                        // Daj prednosť v jazde (trojuholník)
      poly([q*0.10,q*0.12, q*0.90,q*0.12, q*0.5,q*0.90], "#c8102e");
      poly([q*0.26,q*0.24, q*0.74,q*0.24, q*0.5,q*0.70], "#f4f1e8");
    } else if(ci === 1){                  // Kruhový objazd (modrý kruh, šípky)
      disc(q*0.5, q*0.5, q*0.43, "#f4f1e8");
      disc(q*0.5, q*0.5, q*0.40, "#1a5fa8");
      g.strokeStyle = "#f4f1e8"; g.lineWidth = q*0.075; g.lineCap = "round";
      for(let k = 0; k < 3; k++){
        const a0 = k*2.0944 + 0.25, a1 = a0 + 1.25;
        g.beginPath(); g.arc(q*0.5, q*0.5, q*0.20, a0, a1); g.stroke();
        const ax = q*0.5 + Math.cos(a1)*q*0.20, ay = q*0.5 + Math.sin(a1)*q*0.20;
        const tx = -Math.sin(a1), ty = Math.cos(a1);
        poly([ax + tx*q*0.10, ay + ty*q*0.10,
              ax - ty*q*0.07, ay + tx*q*0.07,
              ax + ty*q*0.07, ay - tx*q*0.07], "#f4f1e8");
      }
    } else if(ci === 2){                  // Priechod pre chodcov (modrý štvorec)
      rrect(q*0.09, q*0.09, q*0.82, q*0.82, q*0.07, "#f4f1e8");
      rrect(q*0.12, q*0.12, q*0.76, q*0.76, q*0.05, "#1a5fa8");
      poly([q*0.18,q*0.20, q*0.82,q*0.20, q*0.5,q*0.62], "#f4f1e8");
      disc(q*0.50, q*0.66, q*0.055, "#f4f1e8");
      g.strokeStyle = "#f4f1e8"; g.lineWidth = q*0.055; g.lineCap = "round";
      g.beginPath(); g.moveTo(q*0.50,q*0.72); g.lineTo(q*0.46,q*0.86); g.stroke();
      g.beginPath(); g.moveTo(q*0.50,q*0.72); g.lineTo(q*0.56,q*0.86); g.stroke();
    } else if(ci === 3){                  // Najvyššia dovolená rýchlosť 50
      disc(q*0.5, q*0.5, q*0.45, "#c8102e");
      disc(q*0.5, q*0.5, q*0.35, "#f4f1e8");
      text("50", q*0.5, q*0.54, q*0.34, "#141414");
    } else if(ci === 4){                  // Zákaz vjazdu (červený kruh, biely pruh)
      disc(q*0.5, q*0.5, q*0.44, "#c8102e");
      g.fillStyle = "#f4f1e8"; g.fillRect(q*0.18, q*0.44, q*0.64, q*0.12);
    } else if(ci === 5){                  // Parkovisko P
      rrect(q*0.09, q*0.09, q*0.82, q*0.82, q*0.07, "#f4f1e8");
      rrect(q*0.12, q*0.12, q*0.76, q*0.76, q*0.05, "#1a5fa8");
      text("P", q*0.5, q*0.54, q*0.58, "#f4f1e8");
    } else if(ci === 6){                  // Hlavná cesta (žltý kosoštvorec)
      poly([q*0.5,q*0.07, q*0.93,q*0.5, q*0.5,q*0.93, q*0.07,q*0.5], "#f4f1e8");
      poly([q*0.5,q*0.24, q*0.76,q*0.5, q*0.5,q*0.76, q*0.24,q*0.5], "#f2c218");
    } else if(ci === 7){                  // STOP (osemuholník)
      const oc = [];
      for(let k = 0; k < 8; k++){ const a = Math.PI/8 + k*Math.PI/4; oc.push(q*0.5 + Math.cos(a)*q*0.44, q*0.5 + Math.sin(a)*q*0.44); }
      poly(oc, "#c8102e");
      const ic = [];
      for(let k = 0; k < 8; k++){ const a = Math.PI/8 + k*Math.PI/4; ic.push(q*0.5 + Math.cos(a)*q*0.37, q*0.5 + Math.sin(a)*q*0.37); }
      poly(ic, "#f4f1e8");
      text("STOP", q*0.5, q*0.52, q*0.24, "#c8102e");
    }
    g.restore();
  }
}

// EČV: slovenská tabuľka (modrý pás EÚ, "SK", formát HC 123 AB = Hlohovec).
// Canvas je 256×64 (POT), takže sedí presne na pomery boxu 0,48 × 0,12 m.
export function paintPlate(g, w, h){
  g.fillStyle = "#e9e7dc"; g.fillRect(0, 0, w, h);
  g.fillStyle = "#0a3d91"; g.fillRect(0, 0, w*0.14, h);
  g.fillStyle = "#ffd617";
  for(let k = 0; k < 12; k++){
    const a = k/12*6.2832;
    g.beginPath(); g.arc(w*0.07 + Math.cos(a)*w*0.042, h*0.28 + Math.sin(a)*h*0.14, Math.max(1, h*0.018), 0, 6.2832); g.fill();
  }
  g.fillStyle = "#ffffff"; g.textAlign = "center"; g.textBaseline = "middle";
  g.font = "bold " + Math.round(h*0.34) + "px Arial, sans-serif";
  g.fillText("SK", w*0.07, h*0.68);
  g.strokeStyle = "#2a2a2a"; g.lineWidth = Math.max(2, h*0.05); g.strokeRect(1, 1, w-2, h-2);
  g.fillStyle = "#141414";
  g.font = "bold " + Math.round(h*0.60) + "px \"Arial Narrow\", Arial, sans-serif";
  g.fillText("HC 123 AB", w*0.58, h*0.54);
  // jemné špinenie a bodky po nitoch
  g.fillStyle = "rgba(60,55,45,0.10)";
  for(let k = 0; k < 10; k++) g.fillRect((k*67)%w, (k*29)%h, 6, 3);
  g.fillStyle = "rgba(30,30,30,0.55)";
  for(const yy of [h*0.12, h*0.88]){ g.beginPath(); g.arc(w*0.5, yy, 1.6, 0, 6.2832); g.fill(); }
}

// ALFA KARTIČKA TRÁVNATKA: 9 listov do dvoch zväzkov prekrížených párov.
// Pozadie zostáva TRANSPARENTNÉ (alphaTest 0,5 robí strih bez transparent).

export function paintTuft(g, s){
  const blade = (x0, x1, xC, top, w0, dark) => {
    const gr = g.createLinearGradient(0, s, 0, s - top - 4);
    gr.addColorStop(0, dark ? "#3f4a26" : "#55632f");
    gr.addColorStop(0.55, dark ? "#5d6f35" : "#74853f");
    gr.addColorStop(1, dark ? "#8b9a52" : "#a4b264");
    g.fillStyle = gr;
    g.beginPath();
    g.moveTo(x0, s);
    g.quadraticCurveTo(xC, s - top*0.55, x1, s - top);
    g.lineTo(x1 + w0, s - top);
    g.quadraticCurveTo(xC + w0*1.5, s - top*0.45, x0 + w0, s);
    g.closePath(); g.fill();
  };
  // ľavý zväzok (mohutnejší)
  blade(s*0.22, s*0.10, s*0.10, s*0.62, s*0.045, false);
  blade(s*0.26, s*0.20, s*0.19, s*0.80, s*0.050, true);
  blade(s*0.32, s*0.30, s*0.30, s*0.58, s*0.046, false);
  blade(s*0.10, s*0.02, s*0.04, s*0.44, s*0.040, true);
  // pravý zväzok
  blade(s*0.72, s*0.60, s*0.62, s*0.70, s*0.052, false);
  blade(s*0.78, s*0.70, s*0.66, s*0.48, s*0.045, true);
  blade(s*0.84, s*0.86, s*0.92, s*0.62, s*0.048, false);
  blade(s*0.70, s*0.82, s*0.78, s*0.86, s*0.040, true);
  // stredný tenký list medzi zväzkami
  blade(s*0.50, s*0.44, s*0.40, s*0.52, s*0.036, true);
}

// ALFA KARTIČKA LISTA: javorový list so žilnatinou (src/world/leaves.js).
// Priehľadné pozadie — strih robí alphaTest, nie transparent.
// TELESO JE BIELE: farbu listu dodáva instanceColor (jesenná paleta),
// takže jedna textúra obslúži všetky odtiene (žltý, oranžový, hnedý).
export function paintLeafCard(g, s){
  const cx = s * 0.5;
  const grd = g.createLinearGradient(0, s * 0.05, 0, s * 0.97);
  grd.addColorStop(0, "#ffffff");
  grd.addColorStop(0.55, "#f2f2ec");
  grd.addColorStop(1, "#dcdcd2");
  g.fillStyle = grd;
  // teleso listu (dva lúčové oblúky)
  g.beginPath();
  g.moveTo(cx, s * 0.05);
  g.bezierCurveTo(s * 0.95, s * 0.30, s * 0.90, s * 0.78, cx, s * 0.97);
  g.bezierCurveTo(s * 0.10, s * 0.78, s * 0.05, s * 0.30, cx, s * 0.05);
  g.closePath(); g.fill();
  // hlavná žilka
  g.strokeStyle = "rgba(90, 80, 40, 0.45)";
  g.lineWidth = Math.max(1, s * 0.022);
  g.beginPath(); g.moveTo(cx, s * 0.08); g.lineTo(cx, s * 0.95); g.stroke();
  // bočné žilky
  g.lineWidth = Math.max(1, s * 0.012);
  for(let i = 1; i < 6; i++){
    const y = s * (0.15 + i * 0.13);
    const w = s * 0.30 * Math.sin((i / 6) * Math.PI);
    g.beginPath(); g.moveTo(cx, y);
    g.quadraticCurveTo(cx + w * 0.6, y - s * 0.03, cx + w, y - s * 0.09); g.stroke();
    g.beginPath(); g.moveTo(cx, y);
    g.quadraticCurveTo(cx - w * 0.6, y - s * 0.03, cx - w, y - s * 0.09); g.stroke();
  }
  // stopka
  g.strokeStyle = "#8a6a3a";
  g.lineWidth = Math.max(1, s * 0.03);
  g.beginPath(); g.moveTo(cx, s * 0.94); g.lineTo(cx, s * 1.0); g.stroke();
}

// ---------- FASÁDA: omietka + sprievodné mapy ODVODENÉ z obrázka ----------

// PROCEDURÁLNA OMIETKA (fallback, kým nedobehne wall.jpg). Okná sa sem ZÁMERNE
// nekreslia: fasády majú skutočné otvory s vlastnou geometriou, takže maľovaná
// mriežka by ich dupľovala a pri file:// (kde sa wall.jpg nenačíta) by zostala
// navždy. Teplá krémovo-ochrová omietka (Street View Hlohovec 4/2025:
// ochra/krém/broskyňa) je neutrálny základ, ktorý vertex-tint (vertexColors)
// prefarbí do odtieňov kategórií A-D. UV steny sú v metroch×0.125, takže
// akýkoľvek pásik na dne textúry by sa opakoval každých 8 m výšky — preto
// žiadny zapečený kontaktný tieň; ten nesie vertex AO geometrie.
export function paintFacade(g,s){
  g.fillStyle = "#e9dfc6"; g.fillRect(0,0,s,s);
  // veľkoplošné fľaky znečistenia: dažďové/slnkové pásy na omietke (faint)
  g.globalAlpha = 0.05;
  for(let i=0;i<Math.round(5*s/128);i++){
    const pw = s*(0.18 + (speckleHash(i*53+11)%35)/100);
    const ph = s*(0.12 + (speckleHash(i*53+12)%25)/100);
    g.fillStyle = speckleHash(i*53+13)%2 ? "#7a6a4e" : "#b09a74";
    g.beginPath();
    g.ellipse(speckleHash(i*53+14)%s, speckleHash(i*53+15)%s, pw/2, ph/2,
      (speckleHash(i*53+16)%314)/100, 0, 6.2832);
    g.fill();
  }
  g.globalAlpha = 1;
  // jemné omietkové fľaky: rozlične veľké škvrny zašpinenia (deštrukt)
  g.globalAlpha = 0.06;
  for(let i=0;i<Math.round(14*s/128);i++){
    const pick = speckleHash(i*13)%97;
    g.fillStyle = pick < 33 ? "#9a8a72" : (pick < 66 ? "#f5efdc" : "#a89a84");
    g.beginPath(); g.arc(speckleHash(i*13+1)%s, speckleHash(i*13+2)%s,
      s*0.012 + speckleHash(i*13+3)%(Math.round(20*s/64)), 0, 6.2832);
    g.fill();
  }
  g.globalAlpha = 1;
  // vertikálne dažďové stopy pod parapetmi (very faint)
  g.globalAlpha = 0.05; g.fillStyle = "#55503f";
  for(let i=0;i<Math.round(10*s/128);i++){
    g.fillRect(speckleHash(i*29+7)%s, speckleHash(i*29+8)%(s-40), 1, 24+speckleHash(i*29+9)%30);
  }
  g.globalAlpha = 1;
  speckle(g,s,Math.round(260*s/128),0.08);
}

// --- ODVODENIE sprievodných fasádnych máp Z OBÁRKA ----------------------------
// Difúzia fasády môže byť ľubovoľná (fotka paneláku, tehla, omietka) a preto sa
// roughness / normálová mapa NEDRŽIA V RUKÁ. Obe sa odvodia z jasu difúzie, takže
// vždy sedia na tie isté okná:
//
//   sklo = pixel MIESTAMI výrazne tmavší ako jeho okolie (lokálne priemer)
//          -> hladké (roughness 0,28) + vyrezané do steny (normálová mapa)
//   stena = rovnomerný jas
//          -> drsná (roughness 0,88) a s jemným reliéfom z vlastného reliéfu
//
// Nepotrebujeme teda vedieť, kde okná sú - funguje to s ľubovoľnou fotografiou.
// Bez toho by fotka s iným rozvodom okien nechala vyrezané zosklony a hladké
// odlesky na holých stenách.
//
// (Fasády NEMAJÚ emisívnu mapu - rozsvietené okná boli vypnuté na žiadosť.)

export function boxBlur(src, SZ, r){        // dva prechody separableho box bluru
  const a = new Float32Array(SZ*SZ), b = new Float32Array(SZ*SZ), inv = 1/(2*r+1);
  for(let y=0;y<SZ;y++){             // vodorovne (okraj = okrajový bod)
    let sum = 0;
    for(let x=-r;x<=r;x++) sum += src[y*SZ + Math.min(SZ-1, Math.max(0,x))];
    for(let x=0;x<SZ;x++){
      a[y*SZ+x] = sum*inv;
      sum += src[y*SZ + Math.min(SZ-1, x+r+1)] - src[y*SZ + Math.max(0, x-r)];
    }
  }
  for(let x=0;x<SZ;x++){             // zvisle
    let sum = 0;
    for(let y=-r;y<=r;y++) sum += a[Math.min(SZ-1, Math.max(0,y))*SZ + x];
    for(let y=0;y<SZ;y++){
      b[y*SZ+x] = sum*inv;
      sum += a[Math.min(SZ-1, y+r+1)*SZ + x] - a[Math.max(0, y-r)*SZ + x];
    }
  }
  return b;
}

// Prekreslí tri canvasy TEXTÚR na mieste (putImageData ignoruje transform, takže
// netreba nič posúvať) a povie GPU, nech znovu uploadne ten istý upload.

export function facadeAux(SZ){
  const src = S.TEX.wall.image;
  if(!src) return false;
  const work = newCanvas(SZ), wg = work.getContext("2d");
  let gray;
  try{
    wg.drawImage(src, 0, 0, SZ, SZ);                       // canvas aj <img> ide
    const d = wg.getImageData(0, 0, SZ, SZ).data;          // rovnako ako predtým
    gray = new Float32Array(SZ*SZ);
    // LINEARIZUJEME: kontrast, rozmazanie aj derivácie musia bežať v lineárnom
    // svetle, inak by tmavé okná vyzerali výraznejšie, než sú.
    for(let i=0;i<SZ*SZ;i++){
      const l = (d[i*4]*0.2126 + d[i*4+1]*0.7152 + d[i*4+2]*0.0722)/255;
      gray[i] = l <= 0.04045 ? l/12.92 : Math.pow((l+0.055)/1.055, 2.4);
    }
  }catch(e){
    if(typeof console !== "undefined"){
      console.warn("[TEX] fasádu sa nepodarilo prečítať do canvasu (tainted, " +
        "napr. file:// bez --allow-file-access-from-files) - sprievodné fasádne " +
        "mapy ostávajú na mriežke winLayout()");
    }
    return false;
  }
  // 1) lokálna úroveň steny = silne rozmazaný jas (polomer ~1/64 dlažby)
  const wall = boxBlur(gray, SZ, Math.max(2, SZ>>6));
  // 2) sklo = relatívne tmavšie ako okolie; 0.10 pokles = plná hustota skla
  const glass = new Float32Array(SZ*SZ);
  for(let i=0;i<SZ*SZ;i++) glass[i] = ss01(((wall[i] - gray[i])/(wall[i] + 0.12) - 0.03) * 9.0);
  // 3) roughness + výškové pole na normálovú mapu
  const rc = newCanvas(SZ), rg = rc.getContext("2d"), ri = rg.createImageData(SZ, SZ), rd = ri.data;
  const hf = new Float32Array(SZ*SZ);
  for(let i=0;i<SZ*SZ;i++){
    const g = glass[i];
    rd[i*4] = rd[i*4+1] = rd[i*4+2] = (0.88 - g*0.60)*255;   // stena 0,88 / sklo 0,28
    rd[i*4+3] = 255;
    hf[i] = (gray[i] - wall[i])*0.9 - g*0.55;                 // reliéf steny + vyrezanie skla
  }
  // 4) prepíšeme pixely PRIAMO do existujúcich canvasov textúr (žiadny nový objekt)
  const _wr = S.TEX.winRough.image.getContext("2d"); if(_wr) _wr.putImageData(ri, 0, 0);
  const _wn = S.TEX.winNormal.image.getContext("2d"); if(_wn) _wn.drawImage(normalCanvas(SZ, hf, 1.2), 0, 0);
  S.TEX.winRough.needsUpdate = true;
  S.TEX.winNormal.needsUpdate = true;
  return true;
}

export function buildTextures(){
  // Časovanie jednotlivých fáz. fGrass/fDirt/fConcrete sú generátory pixelov
  // (512² × niekoľko fBm oktáv) a spolu zaberú najviac času z celého bootu;
  // bez čísel je každá ďalšia optimalizácia bootu odhadom.
  const T = (typeof performance !== 'undefined' && performance.now) ? () => performance.now() : () => 0;
  let _t = T();
  const mark = (name) => { const n = T(); if (n) console.log("[TEX] " + name + " " + (n - _t).toFixed(0) + " ms"); _t = n; };

  // ---------- ROAD: asfalt (difúzia + normála + drsnost) ----------
  // UV pásu je v METROCH (pozri buildStrip/mergedStrips), takže repeat = 1/4 znamená
  // dlažbu každé 4 m: 512 px / 4 m = 128 px/m. Zrno asfaltu čitateľné z kabíny.
  const ROAD_TILE = 4;
  const ROAD_REP = [1/ROAD_TILE, 1/ROAD_TILE];
  // Desktop 1024 px (128 px/m pri 8 m dlažbe): škáry panelov, praskliny asfaltu
  // a zrno omietky sú čitateľné z kabíny aj na chodníku. Mobil/raspberry ostáva
  // na 512 (64 px/m) — 4× menej práce pri boote a polovica VRAM.
  const HQ = S.LOW_END ? 512 : 1024;
  const A = fAsphalt(HQ);
  S.TEX.asphalt  = texSlotCanvas("asphalt",  "road/asphalt_diffuse.jpg",   A.dif, true,  ROAD_REP);
  S.TEX.asphaltN = texSlotCanvas("asphaltN", "road/asphalt_normal.jpg", normalCanvas(A.S, A.hf, 1.4), false, ROAD_REP);
  S.TEX.asphaltR = texSlotCanvas("asphaltR", "road/asphalt_roughness.jpg", grayCanvas(A.S, A.rg),  false,  ROAD_REP);
  mark("asphalt");

  // ---------- GTA SA: opotrebovaný asfalt + crosswalk ----------
  // tiremark/crosswalk/shrubs = GTA SA–štýlové dekality – rovnaké rozloženie, ako sa zvyklo
  // na pozície (tire marks sa nepokrývajú – naša "crosstisky" tu berú miestu po silnicách)
  const Q = 512;   // velkosť dekal
  S.TEX.tireMark = texSlotCanvas("tireMark", "road/tiremark.png",  commitField(fTireMark(Q)),  true, null);
  S.TEX.crosswalk = texSlotCanvas("crosswalk", "road/crosswalk.png", commitField(fCrosswalk(Q)), true, null);
  S.TEX.shrubs  = texSlotCanvas("shrubs",  "veg/shrubs.png",      commitField(fShrubs(Q)),       true, null);
  mark("decality: tiremark/crosswalk/shrubs");

  // ---------- TERRAIN: trávnik + hlina + zvlnenie ----------
  // repeat je odvodený z reálnej šírky mapy: 1 dlažba = ~32 m, teda 128 px / 32 m.
  const TW = (S.osm.bbox[2] - S.osm.bbox[0]) + 800;
  const TD = (S.osm.bbox[3] - S.osm.bbox[1]) + 800;
  // 1024 px / 16 m = 64 px/m: steblá trávnika sú čitateľné z kabíny. Pri 32 m by
  // fotka bola rozmazaná na polovicu. Opakovanie dlažby (281x cez 4,5 km) kryje
  // druhá vrstva v inom meradle a pod 34° (pozri GROUND_DIRT_XF).
  const GRASS_TILE = 16;
  const GRASS_REP = [Math.max(8, Math.round(TW/GRASS_TILE)), Math.max(8, Math.round(TD/GRASS_TILE))];
  const G = fGrass(HQ);
  const grassCanvas = commitField(G);
  const terrNCanvas = normalCanvas(256, fTerrainN(), 6.0);
  S.TEX.grass   = texSlotCanvas("grass",   "terrain/grass_diffuse.jpg", grassCanvas, true, GRASS_REP,
    function(tex){ // parky musia dostať TÚ ISTÚ fotku ako terén (inak je na trávniku viditeľný šev)
      const p = S.TEX.parkGrass;
      if(p && tex.image){ p.image = tex.image; p.needsUpdate = true; }
    });
  S.TEX.terrainN = texSlotCanvas("terrainN", "terrain/terrain_normal.jpg", terrNCanvas, false, GRASS_REP,
    function(tex){
      const p = S.TEX.parkGrassN;
      if(p && tex.image){ p.image = tex.image; p.needsUpdate = true; }
    });
  // Drsnosť trávnika: holé fliahy sú matnejšie, husté zhluky o čosi hladšie.
  // (predtým ju terén nemal vôbec — celý povrch bol jeden uniformný 0,98)
  S.TEX.grassR = texSlotCanvas("grassR", "terrain/grass_roughness.jpg",
    grayCanvas(HQ, G.hf.map(function(v){ return 0.90 + v * 0.09; })), false, GRASS_REP);
  // PARKY + OSTROVČEKY KRUHÁČOV: tá istá tráva a zvlnenie, ale v UV SVETA
  // (m/16, repeat 1). Terén má repeat odvodený z rozlohy mapy a UV 0..1,
  // parkové meshy nesú UV priamo v metroch/16 — preto klony bez GRASS_REP.
  S.TEX.parkGrass  = texFromCanvas(grassCanvas, true,  [1, 1]);
  S.TEX.parkGrassN = texFromCanvas(terrNCanvas, false, [1, 1]);
  // TEX.dirt je DVE mapy naraz: 2. vrstva terénu (scale berie z tDirtX v shadere
  // MAT.ground) a povrch nespevnených ciest (tu berie vlastný repeat 1/6 m).
  const D = fDirt(HQ);
  S.TEX.dirt    = texSlotCanvas("dirt",    "terrain/dirt_diffuse.jpg", commitField(D), true, [1/6, 1/6]);
  // Normálová mapa hliny (kamienky/zrno sú v hf fDirt, ktorú doteraz nikto
  // nečítal): polné cesty a brehy prestanú byť hladkým plastom.
  S.TEX.dirtN   = texSlotCanvas("dirtN",   "terrain/dirt_normal.jpg", normalCanvas(D.size, D.hf, 2.0), false, [1/6, 1/6]);
  // Drsnosť hliny: fDirt() nevracia žiadne .rg (je to štvorx policko),
  // takže fallback = stará 0,97 — dobehnutá sa prepíše súborom z disku.
  S.TEX.dirtR   = texSlotCanvas("dirtR",   "terrain/dirt_roughness.jpg",
    grayCanvas(D.size, D.hf.map(function(){ return 0.97; })), false, [1/6, 1/6]);
  mark("trávnik+hlina");

  // ---------- BUILDINGS: betón + tehla ----------
  // Betón je bez smeru, takže jeden slot zdieľajú komíny, veža, stĺpy aj pamätník.
  const C = fConcrete(HQ);
  S.TEX.concrete  = texSlotCanvas("concrete", "buildings/concrete_diffuse.jpg", commitField(C), true, [2, 2]);
  S.TEX.concreteN = texSlotCanvas("concreteN", "buildings/concrete_normal.jpg", normalCanvas(C.size, C.hf, 1.6), false, [2, 2]);
  S.TEX.concreteR = texSlotCanvas("concreteR", "buildings/concrete_roughness.jpg", grayCanvas(C.size, C.hf.map(function(){ return 0.92; })), false, [2, 2]);
  const BR = fBrick();
  S.TEX.brick  = texSlotCanvas("brick",  "buildings/brick.jpg", commitField(BR), true, [3, 12]);
  S.TEX.brickN = texSlotCanvas("brickN", "buildings/brick_normal.jpg", normalCanvas(BR.size, BR.hf, 2.2), false, [3, 12]);
  S.TEX.brickR = texSlotCanvas("brickR", "buildings/brick_roughness.jpg", grayCanvas(BR.size, BR.hf.map(function(){ return 0.95; })), false, [3, 12]);
  const WD = fWood(S.LOW_END ? 128 : 256);
  S.TEX.wood  = texSlotCanvas("wood",  "buildings/wood.png", commitField(WD), true, [1, 3]);
  S.TEX.woodN = texSlotCanvas("woodN", "buildings/wood_normal.jpg", normalCanvas(WD.size, WD.hf, 1.8), false, [1, 3]);
  mark("betón+tehla+drevo");

  // ---------- FASÁDA: difúzia zo slotu + 3 sprievodné mapy ODOVIDENÉ z nej ----
  // Difúzia je SLOT (buildings/wall.jpg, 2048px omietka bez okien): okná sú
  // samostatná 3D geometria, takže fotka nesmie mať vlastnú mriežku. Kým súbor
  // nedobehne, kreslí sa procedurálna omietka. Vertex-tint (vertexColors) ju
  // prefarbí do odtieňov kategórií A-D. Emisívnu / roughness / normálovú mapu
  // NEDRŽÍME - facadeAux() ich prepočíta z jasu difúzie, takže sadu 3x2 netreba
  // dodržať a funguje ľubovoľná fotka.
  const FS = HQ;                 // 512 px / 8 m steny = 64 px/m (mobile 256)
  S.TEX.winGrid = texSlot("wall", "buildings/wall.jpg", FS, true, null,
    function(g,s){ paintFacade(g, s); },
    function(){ facadeAux(FS); });          // súbor dobehol -> prepočítaj z fotky
  // Dve sprievodné mapy: najprv čisto placeholder (facadeAux ich hneď prepíše),
  // canvas musí existovať, lebo doň potom kreslíme pixely z odvodených polí.
  // MUSIA BYŤ LINEÁRNE: makeTex() robí sRGB difúziu, ale normal/roughness sa
  // nesmú dekódovať cez sRGB (inak je sklo zrkadlo a normály sú plytké).
  S.TEX.winRough = makeTex(FS, function(g,s){ g.fillStyle = "#d9d9d9"; g.fillRect(0,0,s,s); });
  S.TEX.winNormal= makeTex(FS, function(g,s){ g.fillStyle = "#8080ff"; g.fillRect(0,0,s,s); });
  S.TEX.winRough.colorSpace = THREE.NoColorSpace;
  S.TEX.winNormal.colorSpace = THREE.NoColorSpace;
  facadeAux(FS);                           // odvodiť z procedurálnej omietky
  // FLIP VERTIKÁLNE. ExtrudeGeometry dáva bočnej stene UV v = y (výška) RASTÚCU
  // nahor, no textura má predvolene flipY = true -> horný riadok obrázka dopadne
  // na pätu steny. Pri procedurálnej omietke to nebolo vidieť (mriežka je skoro
  // symetrická), ale fotka paneláku visela obrátene a "kontaktný tieň päty" bol
  // hore. Všetky TRI fasádne mapy musia mať flipY = 0 NARAZ, inak by sa
  // roughness / normal s difúziou rozšli.
  S.TEX.wall.flipY = false;
  S.TEX.winRough.flipY = S.TEX.winNormal.flipY = false;
  S.TEX.wall.needsUpdate = true;
  S.TEX.winRough.needsUpdate = S.TEX.winNormal.needsUpdate = true;

  // ŠKRIDLOVÁ STRECHA: plnohodnotné PBR (difúzia + normálová + drsnosť) namiesto
  // len bumpu. Dlažba 2,4 m: extrude UV sú v metriach×0.125, takže repeat = 8/2,4.
  // Súbory z gen_gta_textures.py; kým dobehnú, kreslí sa rovnaký procedurálny vzor.
  const RT = fRoofTile(HQ); // { S, dif, hf, rg } — painter si canvas commitol sám
  S.TEX.roofTile  = texSlotCanvas("roofTile",  "buildings/roof_tile.jpg", RT.dif, true,  [8/2.4, 8/2.4]);
  S.TEX.roofTileN = texSlotCanvas("roofTileN", "buildings/roof_tile_normal.jpg", normalCanvas(RT.S, RT.hf, 1.6), false, [8/2.4, 8/2.4]);
  S.TEX.roofTileR = texSlotCanvas("roofTileR", "buildings/roof_tile_roughness.jpg", grayCanvas(RT.S, RT.rg), false, [8/2.4, 8/2.4]);
  mark("škridlová strecha");
  // CHODNÍKY: dláždenie kockami 0,3 m (dlažba 2,4 m). UV chodníkových pásov je
  // v METROCH (vzor buildStrip), takže repeat je priamo 1/2,4 — meradlo sedí
  // aj na mostných chodníkoch aj na mestských vo vozovkách.
  const PA = fPave(HQ);
  S.TEX.pave  = texSlotCanvas("pave",  "road/pave_diffuse.jpg", PA.dif, true,  [1/2.4, 1/2.4]);
  S.TEX.paveN = texSlotCanvas("paveN", "road/pave_normal.jpg", normalCanvas(PA.S, PA.hf, 1.9), false, [1/2.4, 1/2.4]);
  S.TEX.paveR = texSlotCanvas("paveR", "road/pave_roughness.jpg", grayCanvas(PA.S, PA.rg), false, [1/2.4, 1/2.4]);
  mark("dláždenie");
  // ---------- ULICA: opotrebenie pruhov + vpuste + dopravné značky + EČV ----------
  // Opotrebenie pruhu: priehľadný tmavý pás gumy v strede pruhu (alpha je
  // v textúre). UV pásu je v metroch/8 po dĺžke, 1 dlaždica naprieč.
  S.TEX.laneWear = texSlotCanvas("laneWear", null, commitField(fLaneWear(128)), true, null);
  // Vpust: liatinová mreža; UV boxu 0..1 = celá mreža.
  S.TEX.grate = texSlotCanvas("grate", null, commitField(fGrate(128)), true, null);
  // Dopravné značky: atlas 4×4 buniek, UV bunky nesie geometria tabúľ.
  S.TEX.signAtlas = texSlot("signAtlas", null, 512, true, null, function(g, s){ paintSignAtlas(g, s); });
  // EČV: 256×64 canvas (POT) — modrý pás EÚ, SK a HC 123 AB (Hlohovec).
  const plateC = document.createElement("canvas"); plateC.width = 256; plateC.height = 64;
  const plateG = plateC.getContext("2d");
  if(plateG) paintPlate(plateG, 256, 64);
  S.TEX.plate = texSlotCanvas("plate", null, plateC, true, null);
  // RADIÁLNA ŽIARA: jedna procedurálna textúra pre svetelné šmuhy (smerovky,
  // brzdové/spätné svetlá, reflektory AI áut na vozovke). Aditívne body/plochy
  // ju zdieľajú, takže žiadna ďalšia textúra ani materiál na svetlo.
  S.TEX.glow = makeTex(128, function(g, s){
    const gr = g.createRadialGradient(s*0.5, s*0.5, 0, s*0.5, s*0.5, s*0.5);
    gr.addColorStop(0.00, "rgba(255,255,255,1)");
    gr.addColorStop(0.16, "rgba(255,246,220,0.92)");
    gr.addColorStop(0.42, "rgba(255,214,150,0.34)");
    gr.addColorStop(0.72, "rgba(255,180,90,0.08)");
    gr.addColorStop(1.00, "rgba(255,160,60,0)");
    g.fillStyle = gr; g.fillRect(0, 0, s, s);
  });
  // Mäkký kotúč dymu: bez mapy kreslil PointsMaterial štvorce a výfukové
  // častice vyzerali ako biela ryža. Biela s alfa gradientom — farbu dodáva
  // vertex color (sivý dym, oranžové iskry), takže textúra je zdieľaná.
  S.TEX.smoke = makeTex(128, function(g, s){
    const gr = g.createRadialGradient(s*0.5, s*0.5, 0, s*0.5, s*0.5, s*0.5);
    gr.addColorStop(0.00, "rgba(255,255,255,0.72)");
    gr.addColorStop(0.34, "rgba(248,250,252,0.46)");
    gr.addColorStop(0.68, "rgba(226,230,236,0.16)");
    gr.addColorStop(1.00, "rgba(215,220,226,0)");
    g.fillStyle = gr; g.fillRect(0, 0, s, s);
  });
  mark("ulica: wear/vpust/značky/EČV");
  // OMIETKA PRE TRIMY: rímsy/partáče/štíty/komíny/ventily (dlažba 4 m, repeat 8/4).
  // Sprievodné mapy: bez nich bol trim jediný veľký architektonický povrch bez
  // normál/drsnosti (biele plastové lišty). Sú lineárne a malé (512).
  const TR = fTrim(HQ);
  S.TEX.trim = texSlotCanvas("trim", null, TR.dif, true, [2, 2]);
  S.TEX.trimN = texSlotCanvas("trimN", null, normalCanvas(TR.S, TR.hf, 1.6), false, [2, 2]);
  S.TEX.trimR = texSlotCanvas("trimR", null, grayCanvas(TR.S, TR.rg), false, [2, 2]);
  mark("trim omietka");
  // TRÁVNATKO: alfa kartička pre inštancované tufty po celom svete.
  S.TEX.tuft = texSlot("tuft", null, 128, true, null, function(g,s){ paintTuft(g, s); });
  mark("tufty");
  // LIST: alfa kartička padajúcich listov (src/world/leaves.js). Slot, aby sa
  // dala neskôr nahradiť vlastnou fotkou bez zásahu do kódu.
  S.TEX.leafCard = texSlot("leafCard", null, 64, true, null, function(g,s){ paintLeafCard(g, s); });
  // Vlnitý plech pre priemysel/obchody (Kat. C): plnohodnotné PBR (difúzia +
  // normálová + drsnosť). Dlažba 8 m (UV metriach×0.125, repeat 1) nesie 8 vĺn
  // = perioda 1 m. Čisto procedurálny slot — žiadny súbor na disku.
  const SHEET = fSheet(HQ);
  S.TEX.sheet  = texSlotCanvas("sheet",  null, SHEET.dif, true,  [1, 1]);
  S.TEX.sheetN = texSlotCanvas("sheetN", null, normalCanvas(SHEET.S, SHEET.hf, 2.6), false, [1, 1]);
  S.TEX.sheetR = texSlotCanvas("sheetR", null, grayCanvas(SHEET.S, SHEET.rg), false, [1, 1]);
  // Štrková/asfaltová plochá strecha (Kat. B/C) a koľajnové lôžko — tá istá
  // textúra v DVOCH meradlách: ploché strechy majú UV ×0.125 (1 UV = 8 m,
  // repeat 1 → dlažba 8 m), lôžko má UV v metroch (repeat 1/2,4 → dlažba 2,4 m).
  // Klony zdieľajú obrazok; mení sa len tiling, takže jedno meradlo nepadne na
  // druhé. PBR je teraz plné: difúzia + normálová + drsnosť z fBallast().
  const BA = fBallast();
  S.TEX.gravel  = texSlotCanvas("gravel",  "buildings/gravel.jpg", BA.dif, true,  [1, 1]);
  S.TEX.gravelN = texSlotCanvas("gravelN", "buildings/gravel_normal.jpg", normalCanvas(BA.S, BA.hf, 2.4), false, [1, 1]);
  S.TEX.gravelR = texSlotCanvas("gravelR", "buildings/gravel_roughness.jpg", grayCanvas(BA.S, BA.rg), false, [1, 1]);
  // Lôžko je TÁ ISTÁ textúra v inom meradle: klon zdieľa source (žiadny druhý
  // 4 MB upload ani 3 ďalšie požiadavky), mení sa len repeat. Predtým sa tie
  // isté súbory načítavali dvakrát do šiestich textúr.
  const bRep = [1/2.4, 1/2.4];
  const cloneTex = function(t, rep){
    const c = t.clone(); c.repeat.set(rep[0], rep[1]); c.needsUpdate = true; return c;
  };
  S.TEX.ballast  = cloneTex(S.TEX.gravel,  bRep);
  S.TEX.ballastN = cloneTex(S.TEX.gravelN, bRep);
  S.TEX.ballastR = cloneTex(S.TEX.gravelR, bRep);
  S.TEX.facade = S.TEX.winGrid; // spätná kompatibilita (starý názov -> nová mriežka)
  S.TEX.bridge = texSlot("bridge", null, 256, true, [1/8, 1/8], function(g,s){
    g.fillStyle="#6f6f72"; g.fillRect(0,0,s,s);
    speckle(g,s,500,0.16);
    g.fillStyle="rgba(50,40,25,0.35)";
    for(let i=0;i<12;i++){ g.fillRect(0,(i*23)%s,s,3); }
  });
  // DETAILNÁ NORMÁLOVÁ MAPA: mikro-zrno pre asfalt, betón, chodníky — shadery
  // ju blendujú s hlavnou normálovou mapou pri bližskom pohľade.
  const DN = fDetailNormal(256);
  S.TEX.detailNormal = texFromCanvas(DN, false); // tiling je v UV (4 m), nie v repeat
  mark("fasády+strechy");
  texReport(true);
}

// ---------- REPORT: čo je naozaj naviazané na GPU (do konzoly) ----------
// Volá sa dvakrát: raz hneď po založení slotov (len jednoriadkový stav) a
// raz, keď posledný súbor dobehne - vtedy tabuľka, ktorá je už definitívna.

export function texReport(quiet){
  if(!(typeof console !== "undefined" && console.log)) return;
  const files = TEX_SLOTS.filter(function(s){ return s.src.indexOf("subor") === 0; }).length;
  if(quiet || TEX_PENDING > 0){
    console.log("%c[TEX] " + TEX_SLOTS.length + " slotov, " + TEX_PENDING + " sa zatial nacitava " +
      "z " + ASSET_ROOT + " (proceduralny fallback medzicasom)...",
      "color:#c9a227;font-weight:bold");
    return;
  }
  for(let i=0;i<TEX_SLOTS.length;i++){
    const s = TEX_SLOTS[i], t = s.tex, im = t.image;
    const px = im ? ((im.naturalWidth || im.width || (im.canvas && im.canvas.width) || s.size)) : s.size;
    const col = s.src.indexOf("subor") === 0 ? "#7fd67f" : "#c9a227";
    console.log("%c[TEX] " + (s.key + "                ").slice(0, 16) +
      ("" + px + "px").slice(-6) +
      "  repeat " + t.repeat.x.toFixed(3) + "x" + t.repeat.y.toFixed(3) +
      "  aniso " + t.anisotropy + "  " + (t.colorSpace === THREE.SRGBColorSpace ? "sRGB " : "linear") +
      "  mip " + (t.generateMipmaps ? "ano" : "nie") +
      "  <- " + s.src, "color:" + col);
  }
  console.log("%c[TEX] " + TEX_SLOTS.length + " slotov hotovych: " + files + " z disku, " +
    (TEX_SLOTS.length - files) + " proceduralnych · anizotropia " + S.TEX_ANISO +
    "x · POT <= " + ASSET_MAX_PX + " · mipmapy + trilinear",
    "color:#7fd67f;font-weight:bold");
}

export function makeLabel(text, scale){
  const c = document.createElement("canvas");
  // 1024×256 + Arial: pri veľkosti na obrazovke je text ostrý a nepôsobí ako
  // starý pixelový štítok. Predtým 512×128 Courier s obrysom 5 px.
  c.width = 1024; c.height = 256;
  const g = c.getContext("2d");
  // Prázdne pixely sú priesvitné; výplň ani rámik neprekrývajú scénu.
  // Jemný tmavý obrys drží text čitateľný aj na svetlom pozadí.
  const fs = Math.max(40, Math.min(96, Math.floor(1024 / (text.length * 0.60))));
  g.font = "bold " + fs + 'px "Arial Narrow", Arial, sans-serif'; g.textAlign = "center";
  g.lineWidth = 7; g.strokeStyle = "rgba(6,8,12,0.82)"; g.strokeText(text, 512, 170);
  g.fillStyle = "#f2eee4";
  g.fillText(text, 512, 170);
  const t = new THREE.CanvasTexture(c);
  t.colorSpace = THREE.SRGBColorSpace;   // štítky sú farebné, nie lineárne dáta
  const m = new THREE.SpriteMaterial({ map: t, fog: false, transparent: true, depthTest: true, depthWrite: false });
  const sp = new THREE.Sprite(m);
  // 24 m široký štítok bol pri Petrovi cez polovicu obrazovky. GTA IV drží
  // značky malé a diskrétne: základ 3,2 m × 0,8 m, dlhší text sa roztiahne.
  const wf = text.length > 8 ? text.length/8 : 1;
  sp.scale.set(3.2*scale*wf, 0.8*scale, 1);
  S.TEX["lbl_"+text] = t; S.MAT["lbl_"+text] = m;
  return sp;
}

// ---------- MATERIÁLY A GEOMETRIE (raz, zdieľané) ----------

export function buildShared(){
  // B31: AI autá (InstancedMesh) dostávajú takisto zaoblené hmoty — rovnaký
  // bevel ako hráčove auto, telo/kabína si držia presné rozmery (kolízne OBB
  // a matice inštancií sú nedotknuté). Koleso 16→24 zubov hladší okraj pneu.
  const rbox = (w, h, d, r, seg = 3) =>
    new RoundedBoxGeometry(w, h, d, seg, Math.max(0.005, Math.min(r, w / 2 - 0.01, h / 2 - 0.01, d / 2 - 0.01)));
  S.GEO.box   = new THREE.BoxGeometry(1,1,1);
  // Valec 10→16 a kužeľ 8→12 plôch: stĺpy lamp, kmeny v mestských skupinách,
  // pamätník na kruháči a ostrovčeky už nemajú viditeľný hranatý profil.
  S.GEO.cyl   = new THREE.CylinderGeometry(0.5,0.5,1,16);
  S.GEO.cone  = new THREE.ConeGeometry(0.5,1,12);
  S.GEO.body  = rbox(1.8, 0.65, 4.2, 0.14);
  S.GEO.bodyP = S.GEO.body.clone(); // klon LEN pre hráča (deformácia damage, AI zdieľa GEO.body)
  S.GEO.bodyP.userData.base = S.GEO.bodyP.attributes.position.array.slice(); // panenský stav pre reset
  S.GEO.cabin = rbox(1.6, 0.55, 2.0, 0.08, 2);
  S.GEO.wheel = new THREE.CylinderGeometry(0.33, 0.33, 0.25, 28);
  S.GEO.light = new THREE.BoxGeometry(0.42, 0.22, 0.12);
  S.GEO.blob  = new THREE.CircleGeometry(1.2, 24);
  S.GEO.blob.rotateX(-Math.PI/2); // tieňová elipsa naležato

  // VOZOVKA: difúzia + normálová mapa (zrno/trhliny reálne menia smer svetla) +
  // drsnostná mapa (lesklý štrk vs. matné jamky). UV pásu je v METROCH a repeat
  // textúry je 1/4 -> dlažba každé 4 m, teda 512 px / 4 m = 128 px/m. Na dlhej
  // úsečke OSM to znamená, že zrno ostáva rovnaké od začiatku po koniec a vďaka
  // mipmapám + anizotropii sa v diaľke nerozpadá na šedú plochu.
  const roadPBR = { map: S.TEX.asphalt, normalMap: S.TEX.asphaltN, roughnessMap: S.TEX.asphaltR,
                    roughness: 0.92, metalness: 0.0, side: THREE.DoubleSide,
                    polygonOffset: true, polygonOffsetFactor: -2, polygonOffsetUnits: -2 };
  S.MAT.asphalt = new THREE.MeshStandardMaterial(roadPBR);
  // vozovka trasy misie: rovnak\u00fd asfalt, ale silnej\u0161\u00ed depth bias - mestske cesty
  // v\u00f3dy\u0161aj\u00fa pod \u0161irku trasy a musia pod\u011ba\u0165 (samy o sebe by sa zob\u013eovali)
  roadPBR.polygonOffsetFactor = -5; roadPBR.polygonOffsetUnits = -10;
  S.MAT.routeAsphalt = new THREE.MeshStandardMaterial(roadPBR);
  // OPOTREBENIE PRUHU: priehľadný pás gumy v strede pruhu. MeshBasic nemá PBR
  // výpočet (je to len stmavnutie), depthWrite false + polygonOffset ho drží
  // nad vozovkou bez z-fightingu.
  S.MAT.laneWear = new THREE.MeshBasicMaterial({ map: S.TEX.laneWear, transparent: true,
    depthWrite: false, polygonOffset: true, polygonOffsetFactor: -4, polygonOffsetUnits: -8 });
  // ZÁPLATY ASFALTU: rovnaká textúra vozovky, len tmavšia a s väčším biasom.
  S.MAT.roadPatch = new THREE.MeshStandardMaterial({ map: S.TEX.asphalt, color: 0x8c8a86,
    roughness: 0.96, metalness: 0.0, side: THREE.DoubleSide,
    polygonOffset: true, polygonOffsetFactor: -3, polygonOffsetUnits: -6 });
  // VPUST: liatinová mreža (difúzia + jemný kov).
  S.MAT.grate = new THREE.MeshStandardMaterial({ map: S.TEX.grate, color: 0xffffff,
    roughness: 0.72, metalness: 0.42 });
  // nespevnené cesty: tá istá hlina ako 2. vrstva terénu, dlažka 6 m (repeat 1/6)
  // + normálová mapa (kamienky vyčnievajú, kaluže po daždi majú čo prelomiť).
  S.MAT.dirt    = new THREE.MeshStandardMaterial({ map: S.TEX.dirt, normalMap: S.TEX.dirtN, normalScale: new THREE.Vector2(0.8, 0.8), roughnessMap: S.TEX.dirtR, color: 0xffffff, roughness: 1.0, metalness: 0.0, side: THREE.DoubleSide, polygonOffset: true, polygonOffsetFactor: -1, polygonOffsetUnits: -1 });
  // KOĽAJNOVÉ LÔŽKO: štrková dlažba 2,4 m (UV v metroch) + normálová/drsnosť —
  // doteraz to bola jednofarebná plastová šedá.
  S.MAT.ballast = new THREE.MeshStandardMaterial({ map: S.TEX.ballast, normalMap: S.TEX.ballastN, normalScale: new THREE.Vector2(0.9, 0.9), roughnessMap: S.TEX.ballastR, color: 0xbdb9b4, roughness: 0.92, metalness: 0.0, side: THREE.DoubleSide, polygonOffset: true, polygonOffsetFactor: -1, polygonOffsetUnits: -1 });
  S.MAT.park    = new THREE.MeshStandardMaterial({ map: S.TEX.parkGrass, normalMap: S.TEX.parkGrassN, normalScale: new THREE.Vector2(0.45, 0.45), color: 0xffffff, vertexColors: true, roughness: 0.95, metalness: 0.0,
                     polygonOffset: true, polygonOffsetFactor: -3, polygonOffsetUnits: -3 });
  // TERÉN = DVE VRSTVY, nie jedna dlažba. Tráva (map) a hlina (tDirt) sa miešajú
  // podľa aBlend z výšky/sklonu/poľa, každá v INOM meradle a pod INÝM uhlom
  // (34°) - dve periodicité sa nedajú spoĺať do jednej viditeľnej mriežky.
  // repeat trávnika je 1 dlažba / ~32 m (odvodené v buildTextures z bbox mapy).
  S.MAT.ground  = new THREE.MeshStandardMaterial({ map: S.TEX.grass, normalMap: S.TEX.terrainN, normalScale: new THREE.Vector2(0.7, 0.7), roughnessMap: S.TEX.grassR, roughness: 1.0, metalness: 0.0, vertexColors: true, dithering: true });
  // DETAIL FADE PODĽA SKUTOČNEJ MINIFIKÁCIE. Pri pohľade nízko po zemi alebo
  // z výšky pokrýva jeden pixel v hĺbke aj desiatky metrov terénu, ale naprieč
  // len desiatky centimetrov. Akákoľkova 2D textúra sa tak vertikálne spriemeruje,
  // ale horizontálne nie - a vzniknú vodorovné pruhy (moiré medzi textúrou a
  // mriežkou pixelov, preto sa menia s rozlíšením aj výškou kamery). Vzdialenosť
  // sama o sebe nestačí, lebo rovnaká diaľka pri inom uhle minifikuje inak -
  // preto sa meria priamo stopa pixelu v metroch cez derivácie view pozície.
  // Keď pixel presiahne ~2 texely mapy, detail sa stiahne na STREDNÚ hodnotu
  // (nie na bielu - MAT.ground nemá color a vertex farby sú >1, takže fade na
  // bielu by diaľku prepálil do biela) a zostanú hladké vertex farby.
  // GROUND_DIRT_XF = (scale.xy, offset.xy) pre ručný odber druhej vrstvy; tento
  // texture2D() je MIMO repeatu textúry (ten patrí povrchu nespevnených ciest).
  const GROUND_DIRT_XF = new THREE.Vector4(1.55, 1.55, 0.3137, 0.6741);
  const GROUND_AVERAGE = new THREE.Vector3(0.075, 0.088, 0.049);
  S.MAT.ground.onBeforeCompile = function(sh){
    sh.uniforms.tDirt = { value: S.TEX.dirt };
    sh.uniforms.tDirtX = { value: GROUND_DIRT_XF };
    sh.uniforms.uSnow = S.UNI.snow;
    sh.vertexShader = sh.vertexShader
      .replace("#include <common>", "#include <common>\nattribute float aBlend;\nvarying float vBlend;")
      .replace("#include <begin_vertex>", "#include <begin_vertex>\nvBlend = aBlend;");
    sh.fragmentShader = sh.fragmentShader
      .replace("#include <common>",
        "#include <common>\nuniform sampler2D tDirt;\nuniform vec4 tDirtX;\nuniform float uSnow;\nvarying float vBlend;")
      .replace("#include <map_fragment>",
        // Difúzia, normálová mapa aj per-vertex atribúty (farba, zmes hliny)
        // tlmia detail pri rovnakej minifikácii.
        "  float wpix = length(dFdx(vViewPosition)) + length(dFdy(vViewPosition));\n" +
        "  float gDetailFade = 1.0 - smoothstep(0.30, 1.20, wpix);\n" +
        // mat2 je v GLSL stĺpcovo: toto je rotácia o ~34° (det = 1, teda bez zmeny mierky)
        "  vec2 guvD = mat2(0.8253, -0.5646, 0.5646, 0.8253) * vMapUv * tDirtX.xy + tDirtX.zw;\n" +
        "#include <map_fragment>\n" +
        "  vec3 gDirt = texture2D(tDirt, guvD).rgb;\n" +
        // hrana prelínania sa necha riadiť z vlastnej mapy trávnika (zelený
        // kanál), inak by bola každá fliaha geometrický ostrý obdĺžnik 20 m
        "  float gblend = clamp(vBlend + (sampledDiffuseColor.g - 0.5)*0.85, 0.0, 1.0) * gDetailFade;\n" +
        "  vec3 gtex = mix(sampledDiffuseColor.rgb, gDirt, gblend);\n" +
        // vColor a vBlend sú per-vertex šum s vlnovou dĺžkou 50–77 m (2,8–4,4
        // bunky mriežky, pod Nyquistom) — pri pohľade nízko po zemi ich riadky
        // zaliasujú do pravidelných vodorovných pruhov ("scan lines"). Idú
        // preto do toho istého fade ako textúra: zmes sa v diaľke chátra na
        // holý trávnik a farba na priemer, čo je hladšie ako každý striedavý riadok.
        "  gtex *= vColor;\n" +
        "  gtex = mix(vec3(" + GROUND_AVERAGE.x.toFixed(4) + ", " + GROUND_AVERAGE.y.toFixed(4) +
        ", " + GROUND_AVERAGE.z.toFixed(4) + "), gtex, gDetailFade);\n" +
        // ZIMNÁ POKRÝVKA: terén (tráva aj hlina) sa stiahne k snehovej bielosivej.
        // Až po vColor a po fade na priemer, inak by zelený vertex tint sneh
        // prenásobil späť do zelena. Vozovky/chodníky majú vlastné materiály.
        "  gtex = mix(gtex, vec3(0.895, 0.925, 0.960), uSnow);\n" +
        "  diffuseColor.rgb = gtex;")
      // vColor sa aplikuje ručne vyššie (fade na priemer predpokladá vColor≈1
      // v strednej hodnote), takže štandardný color_fragment by násobenie zdvojil.
      .replace("#include <color_fragment>", "")
      .replace("#include <normal_fragment_maps>",
        // Pri diaľke miešaj normálovú mapu späť na geometrickú normálu terénu.
        "  vec3 gGeomNormal = normal;\n" +
        "#include <normal_fragment_maps>\n" +
        "  normal = normalize(mix(gGeomNormal, normal, gDetailFade));");
  };
  S.MAT.ground.customProgramCacheKey = function(){ return "ground-grass-dirt-fade"; };
  // ---- Čisté PBR fasády podľa kategórie budov (multi-material setup) ----
  // Kat. A - RODINNÉ DOMY: teplé pastelové omietky (tint cez vertexColors), roughness 0.85.
  S.MAT.houseWall = new THREE.MeshStandardMaterial({ map: S.TEX.winGrid, roughnessMap: S.TEX.winRough, normalMap: S.TEX.winNormal, normalScale: new THREE.Vector2(0.55, 0.55), roughness: 0.85, metalness: 0.0, vertexColors: true });
  // Kat. B - PANELÁKY: slovenské odtiene + okenná mriežka s balkónmi + jemný odlesk skiel.
  S.MAT.panelWall = new THREE.MeshStandardMaterial({ map: S.TEX.winGrid, roughnessMap: S.TEX.winRough, normalMap: S.TEX.winNormal, normalScale: new THREE.Vector2(0.55, 0.55), roughness: 0.9, metalness: 0.0, vertexColors: true });
  // Kat. C - PRIEMYSEL/OBCHODY: svetlosivý vlnitý plech + betón (#a0a8b0), plochá strecha.
  // Plnohodnotné PBR plechu: rebríky v normálovej mape, hrdza drsnejšia —
  // doteraz to bola natretá plastová doska (roughnessMap chýbala úplne).
  S.MAT.indWall = new THREE.MeshStandardMaterial({ map: S.TEX.sheet, normalMap: S.TEX.sheetN, normalScale: new THREE.Vector2(1.1, 1.1), roughnessMap: S.TEX.sheetR, color: 0xa0a8b0, roughness: 0.78, metalness: 0.10, vertexColors: true });
  // Kat. D - HISTORICKÉ: kameň/omietka (#d9cebe cez tint), zvýraznené kontúry (plný jas mapy).
  S.MAT.histWall = new THREE.MeshStandardMaterial({ map: S.TEX.winGrid, roughnessMap: S.TEX.winRough, normalMap: S.TEX.winNormal, normalScale: new THREE.Vector2(0.7, 0.7), roughness: 0.9, metalness: 0.0, vertexColors: true });
  // Strechy: šikmá terakotová škridla (difúzia + normálová + drsnosť, 2,4 m
  // dlažba, UV sú v metriach×0.125) vs. plochá štrková/asfaltová. BumpMap je
  // ZRUŠENÁ — normálová mapa dá presný stín v škárach a na valcoch doštičiek.
  S.MAT.pitchedRoof = new THREE.MeshStandardMaterial({ color: 0xffffff,
    map: S.TEX.roofTile, normalMap: S.TEX.roofTileN, normalScale: new THREE.Vector2(0.8, 0.8),
    roughnessMap: S.TEX.roofTileR, roughness: 1.0, metalness: 0.0, vertexColors: true });
  S.MAT.flatRoof = new THREE.MeshStandardMaterial({ map: S.TEX.gravel, normalMap: S.TEX.gravelN, normalScale: new THREE.Vector2(0.8, 0.8), roughnessMap: S.TEX.gravelR, roughness: 0.95, metalness: 0.0, vertexColors: true });
  // Spätné aliasy (kód mimo buildBuildings ich nepoužíva, buildBuildings ide na nové maty).
  S.MAT.facade  = S.MAT.panelWall;
  S.MAT.facade2 = new THREE.MeshStandardMaterial({ map: S.TEX.winGrid, normalMap: S.TEX.winNormal, normalScale: new THREE.Vector2(0.55, 0.55), roughnessMap: S.TEX.winRough, color: 0xe6d9c2, roughness: 0.85, metalness: 0.0 });
  S.MAT.facade3 = new THREE.MeshStandardMaterial({ map: S.TEX.winGrid, normalMap: S.TEX.winNormal, normalScale: new THREE.Vector2(0.55, 0.55), roughnessMap: S.TEX.winRough, color: 0xc9d2d8, roughness: 0.9, metalness: 0.05 });
  S.MAT.concrete= new THREE.MeshStandardMaterial({ map: S.TEX.concrete, normalMap: S.TEX.concreteN, normalScale: new THREE.Vector2(0.5, 0.5), roughnessMap: S.TEX.concreteR, color: 0xffffff, roughness: 1.0, metalness: 0.0 });
  S.MAT.chimneyBrick = new THREE.MeshStandardMaterial({ map: S.TEX.brick, normalMap: S.TEX.brickN, normalScale: new THREE.Vector2(0.85, 0.85), roughnessMap: S.TEX.brickR, color: 0xffffff, roughness: 1.0, metalness: 0.0 }); // tehlový komín
  S.MAT.chimneyConcrete = new THREE.MeshStandardMaterial({ map: S.TEX.concrete, normalMap: S.TEX.concreteN, normalScale: new THREE.Vector2(0.5, 0.5), roughnessMap: S.TEX.concreteR, color: 0xd6dade, roughness: 1.0, metalness: 0.0 }); // betónový komín
  S.MAT.chimneyDark = new THREE.MeshStandardMaterial({ color: 0x2a2320, roughness: 0.95, metalness: 0.0 }); // ústa komína
  S.MAT.bridge  = new THREE.MeshStandardMaterial({ map: S.TEX.bridge, color: 0x2a2b2e, roughness: 0.97, metalness: 0.0, side: THREE.DoubleSide, polygonOffset: true, polygonOffsetFactor: -1, polygonOffsetUnits: -1 });
  S.MAT.dark    = new THREE.MeshStandardMaterial({ color: 0x1c1c20, roughness: 0.84, metalness: 0.10 });
  S.MAT.glass   = new THREE.MeshStandardMaterial({ color: 0x0d1620, roughness: 0.30, metalness: 0.10, envMapIntensity: 0.55 });
  // Zapustené okenné tabule budov: rané GTA má okná ako tmavú maľbu, nie
  // zrkadlo. Physical/clearcoat vrstva je preč, odlesk drží len nízka drsnosť.
  S.MAT.buildingGlass = new THREE.MeshStandardMaterial({ color: 0x4a6373, vertexColors: true,
    roughness: 0.36, metalness: 0.06, envMapIntensity: 0.55 });
  S.MAT.roof    = S.MAT.pitchedRoof; // alias: všetky strechy cez pitched/flat maty
  S.MAT.facadeInd = S.MAT.indWall; // alias: priemyselné steny cez vlnitý plech
  // Biele značenie: štandardný materiál namiesto MeshBasic — inak čiara v noci
  // svieti, ignoruje hmlu, tiene aj mokrosť. Emisívny nádych drží viditeľnosť.
  // Vyblednutá vápenná biela, aká zostane po zime — nie čistá 255.
  // vertexColors: vápenné značenie je ošúchané — každá čiarka/dlaždica dostane
  // vlastný odtieň (buildRoadDetails), takže čiara nie je jednoliata biela.
  S.MAT.white   = new THREE.MeshStandardMaterial({ color: 0xc9c8bd, roughness: 0.92, metalness: 0.0, emissive: 0x0a0a08,
    vertexColors: true, side: THREE.DoubleSide, polygonOffset: true, polygonOffsetFactor: -1, polygonOffsetUnits: -1 });
  S.MAT.rail    = new THREE.MeshStandardMaterial({ color: 0x2f5d8a, roughness: 0.70, metalness: 0.08, side: THREE.DoubleSide }); // mostná modrá, vyblednutá
  // CHODNÍKY: dláždenie (betónové kocky, dlažba 2,4 m — UV pásu je v metroch,
  // takže repeat 1/2,4 drží meradlo na moste aj na uliciach). Bridge sidewalks
  // na moste použitie ten istý materiál — dlažba na moste bude jemne dlažbová.
  // vertexColors: špina pri budovách a pri obrubníku je zapečená do vrcholov
  // (žiadny druhý priechod ani ďalší draw call). buildStrip preto každú
  // geometriu s týmto materiálom vybaví bielym color atribútom.
  S.MAT.sidewalk = new THREE.MeshStandardMaterial({ map: S.TEX.pave,
    normalMap: S.TEX.paveN, normalScale: new THREE.Vector2(0.7, 0.7),
    roughnessMap: S.TEX.paveR, roughness: 1.0, metalness: 0.0, vertexColors: true,
    side: THREE.DoubleSide, polygonOffset: true, polygonOffsetFactor: -1, polygonOffsetUnits: -1 });
  // KERNÁČE (obrubníky): široké pohľadové plechy kotvené na vozovke, kmenha
  // komory +0,28 m nad terén — difúzia z betónu, normála zvýšená rytím,
  // drsnosť rakochná.
  S.MAT.curb = new THREE.MeshStandardMaterial({ map: S.TEX.concrete,
    normalMap: S.TEX.concreteN, normalScale: new THREE.Vector2(0.5, 0.5),
    roughnessMap: S.TEX.concreteR, color: 0xcfccc4, roughness: 1.0, metalness: 0.0,
    side: THREE.DoubleSide });
  // KERNÁČ z žuly: rovnaký betón ako obrubník mosta, ale s vertex farbami —
  // horná doska svetlá, čelná stena k vozovke tmavšia (mokrý kameň), vnútorná
  // stredná. Vlastný klon, aby mostová rímsa a kruháčový prstenec ostali bez
  // color atribútu (materiál s vertexColors na geometrii bez neho = čierna).
  S.MAT.curbGranite = S.MAT.curb.clone();
  S.MAT.curbGranite.vertexColors = true;
  // TRIMY budov: rímsy/partáče/štíty/komíny/ventily — svetlá omietka s UV v
  // metriach×0.125 (dlažba 4 m), tint = farba stien danej budovy.
  S.MAT.trim = new THREE.MeshStandardMaterial({ map: S.TEX.trim,
    normalMap: S.TEX.trimN, normalScale: new THREE.Vector2(0.7, 0.7),
    roughnessMap: S.TEX.trimR, vertexColors: true, roughness: 0.87, metalness: 0.0 });
  // TRÁVNATKO: alfa kartičky (alphaTest, bez transparent — strih zostáva
  // hlboko-ostý a do depth píše bez rizika hádok s triedením).
  S.MAT.tuft = new THREE.MeshStandardMaterial({ map: S.TEX.tuft, alphaTest: 0.5, side: THREE.DoubleSide, roughness: 0.95, metalness: 0.0 });
  S.MAT.cycle   = new THREE.MeshStandardMaterial({ color: 0xa02828, roughness: 0.9, metalness: 0.0, side: THREE.DoubleSide, polygonOffset: true, polygonOffsetFactor: -1, polygonOffsetUnits: -1 });
  S.MAT.pillar  = new THREE.MeshStandardMaterial({ map: S.TEX.concrete, normalMap: S.TEX.concreteN, normalScale: new THREE.Vector2(0.45, 0.45), roughnessMap: S.TEX.concreteR, color: 0xa8adb2, roughness: 1.0, metalness: 0.0 });
  // OSTROVČEK KRUHÁČA: trávniková dlažba (UV sveta m/16) + vertex farby —
  // doteraz jednofarebný plastový tanier. Geometriu mení roads.js (planárne UV).
  S.MAT.island  = new THREE.MeshStandardMaterial({ map: S.TEX.parkGrass, normalMap: S.TEX.parkGrassN, normalScale: new THREE.Vector2(0.45, 0.45), color: 0xffffff, vertexColors: true, roughness: 0.9, metalness: 0.0 });
  S.MAT.trunk   = new THREE.MeshStandardMaterial({ map: S.TEX.wood, normalMap: S.TEX.woodN, normalScale: new THREE.Vector2(0.5, 0.5), color: 0xc8b49c, roughness: 0.96, metalness: 0.0 });
  S.MAT.leaf    = new THREE.MeshStandardMaterial({ color: 0x3d5231, roughness: 0.9, metalness: 0.0 });
  S.MAT.leafDark = new THREE.MeshStandardMaterial({ color: 0x2d5022, roughness: 0.95, metalness: 0.0 });
  S.MAT.pole    = new THREE.MeshStandardMaterial({ color: 0x2c2c30, roughness: 0.74, metalness: 0.08 });
  // Sódiová výbojka: teplé jantárové svetlo (GTA IV) namiesto bielej žiarivky.
  S.MAT.lampOn  = new THREE.MeshBasicMaterial({ color: 0xffaa44 });
  S.MAT.head    = new THREE.MeshBasicMaterial({ color: 0xfff2c0 });
  S.MAT.brakeOn = new THREE.MeshBasicMaterial({ color: 0xff1a1a });
  S.MAT.brakeOff= new THREE.MeshBasicMaterial({ color: 0x550a0a });
  S.MAT.escape  = new THREE.MeshBasicMaterial({ color: 0x39ff6a, side: THREE.DoubleSide, polygonOffset: true, polygonOffsetFactor: -1, polygonOffsetUnits: -1 });
  S.MAT.blob    = new THREE.MeshBasicMaterial({ color: 0x000000, transparent:true, opacity:0.35, depthWrite:false });
  // blob je zdieľaný chodcami, AI autami AJ hráčovým autom — disposeCarMesh()
  // pri výmene auta v garáži prechádza deťmi hráčovho meshu a nesmie ho zabiť.
  S.MAT.blob.userData.shared = true;
  S.MAT.playerCar = new THREE.MeshStandardMaterial({ color: 0xd42a1e, roughness: 0.24, metalness: 0.55, envMapIntensity: 1.3, clearcoat: 1.0, clearcoatRoughness: 0.05 }); // exkluzívna červená hráča
  S.MAT.chrome = new THREE.MeshStandardMaterial({ color: 0xc8ccd2, roughness: 0.15, metalness: 0.96, envMapIntensity: 1.3 }); // lišty + puklice
  S.MAT.tail = new THREE.MeshStandardMaterial({ color: 0x7a0f0f, roughness: 0.4, metalness: 0.2 }); // kryty zadných svetiel
  S.MAT.plate = new THREE.MeshStandardMaterial({ map: S.TEX.plate, color: 0xffffff, roughness: 0.6, metalness: 0.0 }); // EČV
  S.MAT.plate.userData.shared = true;   // obe autá hráča (garáž) ju zdieľajú
  // ---------- MOBILIÁR A DROBNOSTI (src/world/props.js) ----------
  // Päť košov podľa triedy POVRCHU. Farba je vo vertex colors (každý prop má
  // vlastný odtieň), spoločný je len typ povrchu — a ten určuje, ako sa
  // povrch lesní: kov je lesklý, omietka matná, drevo drsné, listie mäkké.
  S.MAT.propMetal = new THREE.MeshStandardMaterial({ color: 0xffffff, vertexColors: true, roughness: 0.72, metalness: 0.08, envMapIntensity: 0.32 });
  S.MAT.propMatte = new THREE.MeshStandardMaterial({ color: 0xffffff, vertexColors: true, roughness: 0.93, metalness: 0.00, envMapIntensity: 0.25 });
  S.MAT.propWood  = new THREE.MeshStandardMaterial({ map: S.TEX.wood, normalMap: S.TEX.woodN, normalScale: new THREE.Vector2(0.5, 0.5), color: 0xffffff, vertexColors: true, roughness: 0.94, metalness: 0.00, envMapIntensity: 0.22 });
  S.MAT.propLeaf  = new THREE.MeshStandardMaterial({ color: 0xffffff, vertexColors: true, roughness: 0.94, metalness: 0.00, envMapIntensity: 0.22 });
  S.MAT.propGlass = new THREE.MeshStandardMaterial({ color: 0xffffff, vertexColors: true, roughness: 0.32, metalness: 0.05, envMapIntensity: 0.65 });
  S.MAT.propGlow  = new THREE.MeshBasicMaterial({ color: 0xffffff, vertexColors: true });
  // Dopravné značky: jeden atlas, alphaTest vyreže tvar (kruh/trojuholník/
  // osemuholník). Všetky tabule sveta sú JEDEN mergnutý mesh (props.js).
  S.MAT.signFace = new THREE.MeshStandardMaterial({ map: S.TEX.signAtlas,
    alphaTest: 0.45, side: THREE.DoubleSide, roughness: 0.80, metalness: 0.05 });
  // ---------- GTA SA DEKALTY ----------
  // tire mark — tmavá spálená guma (transparent, alphaTest, bez env mapy).
  // Textúra je svetlá maska; color ju stmaví na škvrnu, nie na biely pás.
  S.MAT.tireMark = new THREE.MeshStandardMaterial({ map: S.TEX.tireMark, color: 0x2a2824,
    transparent: true, alphaTest: 0.25, depthWrite: false, side: THREE.DoubleSide,
    roughness: 0.88, metalness: 0.0, envMapIntensity: 0.20 });
  // crosswalk — vyblednutá vápenná biela (viditeľné štrajky po ulice)
  S.MAT.crosswalk = new THREE.MeshStandardMaterial({ map: S.TEX.crosswalk, color: 0xd6d2c4,
    alphaTest: 0.5, side: THREE.DoubleSide, roughness: 0.93, metalness: 0.0 });
  // shrubs — sprite kvetináčov a trstin
  S.MAT.shrubs = new THREE.MeshStandardMaterial({ map: S.TEX.shrubs, alphaTest: 0.40,
    side: THREE.DoubleSide, roughness: 0.92, metalness: 0.0, color: 0x5da24a });
  const palette = [0xb03030, 0x2b5aa0, 0xc7c7c7, 0x303035, 0xc07a20, 0x3f7a3f, 0x7a7a8a, 0xd42a1e];
  for(let i=0;i<palette.length;i++){ S.CAR_COLORS.push(new THREE.Color(palette[i])); }
}
