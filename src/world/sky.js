// src/world/sky.js — gradientová kupola + PMREM prostredie pre PBR (vlastný kód,
// paleta z monolitu S.SKY_*; legacy buildSky s RT/bloom väzbami sem nepatrí).
// Doplnené: skybox z textúr (assets/skybox/sky.jpg + thunder.jpg) s fallbackom
// na procedurálnu gradientovú kupolu, ak súbor chýba / je pokazený.
import * as THREE from 'three';
import { PERF } from '../core/config.js';
import { S } from './shared.js';

// ---------- DISTANCE CULLING CHUNKOV (budovy + vegetácia + mobiliár, 2 Hz) ----------
// S.CHUNKS bol plnený v buildings.js, nature.js aj props.js, ale nikto ho nečítal
// — komentáre sľubovali "distance culling (2 Hz)" a neexistoval. Chunk sa
// vypne, keď je hráč ďalej než (polomer + dosah); vracia počet prepnutých
// chunkov (0 = nič sa nemenilo), aby main vedel, či treba niečo hlásiť.
const CHUNK_REACH_M = S.LOW_END ? 350 : 700; // m nad polomer chunku: budovy aj stromy ostávajú vidieť (raspberry: polovica → menej viditeľných meshov aj draw callov)
const CHUNK_CULL_INTERVAL = 1 / PERF.cullHz;
const CULL_RECHECK_DISTANCE_M = 20;
const CULL_RECHECK_DISTANCE2 = CULL_RECHECK_DISTANCE_M * CULL_RECHECK_DISTANCE_M;
let cullAt = 0, cullX = Infinity, cullZ = Infinity;

export function cullChunks(x, z, now) {
  if (now < cullAt) return 0;
  const dx = x - cullX, dz = z - cullZ;
  if (dx * dx + dz * dz < CULL_RECHECK_DISTANCE2) return 0;
  cullAt = now + CHUNK_CULL_INTERVAL;
  cullX = x; cullZ = z;
  let n = 0;
  const list = S.CHUNKS;
  for (let i = 0; i < list.length; i++) {
    const c = list[i];
    const ex = c.x - x, ez = c.z - z;
    const lim = c.r + CHUNK_REACH_M;
    const vis = (ex * ex + ez * ez) < lim * lim;
    if (c.vis === vis) continue;
    c.vis = vis;
    const ms = c.ms;
    for (let j = 0; j < ms.length; j++) ms[j].visible = vis;
    n++;
  }
  return n;
}

// ---------- SKYBOX ----------
// Kandidátske cesty — rovnaký vzor ako mapData.js / radio.js, aby hra nabehla
// z Vite dev, z dist/, z python http.server, z Pages aj z file://.
const SKY_BASES = ['/assets/', './assets/', 'assets/', '/public/assets/', './public/assets/', 'public/assets/'];
const SKY_FILES = { normal: 'skybox/sky.jpg', thunder: 'skybox/thunder.jpg' };

let domeRef = null;
let currentVariant = 'normal';
const skyTextures = { normal: null, thunder: null };
let envRendererRef = null, envSceneRef = null, envRTRef = null;

// ---------- DENNÝ TÓN KUPOLY (cyklus dňa/noci, src/world/daynight.js) ----------
// Kupola (textúra aj gradientový fallback) sa v noci stmaví multiplikatívnym
// tónom — jedna farba na materiál, žiadna nová textúra ani bake na snímok.
// PMREM IBL sa napekie nanovo len pri skoku tónu (denne ~7x), nie každý snímok.
const TINT_DAY = new THREE.Color(0xffffff);
const TINT_NIGHT = new THREE.Color(0x39466f);
// Bázy gradientového fallbacku (multiplikácia by inak bola kumulatívna).
const baseGrad = { top: null, hor: null, sun: null };
let daynessVal = 1, bakedDayness = 1;
const _tint = new THREE.Color(), _gc = new THREE.Color();

function applySkyTint() {
  if (!domeRef) return;
  _tint.copy(TINT_NIGHT).lerp(TINT_DAY, daynessVal);
  const m = domeRef.material;
  if (m && m.isMeshBasicMaterial) {
    m.color.copy(_tint);
  } else if (m && m.uniforms) {
    // Shader cesta: bázy zostávajú (žiadne kumulatívne stmavovanie), noc sa
    // rieši cez uDay priamo v shaderi.
    if (m.uniforms.cTop && baseGrad.top) m.uniforms.cTop.value.copy(baseGrad.top);
    if (m.uniforms.cHor && baseGrad.hor) m.uniforms.cHor.value.copy(baseGrad.hor);
    if (m.uniforms.cSun && baseGrad.sun) m.uniforms.cSun.value.copy(baseGrad.sun);
    if (m.uniforms.uDay) m.uniforms.uDay.value = daynessVal;
    if (m.uniforms.uTime) m.uniforms.uTime.value = performance.now() * 0.001;
    if (m.uniforms.uLow) m.uniforms.uLow.value = S.LOW_END ? 1.0 : 0.0;
  }
}

export function setSkyDayness(v) {
  daynessVal = Math.max(0, Math.min(1, Number(v) || 0));
  applySkyTint();
  // PMREM: IBL zo stmavenej kupoly, aby nočné PBR odrazy neostali denné.
  // Bake je drahý (celá scéna do RT), preto len pri dostatočnom skoku tónu.
  if (Math.abs(daynessVal - bakedDayness) > 0.16) {
    bakedDayness = daynessVal;
    bakeEnv();
  }
}

function candidateUrls(file) {
  return SKY_BASES.map((b) => b + file);
}

function loadSkyTexture(file) {
  return new Promise((resolve) => {
    const urls = candidateUrls(file);
    const loader = new THREE.TextureLoader();
    let i = 0;
    const tryNext = () => {
      if (i >= urls.length) { resolve(null); return; }
      const url = urls[i++];
      loader.load(
        url,
        (tex) => {
          tex.colorSpace = THREE.SRGBColorSpace;
          tex.generateMipmaps = true;
          tex.minFilter = THREE.LinearMipmapLinearFilter;
          tex.magFilter = THREE.LinearFilter;
          resolve(tex);
        },
        undefined,
        () => tryNext(),
      );
    };
    tryNext();
  });
}

function applyVariant(v) {
  currentVariant = v;
  if (!domeRef) return;
  const tex = skyTextures[v];
  const m = domeRef.material;
  if (tex && m && m.uniforms) {
    m.uniforms.tex.value = tex;
    m.uniforms.uHasTex.value = 1.0;
    bakeEnv();
  } else if (m && m.uniforms) {
    m.uniforms.uHasTex.value = 0.0;
  }
  // ak textúra ešte nie je načítaná, ostáva gradient fallback — v oboch prípadoch
  // musí materiál niesť aktuálny nočný tón.
  applySkyTint();
}

// Znovu napečie IBL z aktuálneho materiála kupoly. far = 5000 je nutné:
// default 100 by celú guľu r=4000 vystrihol a env by ošiel čierny (žiadne
// odlesky na PBR materiáloch — veľmi tmavá obloha).
function bakeEnv(){
  if(!domeRef || !envSceneRef || !envRendererRef) return;
  try {
    const pm = new THREE.PMREMGenerator(envRendererRef);
    const envScene = new THREE.Scene();
    envScene.add(new THREE.Mesh(domeRef.geometry.clone(), domeRef.material));
    const rt = pm.fromScene(envScene, 0.04, 0.1, 5000);
    if(envRTRef){ try{ envRTRef.dispose(); }catch(_e){ /* noop */ } }
    envRTRef = rt;
    envSceneRef.environment = rt.texture;
    pm.dispose();
  } catch (e) { console.warn('[sky] PMREM refresh skipped:', e?.message); }
}

export function setSkyVariant(v) {
  const key = (v === 'thunder') ? 'thunder' : 'normal';
  // ak textúra ešte nie je načítaná, spusti lazy load a aplikuj po dobehnutí
  if (!skyTextures[key]) {
    loadSkyTexture(SKY_FILES[key]).then((tex) => {
      if (!tex) return;
      skyTextures[key] = tex;
      if (currentVariant === key) applyVariant(key);
    });
  }
  applyVariant(key);
}

export function buildSkyDome(scene, renderer) {
  // B32: kupola je teraz POLOVIČNÁ guľa (horná hemisféra). Pôvodne bola
  // plná guľa r=3200 a textúra skyboxu (portrét 335×597) sa na ňu namapovala
  // cez celú guľu — spodná polovica fotky (zvyčajne krajina/zem) sa tak
  // obtáčala okolo horizontu a vytvárala viditeľnú "kopulu" na obzore, ktorá
  // rušila vlastný skybox. Hemisféra použije len hornú polovicu textúry
  // (obloha) a spodok ostáva otvorený, takže terén a hmla pokračujú
  // prirodzene. Polomer 4000 m → zakrivenie horizontu je pod rozlíšením oka.
  const geo = new THREE.SphereGeometry(4000, 48, 24, 0, Math.PI * 2, 0, Math.PI / 2);
  // Posunutie kupoly dole, aby horizont sedel presne s terénom.
  geo.translate(0, -400, 0);
  const top = new THREE.Color(S.SKY_ZENITH);
  const hor = new THREE.Color(S.SKY_HORIZON);
  const sunC = new THREE.Color(S.SKY_SUN);
  // Bázy gradientu pre nočný tón (applySkyTint ich obnovuje — inak by sa
  // opakovaným stmavovaním gradient zblčol do čierneho).
  baseGrad.top = top.clone(); baseGrad.hor = hor.clone(); baseGrad.sun = sunC.clone();
  const sunDir = new THREE.Vector3(S.SUN_OFF.x, S.SUN_OFF.y, S.SUN_OFF.z).normalize();
  const mat = new THREE.ShaderMaterial({
    side: THREE.BackSide, depthWrite: false, fog: false,
    uniforms: {
      cTop: { value: top }, cHor: { value: hor },
      cSun: { value: sunC }, dSun: { value: sunDir },
      tex: { value: null }, uDay: { value: daynessVal },
      uTime: { value: 0 }, uLow: { value: S.LOW_END ? 1.0 : 0.0 },
      uHasTex: { value: 0.0 },
    },
    vertexShader: 'varying vec3 vD; void main(){ vD = normalize(position); gl_Position = projectionMatrix*modelViewMatrix*vec4(position,1.0); }',
    fragmentShader: [
      'varying vec3 vD;',
      'uniform vec3 cTop,cHor,cSun,dSun;',
      'uniform sampler2D tex;',
      'uniform float uDay,uTime,uLow,uHasTex;',
      'float hsh(vec3 p){ return fract(sin(dot(p,vec3(12.9898,78.233,37.719)))*43758.5453); }',
      'float h21(vec2 p){ p = fract(p * vec2(123.34, 456.21)); p += dot(p, p + 45.32); return fract(p.x * p.y); }',
      'float vn(vec2 p){',
      '  vec2 i = floor(p), f = fract(p);',
      '  vec2 u = f*f*(3.0-2.0*f);',
      '  return mix(mix(h21(i), h21(i+vec2(1.0,0.0)), u.x), mix(h21(i+vec2(0.0,1.0)), h21(i+vec2(1.0,1.0)), u.x), u.y);',
      '}',
      // 5 oktáv hodnotového šumu: oblaky majú veľké tvary aj jemné okraje.
      'float fbm(vec2 p){',
      '  float s = 0.0, a = 0.5;',
      '  mat2 rot = mat2(0.80, 0.60, -0.60, 0.80);',
      '  for (int i = 0; i < 5; i++){ s += a*vn(p); p = rot*p*2.02 + vec2(11.7, 7.3); a *= 0.5; }',
      '  return s;',
      '}',
      'void main(){',
      '  vec3 dir = normalize(vD);',
      '  float y = clamp(dir.y, -0.2, 1.0);',
      '  float day = uDay;',
      '  float night = 1.0 - day;',
      '  float t = pow(smoothstep(-0.04, 0.72, y), 0.85);',
      '  vec3 col = mix(cHor, cTop, t);',
      '  float sd = max(dot(dir, dSun), 0.0);',
      // Vzdušný opar pri horizonte — teplý pri slnku, inak chladný. Drží nebo
      // nad mestom svetlé, ale bez vypálenia do čistej bielej.
      '  vec3 hazeCol = mix(cHor, cSun, 0.12 + 0.45*pow(sd, 6.0));',
      '  col = mix(col, hazeCol, exp(-max(y, 0.0)*7.0)*0.32);',
      // Slnko + halo; v noci slabý mesačný svit namiesto modrého terča.
      '  col += cSun * (pow(sd,900.0)*2.2 + pow(sd,48.0)*0.28 + pow(sd,6.0)*0.08) * (0.25 + 0.75*day);',
      '  col += vec3(0.68,0.78,0.98) * (pow(sd,256.0)*0.8 + pow(sd,24.0)*0.12) * night * 0.5;',
      // Hviezdy v noci (na LOW_END vypnuté — šetrí ALU na integrovaných GPU).
      '  if (uLow < 0.5) {',
      '    vec3 sc = floor(dir * 190.0);',
      '    float st = hsh(sc);',
      '    if (st > 0.987) {',
      '      float tw = 0.5 + 0.5*sin(uTime*1.3 + st*100.0);',
      '      col += vec3(0.9,0.92,1.0) * (st - 0.987)*70.0 * tw * night * 0.9;',
      '    }',
      '  }',
      // OBLAKY: FBM projekcia na rovinu oblakov. Predtým to boli dve sínusové
      // siete, ktoré sa na oblohe javili ako pravidelná mriežka (alebo žiadne).
      '  if (y > 0.0) {',
      '    vec2 cuv = dir.xz / (max(dir.y, 0.055) + 0.16) * 0.55;',
      '    cuv += vec2(uTime*0.0021, uTime*0.0008);',
      '    float f1 = fbm(cuv);',
      '    float f2 = fbm(cuv*2.35 + vec2(19.3, -7.1));',
      '    float cover = smoothstep(0.475, 0.665, f1*0.78 + f2*0.22);',
      '    cover *= smoothstep(0.012, 0.13, dir.y);',
      '    float lit = clamp(0.42 + 0.85*pow(sd, 4.0) + 0.22*(f2 - 0.5), 0.0, 1.4);',
      '    vec3 cloudCol = mix(vec3(0.36,0.41,0.50), vec3(1.05,1.0,0.94), lit);',
      '    cloudCol *= (0.24 + 0.76*day);',
      '    col = mix(col, cloudCol, cover*(0.55 + 0.25*day));',
      '  }',
      // Fotografický skybox už len ako jemný nádych (je to hladký gradient,
      // pri 55 % mazal oblaky aj modrú oblohu do šeda).
      '  if (uHasTex > 0.5) {',
      '    vec2 tuv = vec2(atan(dir.z, dir.x)*0.15915494 + 0.5, 0.5 + dir.y*0.5);',
      '    vec3 texCol = texture(tex, tuv).rgb;',
      '    col = mix(col, texCol, 0.10);',
      '  }',
      '  col *= 0.32 + 0.68*day;',
      '  gl_FragColor = vec4(col, 1.0);',
      '}',
    ].join('\n')
  });
  const dome = new THREE.Mesh(geo, mat);
  dome.frustumCulled = false;
  dome.renderOrder = -10;
  scene.add(dome);
  domeRef = dome;
  // IBL pre PBR materiály: prvý bake z gradientnej kupoly (bez závislosti na
  // addons); po dobehnutí skybox textúry ho bakeEnv() napečie nanovo.
  envRendererRef = renderer;
  envSceneRef = scene;
  bakeEnv();
  // Lazy load skybox textúr (neblokuje boot); po dobehnutí sa aplikuje, ak je
  // variant aktívny — applyVariant potom obnoví aj IBL (bakeEnv).
  loadSkyTexture(SKY_FILES.normal).then((tex) => {
    if (!tex) return;
    skyTextures.normal = tex;
    if (currentVariant === 'normal') applyVariant('normal');
  });
  loadSkyTexture(SKY_FILES.thunder).then((tex) => {
    if (!tex) return;
    skyTextures.thunder = tex;
    if (currentVariant === 'thunder') applyVariant('thunder');
  });
  return dome;
}
