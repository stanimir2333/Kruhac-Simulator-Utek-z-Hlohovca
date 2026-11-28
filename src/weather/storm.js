// src/weather/storm.js — procedurálna búrka: blesky, dážď, hromy, mokré cesty.
// Nulové externé súbory (žiadne mp3/png): zvuk čisto z Web Audio API,
// blesky aj dážď čisto z THREE primitív.
//
// VÝKON (prečo to nežerie FPS):
// - blesk NIKDY nehýbe smerovým svetlom ani neprepína tiene (to by v otvorenom
//   svete prekreslilo celú shadow mapu). Len sa na pár snímok zdvihne intenzita
//   AmbientLight + HemisphereLight (čistá zmena uniformy) + biely DOM prekryv.
// - dážď = JEDEN THREE.LineSegments (1 draw call), škatuľa 70×45×70 m pripnutá na auto.
//   Kvapky nie sú biele štvorčeky (Points), ale TENKÉ ŠMUHY naklonené podľa
//   vektoru pádu (gravitácia + bočný vietor) — každá kvapka je dvojica vrcholov
//   (hlava, chvost) v jednom bufferi, chvost je fixný offset zavislý na rýchlosti.
// - blesk = JEDEN THREE.LineSegments, žije 50–100 ms a sám sa dispose-ne.
// - hrom = 2 oscilátory + 1 burst šumu, len v momente úderu (nie trvalé nody).
//
// KONVENCIA repa: factory + dependency injection, žiadne triedy. `createStormManager`
// vracia kontrolér { init, start, stop, toggle, update, resize, dispose, setMuted,
// isActive } — to je ten "StormManager" zo zadania, len bez `class`.
import * as THREE from 'three';
import { S } from '../world/shared.js';
import { setSkyVariant } from '../world/sky.js';
import { setSurfaceWetTarget, surfaceWetLevel } from '../world/surface.js';
import { setSkyGloom } from '../world/daynight.js';

// ---------- KONFIG ----------
const RAIN_W = 70;          // šírka dažďovej škatule (m)
const RAIN_H = 45;          // výška dažďovej škatule (m)
const RAIN_D = 70;          // hĺbka dažďovej škatule (m)
const RAIN_FALL = 30;       // pádová rýchlosť (m/s)
const RAIN_WIND = 4;        // bočný vietor (m/s)
const FLASH_DECAY = 9;      // ako rýchlo zhasne záblesk (1/s)
const BOLT_MIN_LIFE = 0.05; // životnosť blesku (s)
const BOLT_MAX_LIFE = 0.1;  // životnosť blesku (s)
const STRIKE_MIN_GAP = 2.5; // min. pauza medzi údermi (s)
const STRIKE_MAX_GAP = 8;   // max. pauza medzi údermi (s)
// Mokrosť povrchov má JEDINÝ zdroj pravdy: src/world/surface.js (profil
// drsnosti materiálu + kaluže v shaderi). Tu sa len hovorí, koľko vody je —
// prechod do mokra aj do sucha je vtedy plynulý.

// Hlasný hrom: špičky držia ~1.0, kompresor to zlepí bez clippingu.
const THUNDER_MASTER = 0.9;
const THUNDER_CRACK_PEAK = 1.0;
const THUNDER_SUB_PEAK = 1.0;
// Skutočné údery (public/audio/thunder-*.mp3 — strih z ~/thunder, len praskot +
// blízke echo, mono 22050 Hz, ~140 kB celkom). Rovnaký 6-kandidátový vzor ciest
// ako rádio (Vite dev / dist / python http.server / Pages / file://).
const THUNDER_FILES = ['thunder-1.mp3', 'thunder-2.mp3', 'thunder-3.mp3', 'thunder-4.mp3'];
const THUNDER_CANDS = [
  '/audio/', './audio/', 'audio/',
  '/public/audio/', './public/audio/', 'public/audio/',
];

export function createStormManager() {
  // ---------- STAV (všetko v closure, žiadne globály) ----------
  // Svietidlá a oblohu vlastní src/world/daynight.js (jediný vlastník) —
  // búrka jej len posiela prítmie (gloom) a záblesk (flash) cez setSkyGloom.
  // Tým búrka nesvieti dennou intenzitou, keď ju hráč preklopí cheatmi do noci.
  let scene = null, camera = null;
  let active = false, ready = false, muted = false;
  let flash = 0, restrikeT = -1;   // obálka záblesku + dvojitý blik
  let strikeT = 3;                 // odpočet do ďalšieho úderu
  let gloom = 0;                   // 0 = jasno, 1 = búrkové prítmie (plynulý nábeh)
  let rainFade = 0;                // nábeh/vyhasnutie dažďa
  let gen = 0;                     // generácia: staré setTimeout hromy po stop() mlčia
  let carRef = null;

  // Dážď (predalokované, v slučke žiadne `new`).
  let rainPts = null, rainPos = null, rainSpd = null, rainMat = null, rainN = 0;
  let rainVerts = null, rainTail = null;   // buffer šmúh (2 vrcholy/kvapka) + statický chvost

  // Postrek za kolesami (predalokované — mokrý asfalt + rýchlosť).
  let sprayPts = null, sprayPos = null, sprayVel = null, sprayLife = null, sprayMat = null, sprayN = 0;

  // Blesky (vzácne — alokácia pri údere je v poriadku, do 100 ms sa dispose-nú).
  const bolts = [];

  // Biely prekryv (DOM, nie postprocessing — nulový GPU náklad navyše).
  let flashEl = null;

  // Zvuk (vlastný kontext, lenivé — vznikne až pri prvom start() po geste).
  let actx = null, stormMaster = null, rainGain = null, noiseBuf = null;
  let echoBus = null;
  // Dekódované údery (variácie 1–4); prázdne = offline/file:// bez súborov,
  // vtedy hrá čisto procedurálny fallback v thunder().
  let sampleBufs = [], samplesLoading = false;
  const pendingTimers = [];

  // ---------- POMOCNÉ ----------
  function later(fn, ms) {
    const id = setTimeout(() => {
      const i = pendingTimers.indexOf(id);
      if (i >= 0) pendingTimers.splice(i, 1);
      fn();
    }, ms);
    pendingTimers.push(id);
    return id;
  }
  function clearTimers() {
    for (const id of pendingTimers) clearTimeout(id);
    pendingTimers.length = 0;
  }
  function rnd(a, b) { return a + Math.random() * (b - a); }

  // ---------- DÁŽĎ ----------
  // Šmuhy: hlava = aktuálna pozícia kvapky, chvost = hlava − v·|v|⁻¹·dĺžka.
  // Offset chvosta je statický (rastie s pádovou rýchlosťou danej kvapky), takže
  // v slučke sa len prepisuje 6 floatov na kvapku — nula alokácii.
  function buildRain() {
    rainN = S.LOW_END ? 900 : 1800;
    rainPos = new Float32Array(rainN * 3);
    rainSpd = new Float32Array(rainN);
    rainVerts = new Float32Array(rainN * 6);
    rainTail = new Float32Array(rainN * 3);
    const wx = RAIN_WIND, wy = -RAIN_FALL;
    const wLen = Math.sqrt(wx * wx + wy * wy) || 1;
    for (let i = 0; i < rainN; i++) {
      rainPos[i * 3] = rnd(-RAIN_W / 2, RAIN_W / 2);
      rainPos[i * 3 + 1] = rnd(-RAIN_H / 2, RAIN_H / 2);
      rainPos[i * 3 + 2] = rnd(-RAIN_D / 2, RAIN_D / 2);
      rainSpd[i] = rnd(0.75, 1.25);
      // dĺžka šmuhy 35–75 cm — rýchlejšia kvapka = dlhšia šmuha
      const L = rnd(0.35, 0.75);
      const ivx = wx / wLen, ivy = wy / wLen;
      rainTail[i * 3] = -ivx * L;
      rainTail[i * 3 + 1] = -ivy * L;
      rainTail[i * 3 + 2] = 0;
    }
    const g = new THREE.BufferGeometry();
    g.setAttribute('position', new THREE.BufferAttribute(rainVerts, 3).setUsage(THREE.DynamicDrawUsage));
    rainMat = new THREE.LineBasicMaterial({
      color: 0xa8c4d8, transparent: true, opacity: 0,
      depthWrite: false,
    });
    rainPts = new THREE.LineSegments(g, rainMat);
    rainPts.frustumCulled = false;
    rainPts.visible = false;
    rainPts.renderOrder = 5;
    scene.add(rainPts);
    if (!sprayPts) buildSpray();
  }

  function updateRain(dt) {
    if (!rainPts) return;
    // Nábeh/vyhasnutie dažďa (aj po stop() ešte chvíľu prší, kým fade nedobehne).
    const want = active ? 1 : 0;
    rainFade += Math.sign(want - rainFade) * Math.min(Math.abs(want - rainFade), dt * 0.8);
    rainPts.visible = rainFade > 0.01;
    if (!rainPts.visible) return;
    if (carRef) rainPts.position.set(carRef.x || 0, (carRef.y || 0) + RAIN_H * 0.35, carRef.z || 0);
    const hw = RAIN_W / 2, hh = RAIN_H / 2, hd = RAIN_D / 2;
    const p = rainPos;
    for (let i = 0; i < rainN; i++) {
      const j = i * 3;
      p[j + 1] -= RAIN_FALL * rainSpd[i] * dt;
      p[j] += RAIN_WIND * dt;
      if (p[j + 1] < -hh) {
        p[j + 1] += RAIN_H;
        p[j] = rnd(-hw, hw);
        p[j + 2] = rnd(-hd, hd);
      }
      if (p[j] > hw) p[j] -= RAIN_W;
    }
    // hlava + chvost každé kvapky do spoločného šmuhového buffera
    const v = rainVerts, t = rainTail;
    for (let i = 0; i < rainN; i++) {
      const j = i * 3, k = i * 6;
      v[k] = p[j]; v[k + 1] = p[j + 1]; v[k + 2] = p[j + 2];
      v[k + 3] = p[j] + t[j]; v[k + 4] = p[j + 1] + t[j + 1]; v[k + 5] = p[j + 2] + t[j + 2];
    }
    rainPts.geometry.attributes.position.needsUpdate = true;
    rainMat.opacity = 0.5 * rainFade;
  }

  // ---------- POSTREK ZA KOLESAMI (mokrý asfalt × rýchlosť) ----------
  // Malý oblak jemných kvapôčok za zadnými kolesami — GTA IV má totožný efekt
  // pri jazde v daždi. Jeden THREE.Points (1 draw call), spawn za behu.
  function buildSpray() {
    sprayN = S.LOW_END ? 60 : 140;
    sprayPos = new Float32Array(sprayN * 3);
    sprayVel = new Float32Array(sprayN * 3);
    sprayLife = new Float32Array(sprayN);
    for (let i = 0; i < sprayN; i++) { sprayLife[i] = -1; sprayPos[i * 3 + 1] = -1000; }
    const g = new THREE.BufferGeometry();
    g.setAttribute('position', new THREE.BufferAttribute(sprayPos, 3).setUsage(THREE.DynamicDrawUsage));
    sprayMat = new THREE.PointsMaterial({
      color: 0xd6e4ee, size: 0.26, transparent: true, opacity: 0,
      depthWrite: false, sizeAttenuation: true,
    });
    sprayPts = new THREE.Points(g, sprayMat);
    sprayPts.frustumCulled = false;
    sprayPts.visible = false;
    sprayPts.renderOrder = 6;
    scene.add(sprayPts);
  }

  function updateSpray(dt) {
    if (!sprayPts) return;
    const wet = surfaceWetLevel();
    const sp = Math.abs((carRef && carRef.speed) || 0);
    // amplitúda: potrebná voda (dosti sucho → žiadny postrek) + rýchlosť > 2.5 m/s
    const amp = wet * Math.min(1, Math.max(0, (sp - 2.5) / 6));
    sprayPts.visible = amp > 0.02;
    if (!sprayPts.visible) { sprayMat.opacity = 0; return; }
    sprayMat.opacity = 0.38 * amp;
    const c = carRef;
    const fx = Math.sin(c.h || 0), fz = Math.cos(c.h || 0);
    const rate = 90 * amp * dt; // pravdepodobnosť spawnu na jednu časticu/snímku
    for (let i = 0; i < sprayN; i++) {
      const j = i * 3;
      if (sprayLife[i] > 0) {
        sprayLife[i] -= dt;
        sprayPos[j] += sprayVel[j] * dt;
        sprayPos[j + 1] += sprayVel[j + 1] * dt;
        sprayPos[j + 2] += sprayVel[j + 2] * dt;
        sprayVel[j + 1] -= 2.4 * dt;           // gravitácia kvapky
        if (sprayLife[i] <= 0) sprayPos[j + 1] = -1000; // skryté pod terénom
      } else if (Math.random() < rate) {
        // spawn pri zadnom kolese (bočný offset = kolmica na kurz auta)
        const side = (i % 2 === 0) ? -1 : 1;
        sprayPos[j] = c.x + side * 0.82 * fz - 1.35 * fx + (Math.random() - 0.5) * 0.45;
        sprayPos[j + 1] = (c.y || 0) + 0.12 + Math.random() * 0.22;
        sprayPos[j + 2] = c.z - side * 0.82 * fx - 1.35 * fz + (Math.random() - 0.5) * 0.45;
        const bwd = 1.4 + Math.random() * 2.0;  // dozadu za auto
        sprayVel[j] = -fx * bwd + (Math.random() - 0.5) * 1.3;
        sprayVel[j + 1] = 0.8 + Math.random() * 1.5;
        sprayVel[j + 2] = -fz * bwd + (Math.random() - 0.5) * 1.3;
        sprayLife[i] = 0.3 + Math.random() * 0.5;
      }
    }
    sprayPts.geometry.attributes.position.needsUpdate = true;
  }

  // ---------- BLESKY ----------
  function spawnBolt(big) {
    if (!carRef || !camera) return;
    const cx = (carRef.x || 0) + rnd(-160, 160);
    const cz = (carRef.z || 0) + rnd(-160, 160);
    const top = (carRef.y || 0) + rnd(120, 190);
    const bot = (carRef.y || 0) - 5;
    // Kľukatý hlavný kanál zhora nadol (náhodná prechádzka).
    const segs = big ? 16 : 11;
    const pts = [];
    let x = cx + rnd(-30, 30), z = cz + rnd(-30, 30);
    let px = x, py = top, pz = z;
    for (let i = 1; i <= segs; i++) {
      const t = i / segs;
      x += rnd(-14, 14) * (0.4 + t);
      z += rnd(-14, 14) * (0.4 + t);
      const y = top + (bot - top) * t;
      pts.push(px, py, pz, x, y, z);
      px = x; py = y; pz = z;
    }
    // 1–2 bočné vetvy z hornej polovice kanála.
    const branches = big ? 2 : 1;
    for (let b = 0; b < branches; b++) {
      const bi = 2 + ((Math.random() * (segs / 2)) | 0);
      let bx = pts[bi * 6 + 3], by = pts[bi * 6 + 4], bz = pts[bi * 6 + 5];
      const dir = Math.random() < 0.5 ? 1 : -1;
      for (let i = 0; i < 5; i++) {
        const nx = bx + rnd(4, 16) * dir, ny = by - rnd(6, 16), nz = bz + rnd(-12, 12);
        pts.push(bx, by, bz, nx, ny, nz);
        bx = nx; by = ny; bz = nz;
      }
    }
    const g = new THREE.BufferGeometry();
    g.setAttribute('position', new THREE.BufferAttribute(new Float32Array(pts), 3));
    const m = new THREE.LineBasicMaterial({
      color: big ? 0xffffff : 0xd8e6ff, transparent: true, opacity: 1,
      blending: THREE.AdditiveBlending, depthWrite: false, fog: false,
    });
    const line = new THREE.LineSegments(g, m);
    line.frustumCulled = false;
    scene.add(line);
    bolts.push({ mesh: line, life: rnd(BOLT_MIN_LIFE, BOLT_MAX_LIFE) });
  }

  function updateBolts(dt) {
    for (let i = bolts.length - 1; i >= 0; i--) {
      const b = bolts[i];
      b.life -= dt;
      if (b.life <= 0) {
        scene.remove(b.mesh);
        b.mesh.geometry.dispose();
        b.mesh.material.dispose();
        bolts.splice(i, 1);
      } else {
        b.mesh.material.opacity = Math.min(1, b.life / BOLT_MIN_LIFE);
      }
    }
  }

  function strike() {
    const myGen = gen;
    const big = Math.random() < 0.45;
    spawnBolt(big);
    flash = big ? 1 : 0.75;
    // Dvojitý blik: o ~70 ms slabšia opakovačka (len obálka, bez novej geometrie).
    if (Math.random() < 0.6) restrikeT = 0.07;
    strikeT = rnd(STRIKE_MIN_GAP, STRIKE_MAX_GAP);
    // Hrom mešká za bleskom (blízky = hlasný, vzdialený = tichší) — HLASNÝ úder.
    const delay = rnd(0.25, 2.2);
    const loud = 1 - (delay / 2.2) * 0.5; // 1.0 zblízka … 0.5 zďaleka
    later(() => { if (myGen === gen && active) thunder(loud); }, delay * 1000);
  }

  // ---------- ZVUK (čisto procedurálny, nulové súbory) ----------
  function ensureAudio() {
    if (actx) {
      if (actx.resume) actx.resume();
      return true;
    }
    try {
      const AC = window.AudioContext || window.webkitAudioContext;
      if (!AC) return false;
      actx = new AC();
      // Kompresor: hrom je hlasný (~1.0), ale nesmie klipovať mix s motorom.
      const comp = actx.createDynamicsCompressor();
      comp.threshold.value = -12; comp.ratio.value = 6;
      comp.connect(actx.destination);
      stormMaster = actx.createGain();
      stormMaster.gain.value = muted ? 0 : THUNDER_MASTER;
      stormMaster.connect(comp);
      // Echo pre hrom: oneskorenie + spätná väzba = dunenie medzi panelákmi.
      const dly = actx.createDelay(1); dly.delayTime.value = 0.34;
      const fb = actx.createGain(); fb.gain.value = 0.5;
      const wet = actx.createGain(); wet.gain.value = 0.5;
      dly.connect(fb); fb.connect(dly); dly.connect(wet); wet.connect(stormMaster);
      echoBus = dly;
      // Zdieľaný 2 s biely šum (dážď aj praskot hromu).
      noiseBuf = actx.createBuffer(1, actx.sampleRate * 2, actx.sampleRate);
      const nd = noiseBuf.getChannelData(0);
      for (let i = 0; i < nd.length; i++) nd[i] = Math.random() * 2 - 1;
      // Trvalý dážď: slučkovaný šum → dolná priepusť → zisk (beží len pri búrke).
      const src = actx.createBufferSource();
      src.buffer = noiseBuf; src.loop = true;
      const lp = actx.createBiquadFilter();
      lp.type = 'lowpass'; lp.frequency.value = 1100; lp.Q.value = 0.4;
      rainGain = actx.createGain(); rainGain.gain.value = 0;
      src.connect(lp); lp.connect(rainGain); rainGain.connect(stormMaster);
      src.start();
      return true;
    } catch { actx = null; return false; }
  }

  function setRainLevel(v) {
    if (actx && rainGain) {
      rainGain.gain.setTargetAtTime(v, actx.currentTime, 0.6);
    }
  }

  // Vzorky úderov: stiahnu sa raz pri prvom štarte búrky (po geste, takže
  // fetch aj decodeAudioData sú povolené). 404 kandidát = skúsi ďalšieho.
  async function loadSamples() {
    if (!actx || samplesLoading || sampleBufs.length) return;
    samplesLoading = true;
    for (const f of THUNDER_FILES) {
      for (const base of THUNDER_CANDS) {
        try {
          const r = await fetch(base + f);
          if (!r.ok) continue;
          const buf = await actx.decodeAudioData(await r.arrayBuffer());
          sampleBufs.push(buf);
          break;
        } catch { /* ďalší kandidát */ }
      }
    }
    samplesLoading = false;
    if (sampleBufs.length) console.info('[búrka] hromy: ' + sampleBufs.length + '/4 vzoriek');
  }

  // Náhodná variácia úderu: blízky = hlasný + jasný, vzdialený = tichší + tmavší
  // (dolná priepusť). Vracia false, keď niet čo hrať (fallback procedúra).
  function playSample(loud) {
    if (!actx || !sampleBufs.length) return false;
    const k = Math.max(0.3, Math.min(1, loud));
    try {
      const src = actx.createBufferSource();
      src.buffer = sampleBufs[(Math.random() * sampleBufs.length) | 0];
      src.playbackRate.value = rnd(0.9, 1.08);
      const lp = actx.createBiquadFilter();
      lp.type = 'lowpass'; lp.Q.value = 0.5;
      lp.frequency.value = 600 + k * 7400;
      const g = actx.createGain();
      g.gain.value = k; // vzorky majú peak ~1.0 — hlasitosť riadi táto obálka
      src.connect(lp); lp.connect(g); g.connect(stormMaster); g.connect(echoBus);
      src.start();
      return true;
    } catch { return false; }
  }

  // Hlasný hrom: praskot (šum zhora nadol) + dunivý sub-basový pokles s echom.
  function thunder(loud) {
    if (!ensureAudio() || !actx) return;
    // Najprv skutočná vzorka (variácie 1–4); bez súborov duní syntéza.
    if (playSample(loud)) return;
    const t0 = actx.currentTime + 0.01;
    const k = Math.max(0.3, Math.min(1, loud));
    // (a) PRASKOT — úder blízko práskne: šum 0,5 s cez padajúcu priepusť 4 kHz → 150 Hz.
    const burst = actx.createBufferSource(); burst.buffer = noiseBuf;
    burst.playbackRate.value = rnd(0.8, 1.2);
    const blp = actx.createBiquadFilter(); blp.type = 'lowpass'; blp.Q.value = 0.7;
    blp.frequency.setValueAtTime(4200, t0);
    blp.frequency.exponentialRampToValueAtTime(150, t0 + 0.5);
    const bg = actx.createGain();
    bg.gain.setValueAtTime(THUNDER_CRACK_PEAK * k, t0);
    bg.gain.exponentialRampToValueAtTime(0.001, t0 + 0.6);
    burst.connect(blp); blp.connect(bg); bg.connect(stormMaster); bg.connect(echoBus);
    burst.start(t0, rnd(0, 1.2), 0.7);
    burst.stop(t0 + 0.75);
    // (b) SUB-BASOVÝ POKLES — dunenie: sínus 120 → 26 Hz, 2,2 s, plný zisk.
    const dur = 2.2;
    const osc = actx.createOscillator(); osc.type = 'sine';
    osc.frequency.setValueAtTime(120, t0);
    osc.frequency.exponentialRampToValueAtTime(26, t0 + dur);
    const og = actx.createGain();
    og.gain.setValueAtTime(0.0001, t0);
    og.gain.exponentialRampToValueAtTime(THUNDER_SUB_PEAK * k, t0 + 0.04);
    og.gain.exponentialRampToValueAtTime(0.001, t0 + dur);
    osc.connect(og); og.connect(stormMaster); og.connect(echoBus);
    osc.start(t0); osc.stop(t0 + dur + 0.05);
    // (c) Podtón o oktávu nižšie (trojuholník, polovičný zisk) = tlak do hrude.
    const sub2 = actx.createOscillator(); sub2.type = 'triangle';
    sub2.frequency.setValueAtTime(60, t0);
    sub2.frequency.exponentialRampToValueAtTime(24, t0 + dur);
    const g2 = actx.createGain();
    g2.gain.setValueAtTime(0.0001, t0);
    g2.gain.exponentialRampToValueAtTime(0.45 * k, t0 + 0.05);
    g2.gain.exponentialRampToValueAtTime(0.001, t0 + dur);
    sub2.connect(g2); g2.connect(stormMaster); g2.connect(echoBus);
    sub2.start(t0); sub2.stop(t0 + dur + 0.05);
  }

  // ---------- MOKRÉ CESTY ----------
  // Mokrosť povrchov má JEDINÝ zdroj pravdy: src/world/surface.js (profil
  // drsnosti + kaluže v shaderi). Tu sa len hovorí, koľko vody je — prechod
  // do mokra aj do sucha je vtedy plynulý.
  function setWet(on) {
    setSurfaceWetTarget(on ? 1 : 0);
  }

  // ---------- VEREJNÉ API ----------
  function init(opts) {
    scene = opts?.scene || null;
    camera = opts?.camera || null;
    // sun tu nie je (svetlá vlastní daynight.js) — opts.sun sa akceptuje pre
    // kompatibilitu volania, ale nepoužíva sa.
    if (!scene) return false;
    if (!rainPts) buildRain();
    if (!flashEl) {
      flashEl = document.createElement('div');
      flashEl.id = 'storm-flash';
      flashEl.style.cssText = 'position:fixed;inset:0;background:#fff;opacity:0;' +
        'pointer-events:none;z-index:5;';
      document.body.appendChild(flashEl);
    }
    // Odomknutie zvuku prvým gestom (rovnaký vzor ako sfx.unlock).
    const unlock = () => { if (actx && actx.resume) actx.resume(); };
    addEventListener('pointerdown', unlock);
    addEventListener('keydown', unlock);
    ready = true;
    return true;
  }

  function start() {
    if (!ready || active) return;
    active = true;
    gen++;
    ensureAudio();
    loadSamples(); // fire-and-forget: údery medzitým hrajú zo syntézy
    setRainLevel(0.16);
    setWet(true);
    try { setSkyVariant('thunder'); } catch (_e) { /* noop */ }
    strikeT = rnd(0.5, 1.5); // prvý blesk príde rýchlo (efekt hneď vidno)
  }

  function stop() {
    if (!active) return;
    active = false;
    gen++; // meškajúce hromy z minulej búrky mlčia
    clearTimers();
    setRainLevel(0);
    setWet(false);
    try { setSkyVariant('normal'); } catch (_e) { /* noop */ }
  }

  function update(dt, car) {
    if (!ready || !scene) return;
    carRef = car || carRef;
    // Prítmie oblohy: plynulý nábeh pri štarte, ústup po stop().
    gloom += Math.sign((active ? 1 : 0) - gloom) * Math.min(Math.abs((active ? 1 : 0) - gloom), dt * 0.5);
    if (!active) {
      // Dobeh: záblesk dohasne aj po stop(), svetlá sa vrátia (daynight.js).
      flash = Math.max(0, flash - FLASH_DECAY * dt);
      setSkyGloom(gloom, flash);
      updateRain(dt);
      updateSpray(dt);
      updateBolts(dt);
      if (flashEl) flashEl.style.opacity = String(flash * 0.55);
      return;
    }
    // Plán úderov.
    strikeT -= dt;
    if (strikeT <= 0) strike();
    // Dvojitý blik.
    if (restrikeT >= 0) {
      restrikeT -= dt;
      if (restrikeT < 0) flash = Math.max(flash, 0.65);
    }
    // Obálka záblesku: svetlá (cez setSkyGloom) + DOM prekryv.
    flash = Math.max(0, flash - FLASH_DECAY * dt);
    // Svetlá, pozadie, hmla aj nočný tón oblohy zlepuje daynight.js — búrka jej
    // len vypočíta svoje prítmie a obálku záblesku.
    setSkyGloom(gloom, flash);
    updateRain(dt);
    updateSpray(dt);
    updateBolts(dt);
    if (flashEl) flashEl.style.opacity = String(flash * 0.55);
  }

  function resize() {
    // Dážď žije vo svetových súradniciach a prekryv je CSS `inset:0` —
    // pri resize netreba nič prepočítavať; len poistka, že prekryv kryje okno.
    if (flashEl) flashEl.style.inset = '0';
  }

  function dispose() {
    stop();
    gen++;
    clearTimers();
    if (rainPts) {
      scene?.remove(rainPts);
      rainPts.geometry.dispose();
      rainMat?.dispose();
      rainPts = null; rainPos = null; rainSpd = null; rainMat = null;
      rainVerts = null; rainTail = null;
    }
    if (sprayPts) {
      scene?.remove(sprayPts);
      sprayPts.geometry.dispose();
      sprayMat?.dispose();
      sprayPts = null; sprayPos = null; sprayVel = null; sprayLife = null; sprayMat = null;
    }
    for (const b of bolts) {
      scene?.remove(b.mesh);
      b.mesh.geometry.dispose();
      b.mesh.material.dispose();
    }
    bolts.length = 0;
    if (flashEl) { flashEl.remove(); flashEl = null; }
    // Svetlá/pozadie/hmla nechajú daynight.js — ten ich riadi aj po zrušení búrky.
    try { actx?.close?.(); } catch { /* noop */ }
    actx = null; stormMaster = null; rainGain = null; echoBus = null; noiseBuf = null;
    sampleBufs = []; samplesLoading = false;
    ready = false;
  }

  return {
    init, start, stop, update, resize, dispose,
    toggle() { if (active) stop(); else start(); },
    isActive() { return active; },
    setMuted(m) {
      muted = !!m;
      if (stormMaster && actx) stormMaster.gain.setTargetAtTime(muted ? 0 : THUNDER_MASTER, actx.currentTime, 0.1);
    },
  };
}
