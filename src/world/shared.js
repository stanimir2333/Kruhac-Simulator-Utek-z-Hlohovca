// src/world/shared.js — STAGE-1 migration bridge (verbatim state z monolitu).
// Každá vlastnosť S.* zodpovedá jednej top-level `let/const` z monolitu
// (git HEAD:index.html; poradie = pôvodné; OSM_DATA → S.osm, scene → S.scene).
// Nový kód má čítať S.*, ale STAVU ubúdať: cieľom je S. postupne rozpustiť do modulov.
import * as THREE from 'three';

export const S = {
  osm: null,   // public/data/mapData.json (nastavuje main.js pred build*)
  scene: null, // THREE.Scene (nastavuje main.js pred build*)
  ROAD_HW: 3.5, // <- legacy @2933
  groundHoleOK: true, // <- legacy @2938
  TER_SEG: 512, // <- legacy @2963; 512: mriežka 513×513 (bunka ~10 m) — 4× viac poly terénu, DEM sedí 1:1 (build_dem.py --px 513)
  TER_CELL: 20, // <- legacy @2966 (dopočítava computeBounds())
  TER_FBM_F: 1/498, // <- legacy @2966
  TER_DET_F: 1/166, // <- legacy @2966
  DECK_Y: 0.16, // <- legacy @2968
  RAMP_LEN: 55, // <- legacy @2969
  CASTLE_X: -1810, // <- legacy @2973
  CASTLE_Z: -140, // <- legacy @2973
  ELE_DATUM: 130.2, // <- legacy @2974
  URBAN_X: -1759, // <- legacy @2976
  URBAN_Z: 483, // <- legacy @2976
  URBAN_R: 760, // <- legacy @2976
  ROUTE_SUB: null, // <- legacy @3033
  WGRID: { cs:0, nx:0, nz:0, head:null, next:null }, // <- legacy @3041
  WPT: { x:null, z:null, hw:null, big:null }, // <- legacy @3043
  meshGrid: null, // <- legacy @3492
  meshReady: false, // <- legacy @3492
  terrMinY: 0, // <- legacy @3493
  terrMaxY: 60, // <- legacy @3493
  terrainMesh: null, // <- legacy @3608
  SUN_OFF: { x:170, y:120, z:-95 }, // <- legacy @3637
  IS_MOBILE: (typeof window !== "undefined" && typeof window.matchMedia === "function") && window.matchMedia("(pointer: coarse)").matches, // <- legacy @3762
  LABEL_MAX: 40, // <- legacy @3779 (hodnota sa dopočíta nižšie — S nesmie čítať samo seba v literáli!)
  // GTA IV paleta: obloha je menej sýta a viac došeda, horizont nie je
  // vypálený do biela. Hmla má rovnaký chladný nádych, inak diaľka svieti.
  SKY_ZENITH: 0x2e639a, // hlbšia modrá nad hlavou
  SKY_HORIZON: 0xb4c6d6, // chladný opar na obzore
  SKY_FOG: 0xb2c3d2, // hmla zladená s horizontom
  SKY_SUN: 0xfff0d8, // teplé denné slnko
  _v1: new THREE.Vector3(), // <- legacy @3832
  _hWrap: { v: 0 }, // <- legacy @3837
  GEO: {}, // <- legacy @3843
  MAT: {}, // <- legacy @3844
  TEX: {}, // <- legacy @3845
  DYN_GEO: [], // <- legacy @3846
  // Zdieľané uniformy pre vlastné shadery. `time` poháňa vietor v korunách
  // (src/world/nature.js), `wet` mokrosť povrchov (src/world/surface.js —
  // kaluže na asfalte). Obidve sa aktualizujú raz za snímok, nie raz za
  // materiál ani za inštanciu.
  // Sneh je opt-in (cheat ZIMA): Hlohovec sa nehrá v mrazivej bielej planine.
  // Materiály čítajú tento uniform naživo, takže prepnutie je okamžité.
  UNI: { time: { value: 0 }, wet: { value: 0 }, snow: { value: 0 } },
  ROUTE_N: 1600, // <- legacy @3855
  routeX: null, // <- legacy @3856 (alokuje sa nižšie — S nesmie čítať S.ROUTE_N v literáli!)
  routeZ: null, // <- legacy @3857
  routeH: null, // <- legacy @3858
  routeLen: 1, // <- legacy @3859
  bridgeS0: 0, // <- legacy @3861
  bridgeS1: 0, // <- legacy @3861
  bridgeLen: 362, // <- legacy @3861
  roundS: [], // <- legacy @3862
  streetS: [], // <- legacy @3863
  TEX_ANISO: 4, // <- legacy @4114
  GB: { x0:0, z0:0, x1:0, z1:0 }, // <- legacy @5094
  
  townRoads: [], // <- legacy @5494
  BGRID: { cs:12, nx:0, nz:0, head:null, next:null, nid:null, nn:0 }, // <- legacy @5876 + nid pre široké bunky
  BX: { x:null, z:null, hw:null, hl:null, rot:null, by:null, bh:null, n:0 }, // <- legacy @5877
  BF: { p:null, o:null, n:null }, // <- legacy @5878
  CHUNKS: [], // <- legacy @5952
  // Street View Hlohovec 4/2025: korunky sú tmavšie, smerom k olivovej —
  // jasne svetlozelená „hračkova" zelená v mape neexistuje.
  VEG_GREENS: [0x4e8a41, 0x3f7a3a, 0x356a38, 0x2a4e24], // <- legacy @6438
  VEG_OLIVE: [0x61703a, 0x526034, 0x6f7f42], // <- legacy @6439
  VEG_BIRCH: [0x7fa848, 0x6f9a40, 0x8ab253], // breza: svetlejšia žltozelená korunka
  VEGW: { map:null }, // <- legacy @6440
  // POLOHY LISTNATÝCH STROMOV (src/world/nature.js) — zoznam objektov {x,y,z,s,sy}.
  // Z neho čerpá padajúce listy (src/world/leaves.js): nájsť strom v okolí
  // kamery a odpustiť z jeho koruny nový list. Priebojný stav, nie konfigurácia.
  VEG_TREES: [],
  DYN_IM: [], // <- legacy @6694
  CAR_COLORS: [], // <- legacy @6698
  BLOOM: {
      ready:false, mode:1, strength:0.28, radius:0.4, threshold:0.92, scale:0, lowRes:false,
      finalComp:null, bloomPass:null, mixPass:null, occMat:null,
      srcRT:null, tex:null, list:[], occ:[], lampMesh:null, badT:0, fxaaPass:null, aaSticky:false,
      _size:new THREE.Vector2(), _cc:new THREE.Color()
    }, // <- legacy @7476
};

// ---------- RASPBERRY REŽIM (nízky výkon; číta sa TU, nie v settings.js) ----------
// shared.js sa vyhodnocuje skôr ako ui/settings.js aj ako ťažké moduly
// (textúry/vegetácia/doprava vedia svoje počty ako konstanty pri importe), takže
// vlajku si musí prečítať sám z rovnakého kľúča úložiska ('kruhac-set', pole ras).
// Plný efekt má až po obnovení stránky — svet sa stavia len raz pri boote.
// LOW_END = dotyk OR raspberry: jednotné hradlo pre počty, hustotu a veľkosti
// textúr. NEdotká sa dotykových ovládacích prvkov (tie ostávajú len na IS_MOBILE).
let _ras = false;
try {
  const _st = JSON.parse(localStorage.getItem('kruhac-set') || 'null');
  _ras = !!(_st && _st.ras === 1);
} catch (_e) { /* noop: súkromný režim bez localStorage */ }
S.RASPBERRY = _ras;
S.LOW_END = S.IS_MOBILE || _ras;

// Odvodené hodnoty AŽ po literáli (vnútri literálu by S čítalo samo seba = TDZ!).
S.LABEL_MAX = S.LOW_END ? 10 : 40;
S.routeX = new Float32Array(S.ROUTE_N + 1);
S.routeZ = new Float32Array(S.ROUTE_N + 1);
S.routeH = new Float32Array(S.ROUTE_N + 1);
