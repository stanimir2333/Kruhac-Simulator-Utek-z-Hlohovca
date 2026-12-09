// src/world/snow.js — PADAJÚCI SNEH okolo kamery.
//
// Jeden THREE.Points s vlastnou časticovou textúrou. Častice žijú v kváde
// okolo kamery a keď z neho vypadnú (dole alebo do strany), obalia sa na
// opačnú stranu — sneh je tak vždy okolo hráča bez toho, aby sa simuloval
// celý svet. Náklady sú úmerné počtu vločiek, nie veľkosti mapy.
import * as THREE from 'three';
import { S } from './shared.js';

const RAD = 62;        // polomer kvádra okolo kamery (m)
const TOP = 34;        // ako vysoko nad kamerou vločky vznikajú
const BOT = 12;        // pod kamerou sa recyklujú
const FALL = 2.1;      // základná rýchlosť pádu (m/s)

let points = null;
let sceneRef = null;
let n = 0;
let px, py, pz, spd, ph;
let seed = 20261224;
let inited = false;

// ---------- SNEHOVÁ POKRÝVKA NA ZELENI ----------
// Shader patch pre materiály vegetácie: plochy otočené hore dostanú bielu
// čiapočku, spodné strany zostanú zelené. `mode`:
//   'normal' — 3D koruny/kry (sneh drží na hornej strane normál)
//   'card'   — alfa karty trávy/záhonov (rovina nemá hornú normálu, použije sa uv.y)
// `amount` 0..1 je hrúbka pokrývky; `uSnow` je zdieľaný S.UNI.snow, takže celá
// hra vie pokrývku zoslabiť jednou hodnotou (napr. budúce ročné obdobia).
const SNOW_NOISE = [
  'float snHash(vec2 p){ return fract(sin(dot(p, vec2(127.1, 311.7))) * 43758.5453123); }',
  'float snNoise(vec2 p){',
  '  vec2 i = floor(p), f = fract(p);',
  '  vec2 u = f*f*(3.0-2.0*f);',
  '  return mix(mix(snHash(i), snHash(i+vec2(1.0,0.0)), u.x),',
  '             mix(snHash(i+vec2(0.0,1.0)), snHash(i+vec2(1.0,1.0)), u.x), u.y);',
  '}',
].join('\n');

export function applySnowCover(mat, amount, mode){
  if(!mat || mat.userData.snowCover) return;
  mat.userData.snowCover = true;
  mode = mode || 'normal';
  const amt = Math.max(0, Math.min(1, amount));
  const card = mode === 'card';
  // karty majú rovinnú normálu, takže sneh určuje výška v UV (0 = päta, 1 = špička)
  const lo = (card ? 0.10 : -0.10).toFixed(2);
  const hi = (card ? 0.70 : 0.55).toFixed(2);
  const prev = mat.onBeforeCompile;
  // Defaultná implementácia vracia celý zdroj onBeforeCompile — to by narástlo
  // do megabajtového cache key. Vezmeme len skutočne vlastný kľúč (windSway).
  const prevKey = mat.customProgramCacheKey !== THREE.Material.prototype.customProgramCacheKey
    ? mat.customProgramCacheKey : null;
  mat.onBeforeCompile = function(sh, renderer){
    if(prev) prev.call(mat, sh, renderer);
    sh.uniforms.uSnow = S.UNI.snow;
    // Maska sa počíta na vrcholoch (nie na pixeloch): koruny sú low-poly, takže
    // je to nerozoznateľné a ušetrí 8× sin() na každý pixel 34 000 záhonov.
    sh.vertexShader = sh.vertexShader
      .replace('#include <common>',
        '#include <common>\nuniform float uSnow;\nvarying float vSnowMask;\n' + SNOW_NOISE)
      .replace('#include <begin_vertex>', [
        '#include <begin_vertex>',
        '#ifdef USE_INSTANCING',
        '  vec3 snWorld = (modelMatrix * instanceMatrix * vec4(transformed, 1.0)).xyz;',
        '  vec3 snNrm = normalize(mat3(instanceMatrix) * objectNormal);',
        '#else',
        '  vec3 snWorld = (modelMatrix * vec4(transformed, 1.0)).xyz;',
        '  vec3 snNrm = normalize(mat3(modelMatrix) * objectNormal);',
        '#endif',
        card ? '  float snUp = uv.y;' : '  float snUp = clamp(snNrm.y, 0.0, 1.0);',
        // nízke frekvencie: veľké fľaky snehu, ktoré nekmitujú v diaľke
        '  float snN = snNoise(snWorld.xz * 0.35 + snWorld.y * 0.21) * 0.65',
        '            + snNoise(snWorld.xz * 1.15 + snWorld.y * 0.63) * 0.35;',
        // prah: aj mierne hore otočené plochy chytia poprašok, dolu otočené
        // (spodok koruny) zostanú zelené; šum robí nepravidelné fľaky.
        '  vSnowMask = smoothstep(' + lo + ', ' + hi + ', snUp * (0.62 + 0.68 * snN)) * ' +
          amt.toFixed(3) + ';',
      ].join('\n'));
    sh.fragmentShader = sh.fragmentShader
      .replace('#include <common>',
        '#include <common>\nuniform float uSnow;\nvarying float vSnowMask;')
      .replace('#include <color_fragment>', [
        '#include <color_fragment>',
        '  diffuseColor.rgb = mix(diffuseColor.rgb, vec3(0.925, 0.947, 0.980),',
        '    clamp(vSnowMask * uSnow, 0.0, 1.0));',
      ].join('\n'));
  };
  mat.customProgramCacheKey = function(){
    return 'snow-' + mode + '-' + amt.toFixed(2) + (prevKey ? '-' + prevKey.call(mat) : '');
  };
}

function rnd() {
  seed = (Math.imul(seed, 1103515245) + 12345) & 0x7fffffff;
  return seed / 0x7fffffff;
}

// Mäkká guľová vločka: biely stred, priehľadný okraj.
function flakeTexture() {
  const c = document.createElement('canvas');
  c.width = c.height = 32;
  const g = c.getContext('2d');
  const grd = g.createRadialGradient(16, 16, 1, 16, 16, 15);
  grd.addColorStop(0, 'rgba(255,255,255,1)');
  grd.addColorStop(0.55, 'rgba(245,250,255,0.75)');
  grd.addColorStop(1, 'rgba(255,255,255,0)');
  g.fillStyle = grd;
  g.fillRect(0, 0, 32, 32);
  const t = new THREE.CanvasTexture(c);
  t.colorSpace = THREE.SRGBColorSpace;
  return t;
}

function ensurePoints(scene) {
  if (points) return;
  sceneRef = scene || sceneRef;
  if (!sceneRef) return;
  scene = sceneRef;
  n = S.LOW_END ? 1600 : 4500;
  const pos = new Float32Array(n * 3);
  px = new Float32Array(n); py = new Float32Array(n); pz = new Float32Array(n);
  spd = new Float32Array(n); ph = new Float32Array(n);
  for (let i = 0; i < n; i++) {
    px[i] = py[i] = pz[i] = 0;
    spd[i] = 0.7 + rnd() * 1.1;
    ph[i] = rnd() * Math.PI * 2;
  }
  const geo = new THREE.BufferGeometry();
  geo.setAttribute('position', new THREE.BufferAttribute(pos, 3));
  geo.boundingSphere = new THREE.Sphere(new THREE.Vector3(), 1e6);
  S.DYN_GEO.push(geo);
  const mat = new THREE.PointsMaterial({
    map: flakeTexture(),
    size: 0.32,
    sizeAttenuation: true,
    transparent: true,
    opacity: 0.9,
    depthWrite: false,
    alphaTest: 0.02,
  });
  points = new THREE.Points(geo, mat);
  points.name = 'snow';
  points.frustumCulled = false;   // kváder sa presúva s kamerou
  points.renderOrder = 3;
  scene.add(points);
  console.log('sneh: ' + n + ' vločiek');
}

// Sneh je opt-in (cheat ZIMA). Predtým bol natvrdo 0.85 celý rok, takže hra
// začínala v bielej planine bez zelených stromov — to zabilo celú paletu.
export function initSnow(scene) {
  sceneRef = scene || sceneRef;
  if (S.UNI.snow.value > 0.01) ensurePoints(sceneRef);
}

// Prepínač pokrývky + padajúcich vločiek za behu. Vracia novú hodnotu.
export function setSnowAmount(v) {
  const amt = Math.max(0, Math.min(1, Number(v) || 0));
  S.UNI.snow.value = amt;
  if (amt > 0.01) {
    ensurePoints(sceneRef);
    if (points) points.visible = true;
  } else if (points) {
    points.visible = false;
  }
  return amt;
}

export function getSnowAmount() { return S.UNI.snow.value; }

export function updateSnow(dt, camera) {
  if (!points || !points.visible || S.UNI.snow.value <= 0.01) return;
  const cx = camera.position.x, cy = camera.position.y, cz = camera.position.z;
  const arr = points.geometry.attributes.position.array;
  const t = S.UNI.time.value;
  for (let i = 0; i < n; i++) {
    if (!inited) {
      px[i] = cx + (rnd() * 2 - 1) * RAD;
      py[i] = cy + BOT - 2 + rnd() * (TOP - BOT + 2);
      pz[i] = cz + (rnd() * 2 - 1) * RAD;
    }
    // pád + vodorovný vánok (fáza drží vločku odlišnú od susedov)
    py[i] -= (FALL * spd[i]) * dt;
    px[i] += Math.sin(t * 0.9 + ph[i]) * 0.55 * dt;
    pz[i] += Math.cos(t * 0.7 + ph[i] * 1.3) * 0.45 * dt;
    // obalenie späť do kvádra okolo kamery
    const dx = px[i] - cx, dz = pz[i] - cz;
    if (dx > RAD) px[i] -= RAD * 2; else if (dx < -RAD) px[i] += RAD * 2;
    if (dz > RAD) pz[i] -= RAD * 2; else if (dz < -RAD) pz[i] += RAD * 2;
    if (py[i] < cy - BOT) {
      py[i] = cy + TOP - rnd() * 6;
      px[i] = cx + (rnd() * 2 - 1) * RAD;
      pz[i] = cz + (rnd() * 2 - 1) * RAD;
    }
    const o = i * 3;
    arr[o] = px[i]; arr[o + 1] = py[i]; arr[o + 2] = pz[i];
  }
  inited = true;
  points.geometry.attributes.position.needsUpdate = true;
}
