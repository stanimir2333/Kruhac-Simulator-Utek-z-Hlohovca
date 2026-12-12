// src/main.js — boot: preloader → mapa (async) → svet (legacy poradie) → slučka.
// Ťažká práca až v krokoch init(), medzi krokmi yield → loading bar žije.
import * as THREE from 'three';
import { VERSION, PERF, CARS } from './core/config.js';
import { createState } from './core/state.js';
import { createEngine } from './core/engine.js';
import { createInput } from './core/input.js';
import { nextFrame } from './core/loader.js';
import { loadWorld, assertMapShape } from './world/mapData.js';
import { S } from './world/shared.js';
import { buildTextures, buildShared } from './world/textures.js';
// 3D modely (GLB): auto, stromy, lampy, lavičky, koše. Načítajú sa raz na
// začiatku bootu — buildery nižšie ich čítajú cez S.MODELS.
import { preloadModels } from './world/assetLoader.js';
import {
  buildWaterSamples, buildElevModel, buildRoadProfiles, buildRoundHeights,
  buildRouteSub, driveY, setHeightmap, pruneWaterLines, LANE_OFF,
} from './world/height.js';
import { computeBounds, buildGround } from './world/ground.js';
import {
  buildRoads, buildRoundabouts, buildRails, buildGreens, buildCemetery,
  buildRoute, routePose,
} from './world/roads.js';
import { buildRiver, initWater, updateWater, waterResize, setWaterQuality } from './world/water.js';
import { buildBridgeDetails } from './world/bridge.js';
import { buildBuildings, photoPreload } from './world/buildings.js';
import { buildVegInstanced, buildLampsTrees, snapVegetationToTerrain } from './world/nature.js';
import { buildShrubs } from './world/shrubs.js';
import { buildTireMarks, buildCrosswalks, initDynamicSkids, updateSkidMarks } from './world/decals.js';
import { applySurfaces, updateSurfaceWet, updatePuddleTime } from './world/surface.js';
import { buildProps, updateLampGlow } from './world/props.js';
import { initLeaves, updateLeaves } from './world/leaves.js';
import { initSnow, updateSnow } from './world/snow.js';
import { buildSkyDome, cullChunks } from './world/sky.js';
import { initDayNight, updateDayNight } from './world/daynight.js';
import { buildBridgeLights, updateBridgeLights } from './world/bridgelights.js';
import { cullLabels } from './world/labels.js';
import {
  buildPlayerMesh, syncMesh, disposeCarMesh, preloadCarModels, updatePlayerLights,
} from './world/cars.js';
import { NIGHT } from './fx/night.js';
import {
  createVehicle, updateVehicle, vehicleTelemetry, collideWorld, KMH_PER_MPS,
  setEngine as setPhysEngine, engineDef,
} from './physics/vehicle.js';
import { createTraffic, placeTraffic, updateTraffic, nearestRoute, buildCarMeshes, drawCars, setHorn, setMuted } from './ai/traffic.js';
// Polícia odstránená na želanie (bola len otravná): žiadne hliadky, heat ani ping.
import { loadRadioManifest, createRadio } from './audio/radio.js';
import { createSfx } from './audio/sfx.js';
import { createStormManager } from './weather/storm.js';
import { createBloom } from './fx/bloom.js';
import { updateSunShadow } from './fx/sunshadow.js';
import { settings, shadowTierR, setShadowDiag, saveSettings, syncSettingsUI, toggleSettings, wireMenuRTX, setDynScale, getDynScale, applyViewDist } from './ui/settings.js';
import { cheatKey, cheatCancel, cheatLocked, cheatTyping, isNoclip, updateNoclip } from './game/cheats.js';
import { wireSettingsUI } from './ui/settings.js';
import { updateDrift, updateDriftHUD, buildParticles, updateParticles, emitDriftSmoke, emitSparks, updateExhaustFlames, updateExhaustSmoke, loadDriftBest, resetDrift, DR } from './game/drift.js';
import {
  buildCheckpoints, missionReset, updateMissions, updateMissionHUD,
  updateBoostHUD, updateTurbo, toggleTurbo, turboActive, TURBO_TQ,
} from './game/missions.js';
import { buildPeter, updatePeter, peterTalk, peterReset, PETER } from './game/peter.js';
import { createOnFoot } from './game/onfoot.js';
import { createLabyrinth, labOpen } from './game/labyrinth.js';
import { createPreloader } from './ui/preloader.js';
import { createHUD } from './ui/hud.js';
import { createDashboard } from './ui/dashboard.js';
import { createEngineViz } from './ui/engineViz.js';
import { createMinimap, enableTiles } from './ui/minimap.js';
import { wireMenus } from './ui/menus.js';
import { wireGarage } from './ui/garage.js';
// Štýly ťahá <link> v index.html (Vite ich zbalí; natívny ESM by import CSS odmietol).

// Príznak pre index.html: modul sa naozaj rozbehol. Klasický skript v HTML
// podľa neho po 30 s zobrazí hlášku, keď sa hra nenačítala (unpkg/CDN, sieť).
// Nič v hre ho nečíta — je to len diagnostika pre používateľa.
globalThis.__kruhacBootStarted = true;

const pre = createPreloader();
const state = createState();
// Zvuk vzniká už pred bootom sveta: WebAudio kontext sa musí odomknúť V RÁMEČI
// kliknutia na tlačidlo mapy (autoplay politika prehliadača). Kontext sa vytvorí
// oneskorene, ale unlock() je bezpečný aj po tom (ensure() je idempotentný).
const sfx = createSfx();
const _v3 = new THREE.Vector3();
const _hWrap = { v: 0 };
const ROUTE_PROJECTION_INTERVAL = 1 / PERF.routeProjectionHz;
const HUD_INTERVAL = 1 / PERF.hudHz;
const FPS_STATS_INTERVAL = 1 / PERF.fpsHz;

async function boot(mapId, radioManifest) {
  mapId = mapId || 'hlohovec';
  pre.step(0.04, 'inicializujem renderer…');
  await nextFrame();
  const engine = createEngine(document.getElementById('game'));
  const { renderer, scene, camera, sun, fill } = engine;
  S.scene = scene;
  // Vernosť legacy vzhľadu: ACES + sRGB + tiene + hmla
  renderer.outputColorSpace = THREE.SRGBColorSpace;
  renderer.toneMapping = THREE.ACESFilmicToneMapping;
  // GTA IV expozícia: nebo nesmie byť vypálené do biela. 1,12 držalo horizont
  // na 1,0 aj s hmly a celý obraz pôsobil vyblednuto.
  renderer.toneMappingExposure = 1.0;
  // Anizotropia 16x je na mobilných GPU drahá a pri 1.5x DPR už nie je vidieť
// rozdiel voči 4x. Desktop ostáva na maxime (až 16x) pre ostré cesty v diaľke.
S.TEX_ANISO = Math.max(1, Math.min(S.LOW_END ? 2 : 16, renderer.capabilities.getMaxAnisotropy()));
  scene.background = new THREE.Color(S.SKY_HORIZON);
  // Hustejšia vzdušná perspektíva: diaľkové budovy sa strácajú v opare, ale
  // ulica do ~150 m zostáva ostrá (GTA IV drží čitateľný stred scény).
  scene.fog = new THREE.FogExp2(S.SKY_FOG, 0.0003);
  scene.environmentIntensity = 0.5;  // IBL: menej plošného svetla z oblohy
  // near 0.1 (nie 0.5): v prvej osobe je zbraň "viewmodel" 30 cm od očí —
  // pri near 0.5 by sa orezala. 24-bit depth buffer to znesie bez šumenia.
  camera.fov = 68; camera.near = 0.1; camera.far = 5000; camera.updateProjectionMatrix();
  sun.color.setHex(0xfff5e8); sun.intensity = 4.0;  // slop-newyork midday
  sun.position.set(S.SUN_OFF.x, S.SUN_OFF.y, S.SUN_OFF.z);
  sun.shadow.mapSize.set(2048, 2048);
  Object.assign(sun.shadow.camera, { left: -130, right: 130, top: 130, bottom: -130, near: 20, far: 600 });
  sun.shadow.camera.updateProjectionMatrix();
  scene.add(sun.target);

  const input = createInput();
  const hud = createHUD(state);
  const dash = createDashboard();
  const engineViz = createEngineViz();
  // PREPÍNAČ MOTORA ZANIKOL (B29): motor patrí typu auta (CARS[car].engine —
  // Octavia → 1.9 TDI, RX-7 → 4-ROTOR WANKEL). Výber auta má na starosti
  // garáž [G] (ui/garage.js), prepínanie všetkých vrstiev zvláda jediná
  // funkcia setEngineAll: naraz fyziku, zvuk, vizualizáciu aj budíky; otáčky
  // sa premapujú pomerom (r01), takže pri výmene za jazdy nepadnú na voľnobeh.
  // Auto sa dopĺňa až v kroku 3 (motorCtl.car), dovtedy sa prepína len profil.
  const motorCtl = { car: null };
  const setEngineAll = (id, silent) => {
    const next = id === 'wankel' ? 'wankel' : 'tdi';
    const prev = engineDef();
    let r01 = 0;
    if (motorCtl.car) {
      r01 = Math.max(0, Math.min(1, (motorCtl.car.rpm - prev.idle) / prev.range));
    }
    setPhysEngine(next);
    const E = engineDef();
    if (motorCtl.car) motorCtl.car.rpm = E.idle + r01 * E.range;
    try { sfx.setEngine?.(next); } catch (_e) { /* noop */ }
    try { engineViz.setEngine(next); } catch (_e) { /* noop */ }
    try { dash.setTachoMax(E.tachoMax, E.tachoMax / 100, E.tachoRed); } catch (_e) { /* noop */ }
    try { dash.setSpeedoMax(E.speedoMax, E.speedoTop, E.speedoStep); } catch (_e) { /* noop */ }
    settings.engine = next;
    try { saveSettings(); } catch (_e) { /* noop */ }
    try { syncSettingsUI(); } catch (_e) { /* noop */ }
    if (!silent) {
      hud.toast(next === 'wankel'
        ? 'Motor: 4-ROTOR WANKEL · 15000 ot · 325 km/h'
        : 'Motor: 1.9 TDI · 250 km/h');
    }
  };
  // Prepínač hudby [C] — len rádio ticho, motor/trúbenie/nárazy hrajú ďalej.
  // Zdieľaný medzi klávesou, #music-btn v topbare a tlačidlom v nastaveniach
  // (to volá ctx.audio.toggleMusic). Rádio sa dopĺňa až v kroku 4.
  const musicCtl = { radio: null };
  const syncMusicBtn = () => {
    const b = document.getElementById('music-btn');
    if (b) b.textContent = state.musicOn ? 'HUDBA: ON [C]' : 'HUDBA: OFF [C]';
  };
  const toggleMusic = () => {
    state.musicOn = !state.musicOn;
    settings.music = state.musicOn ? 1 : 0;
    // Voliteľné reťazenie: pri namiešaní starých/new súborov z cache (Pages
    // bez hashov) môže sfx/rádio ešte nemať nové metódy — vtedy sa prepne aspoň
    // stav, label a toast a po čerstvom načítaní už všetko.
    try { sfx.setMusicMuted?.(!state.musicOn); } catch (_e) { /* noop */ }
    try { musicCtl.radio?.setMusicOn?.(state.musicOn); } catch (_e) { /* noop */ }
    try { saveSettings(); } catch (_e) { /* noop */ }
    try { syncSettingsUI(); } catch (_e) { /* noop */ }
    syncMusicBtn();
    hud.toast(state.musicOn ? 'Hudba: ZAP. (Q/E prepína stanicu)' : 'Hudba: VYP. (motor a zvuky hrajú)');
  };
  wireMenus(state, engine, hud);
  // bloom composer + nastavenia (ešte pred svetom — pixelRatio ovplyvňuje build textúr)
  // Ray tracing (SSR, contact shadows, SSGI) beží v bloom composer pipeline
  const bloom = createBloom(renderer, scene, camera, sun);
  engine.setRenderOverride(() => bloom.render());
  engine.onResizeExtra(() => bloom.resize());
  const settingsCtx = {
    renderer, scene, camera, sun, engine,
    bloom: {
      setMode: (m) => bloom.setMode(m),
      setRTEnabled: (v) => bloom.setRTEnabled(v),
      getRTEnabled: () => bloom.getRTEnabled(),
      setRTQuality: (q) => bloom.setRTQuality(q),
      getRTQuality: () => bloom.getRTQuality(),
      // Zmena rozlíšenia (applyPR) musí prejsť aj do composera — inak zostane
      // na starom rozlíšení, kým sa nezmení veľkosť okna.
      resize: () => bloom.resize(),
      estimateVRAM: () => bloom.estimateVRAM(),
    },
    water: { setQuality: (q) => setWaterQuality(q) },
    audio: {
      setBalance: (v) => sfx.setBalance(v),
      setMusicMuted: (m) => sfx.setMusicMuted(m),
      toggleMusic: () => toggleMusic(),
    },
  };
  wireSettingsUI(settingsCtx, (m) => hud.toast(m));

  // ---------- ADAPTÍVNY VÝKON ----------
  // Slabé GPU (iGPU, 4K monitor) neudrží fps cap a dovtedy sa nič nedialo.
  // Engine raz za 2 s pošle priemerný RAW interval snímku; po 3 po sebe
  // idúcich pomalých vzorkách sa postupne zníži render škála, potom RT.
  // Nikdy sa nevracia nahor — návrat by spôsobil osciláciu (16 → 22 → 16 ms).
  // Na stroji, ktorý cap drží, sa hook nezopne ani raz.
  let perfSlow = 0, perfStep = 0;
  engine.setPerfHook((avgMs) => {
    const target = 1000 / Math.max(30, Number(settings.fps) || 60);
    if (avgMs < target * 1.18) { perfSlow = 0; return; }
    if (perfStep >= 4) return;
    perfSlow++;
    if (perfSlow < 3) return;
    perfSlow = 0;
    perfStep++;
    if (perfStep === 1) setDynScale(0.85);
    else if (perfStep === 2) setDynScale(0.7);
    else if (perfStep === 3) {
      // Draw calls a vrcholy: skrátenie dohľadnosti je jediný lever, ktorý
      // naozaj uberie z GPU aj z CPU (menej objektov v scéne).
      settings.dist = Math.max(120, Math.round(settings.dist * 0.72));
      applyViewDist(settingsCtx);
      waterResize();
    } else {
      bloom.setRTQuality(Math.max(0, bloom.getRTQuality() - 1));
      setDynScale(0.6);
    }
    hud.toast(`VÝKON: znížil som kvalitu (${perfStep}/4) — ${Math.round(getDynScale() * 100)} % rozlíšenie`);
  });
  // Uložené auto z localStorage (settings.car; engine je odvodený atribút) —
  // createVehicle potom štartuje na správnom voľnobehu.
  setEngineAll(settings.engine, true);

  // Dotykové ovládanie: #touch má v CSS display:none a objaví sa len cez .on,
  // ktoré nikto nepridával — pedále aj šípky teda nikdy neboli viditeľné.
  // body.touch navyše presúva #set-btn/#meters/#noclip/#mission/#drift (styles.css),
  // takže bez nej sa na mobile panely navzájom prekrývajú.
  if (S.IS_MOBILE) {
    document.body.classList.add('touch');
    document.getElementById('touch')?.classList.add('on');
  }

  // 1) MAPA + vrstvy z nového OSM exportu + výšková mapa (všetko async s progresom)
  pre.step(0.08, 'sťahujem mapu Hlohovca…');
  const { osm, fallback, dem } = await loadWorld((p, msg) =>
    pre.step(0.08 + p * 0.22, msg ?? `mapa ${(p * 100) | 0} %`), mapId);
  assertMapShape(osm);
  S.osm = osm;
  state.map = osm;
  if (fallback) hud.toast('OFFLINE mapa — spusti `npm run dev` pre plné mesto');

  // 2) SVET v legacy poradí (každý krok yieldne → bar žije)
  const step = async (p, msg) => { pre.step(p, msg); await nextFrame(); };
  // Časovanie ťažkých krokov do konzoly — každý je jediný blokujúci úsek,
  // teda bez čísel netušíme, ktorý sťojí polovicu bootu.
  const _now = () => performance.now();
  let _bt = _now();
  const beat = (name) => { const n = _now(); console.log("[boot] " + name + " " + (n - _bt).toFixed(0) + " ms"); _bt = n; };
  await step(0.32, 'textúry…');       buildTextures(); beat('textúry');
  await step(0.40, 'materiály…');     buildShared(); beat('materiály');
  // Modely musia byť hotové skôr, než sa začne stavať vegetácia a mobiliár.
  // Chýbajúci .glb (file://) nespadne — slot sa vykreslí ako drôtený box.
  await step(0.41, '3D modely…');     await preloadModels(); beat('3D modely');
  // S.GB MUSÍ byť známy pred všetkým, čo si staví vlastnú priestorovú mriežku.
  // Bolo to poradie chybné a nikto si to nevšimol, lebo zlyhanie je tiché:
  //   buildWaterSamples() -> S.WGRID.nx = ceil(0/cs) = 0  => riverCarveAt()
  //     nikdy nenašiel žiadny bod, koryto Váhu sa do terénu VYKRESLILO a hladina
  //     vody ležala pod zemou,
  //   buildRoadProfiles() -> S.RDG.nx = 0 => roadCorridorAt() nič nenašiel,
  //     takže vozovka sa nikdy neuhla do terénu (terén hodil popod ňou).
  // Obe mriežky sú teraz postavené nad skutočným rozsahom mapy.
  await step(0.42, 'rozsah mapy…');   computeBounds(); setHeightmap(dem); beat('rozsah mapy + DEM');
  await step(0.44, 'trasa…');         buildRoute(); beat('trasa');
  await step(0.47, 'koryto Váhu…');   pruneWaterLines(); buildWaterSamples(); beat('koryto');
  await step(0.50, 'výškový model…'); buildRouteSub(); buildElevModel(); beat('výškový model');
  await step(0.55, 'profily ciest…'); buildRoadProfiles(); buildRoundHeights(); beat('profily ciest');
  await step(0.60, 'terén…');         buildGround(); beat('terén');
  await step(0.68, 'cesty…');         buildRoads(); beat('cesty');
  // Mostná infraštruktúra (zvodidlá, zábradlie, piliere, nosníky, lampy) —
  // potrebuje S.DECK_Y z buildElevModel a trasu z buildRoute, obe už existujú.
  await step(0.685, 'most…');         buildBridgeDetails(scene); beat('most');
  await step(0.69, 'decality: tire marks + crosswalks…');
  buildTireMarks(); buildCrosswalks(); initDynamicSkids(); beat('decality');
  await step(0.71, 'kruháče…');       buildRoundabouts(); beat('kruháče');
  await step(0.73, 'Váh…');           buildRiver(); beat('Váh');
  await step(0.75, 'koľaje + zeleň…'); buildRails(); buildGreens(); buildCemetery(); beat('koľaje + zeleň');
  await step(0.80, 'budovy…');        await photoPreload(); buildBuildings(); beat('budovy');
  await step(0.86, 'stromy + lampy…'); buildLampsTrees(); buildVegInstanced(); snapVegetationToTerrain(); beat('vegetácia');
  // Záhonky GTA SA: zelená vedľa ciest (hlavná trasa + komunálne križnice), jeden InstancedMesh
  buildShrubs();
  // Odrázy povrchov podľa materiálu + kaluže: až teraz existujú VŠETKY
  // materiály (vegCrown z vegetácie, propMetal z mobiliáru), takže profil
  // drsnosti a envMapIntensity sa aplikuje na celý svet naraz.
  await step(0.87, 'odrazy povrchov…'); applySurfaces(); beat('odrazy povrchov');
  // MOBILIÁR: lavičky, lampy, koše, stĺpy, zastávky, ploty… (viac poly).
  await step(0.88, 'mobiliár…'); buildProps(); beat('mobiliár');
  // DÚHOVÉ SVETLÁ MOSTA (Caramelldansen): potrebuje S.bridgeS0/S1 (buildRoute),
  // výšky decku (buildGround + buildElevModel) aj S._v1/_hWrap scratch.
  await step(0.89, 'svetlá mosta…'); buildBridgeLights(scene); beat('svetlá mosta');
  // PADAJÚCE LISTY: pool inštancií, ktoré sa rodia v korunách blízkych stromov.
  initLeaves(scene);
  initSnow(scene);
  await step(0.90, 'efekty + misie…');
  buildParticles(scene);
  buildCheckpoints();
  buildPeter();
  missionReset();
  peterReset();
  loadDriftBest();
  enableTiles();
  await step(0.90, 'obloha…');        const skyDome = buildSkyDome(scene, renderer);
  // DEŇ/NOC: cyklus (celý deň = 10 min) — jediný vlastník svetiel/oblohy.
  // cheatmi DENNY/NOCNY/STOPCAS sa dá fázu nastaviť alebo zamrznúť.
  initDayNight({ scene, sun, fill });
  engine.onResizeExtra(() => waterResize());

  // 3) AUTÁ (predtym nacitaj 3D modely aut)
  await step(0.915, 'modely aut…');
  await preloadCarModels();
  await step(0.92, 'autá…');
  routePose(8, _v3, _hWrap, LANE_OFF);
  const car = createVehicle({ x: _v3.x, z: _v3.z });
  motorCtl.car = car; // pre pomerné premapovanie otáčok pri výmene auta v garáži
  car.h = _hWrap.v;
  car.y = driveY(car.x, car.z, 8, LANE_OFF);
  let playerS = 8;
  state.player.x = car.x; state.player.z = car.z; state.player.h = car.h;
  let playerMesh = buildPlayerMesh(state.player.color, settings.car); // GARÁŽ: id z localStorage
  scene.add(playerMesh.group);
  // GARÁŽ: výmena auta hráča (mesh + motor podľa typu auta). Kolízny OBB
  // (CAR_HW/CAR_HL vo vehicle.js) zostáva zdieľaný — obidve autá sú podstatne
  // podobných rozmerov, takže sa fyzickej kolízie nedotkáme.
  const setPlayerCar = (id, silent = false) => {
    const def = CARS[id];
    if (!def || settings.car === id) return; // rovnaké auto → nič nerob
    settings.car = id;
    setEngineAll(def.engine, silent); // motor patrí typu auta (fyzika, zvuk, budíky)
    scene.remove(playerMesh.group);
    disposeCarMesh(playerMesh); // len materiály (geometrie sú zdieľané medzi autami)
    playerMesh = buildPlayerMesh(state.player.color, id);
    scene.add(playerMesh.group);
    try { saveSettings(); } catch (_e) { /* noop */ }
    try { syncSettingsUI(); } catch (_e) { /* noop */ }
    if (!silent) {
      const E = engineDef();
      hud.toast(`Auto: ${def.name} · motor ${E.name} · ${Math.round(E.vmax * KMH_PER_MPS)} km/h`);
    }
  };

  const traffic = createTraffic(26);
  placeTraffic(traffic, playerS, S.routeLen);
  buildCarMeshes(); // instancie civilistov (farby z ALL_CARS, potrebuje buildShared)
  setHorn(() => sfx.honk());
  setMuted(state.muted);

  state.police = null;
  const minimap = createMinimap(state, { traffic, peter: PETER });

  // PEŠO (vystúpenie z auta): chôdza kolíziou s budovami/autami, kamera, zbrane
  // a chodci. Až tu — potrebuje S.BX/S.BGRID (budovy), S.townRoads (chodci)
  // aj ALL_CARS (zásahy do áut), ktoré vznikajú vyššie.
  const onfoot = createOnFoot({
    scene, camera, car, input, renderer, sfx,
    // Citlivosť pohľadu z nastavení (settings.sens) — živá hodnota.
    sens: () => settings.sens,
    // pauza = nastavenia / veľká mapa / skrytý tab: myš smie otáčať pohľadom
    // len počas hry (inak sa pohľad zmení pod prekrytím a po zavretí menu je
    // posunutý, "ako keby išiel opačne").
    paused: () => state.paused,
    toast: (m) => hud.toast(m),
  });

  // LABYRINT — dvere pred kostolom sv. Michala: fullscreen iframe s tatrou.
  // Vstup (blízkosť portálu, pešo aj autom) = pauza sveta; výhra alebo
  // "SPÄŤ DO HLOHOVCA" (postMessage z iframe) = návrat presne na miesto,
  // kde svet zamrzol — hráč aj auto ostávajú pri dverách.
  const lab = createLabyrinth({
    scene, car,
    onFoot: () => onfoot.active,
    onEnter: () => {
      // Pointer lock MUSÍ klesnúť — inak by myš ostala zamknutá v hlavnej hre
      // a hráč by nemohol kliknúť do iframe (štart labirintu).
      if (document.pointerLockElement) document.exitPointerLock?.();
      state.paused = true;
      hud.toast('Dvere do labirintu sa otvorili…', 2600);
    },
    onLeave: (won) => {
      state.paused = false;
      car.speed = 0; // po labirinte nech auto neodíde samo starou rýchlosťou
      hud.toast(won ? 'LABYRINT VYRIEŠENÝ ✔ · si späť v Hlohovci' : 'Si späť v Hlohovci · labirint čaká', 3200);
    },
  });

  // GARÁŽ [G] — menu výberu auta so štatistikami. Motor patrí typu auta, takže
  // apply → setPlayerCar vymení mesh aj profil motora v jednom kroku.
  const garage = wireGarage(state, hud, { apply: setPlayerCar, carId: () => settings.car });
  // Nastavenia: tlačidlo AUTO · GARÁŽ otvára garáž — najprv zavri panel
  // nastavení, aby neboli otvorené oba overlaye naraz.
  document.getElementById('set-car-open')?.addEventListener('click', () => {
    toggleSettings(false);
    garage.open();
  });

  // Odraz Váhu až PO autách (mirror vrstva musí vidieť aj meshe áut, ako v monolite).
  // + zosynchronizuj materiál s uloženou kvalitou (boot inak nechá shader aj pri VYP).
  await step(0.93, 'odraz Váhu…');
  initWater(renderer, scene, camera, skyDome, settings.water);
  setWaterQuality(settings.water);

  // Búrka (blesky + dážď + hromy + mokré cesty) — štartuje sa klávesou [B].
  const storm = createStormManager();
  storm.init({ scene, camera, sun });
  storm.setMuted(state.muted);
  engine.onResizeExtra(() => storm.resize());

  // 4) AUDIO (len manifest; mp3 až po geste)
  await step(0.95, 'rádio…');
  const bgmEl = document.getElementById('bgm');
  const radio = createRadio(bgmEl);
  musicCtl.radio = radio;
  sfx.attachRadio(bgmEl);
  // Manifest už máme z loadingu (ak sa podarilo) — inak ho stiahneme teraz.
  if (radioManifest && Array.isArray(radioManifest.list) && radioManifest.list.length) {
    radio.setList(radioManifest.list, radioManifest.base);
  } else {
    loadRadioManifest().then(({ list, base }) => radio.setList(list, base));
  }
  // Uložená voľba hudby (settings.music z localStorage) sa uplatní na obe
  // vrstvy: zisk rádia v sfx aj pauza <audio> elementu.
  state.musicOn = settings.music !== 0;
  sfx.setMusicMuted(!state.musicOn);
  radio.setMusicOn(state.musicOn);
  syncMusicBtn();
  const unlock = () => { sfx.unlock(); };
  addEventListener('pointerdown', unlock, { once: true });
  addEventListener('keydown', unlock, { once: true });
  // Stanica 1 už hrá z loading screen-u (main.js spustil ju po kliku na mapu).
  // Tu ju nereštartujeme — len zosynchronizujeme index, ak ešte nie je nastavený.
  try {
    const already = bgmEl.src && radioManifest && radioManifest.list && radioManifest.list.length
      && bgmEl.src.indexOf(String(radioManifest.list[0].file).replace(/^audio\//, '')) !== -1;
    if (!already) radio.play(0);
  } catch { radio.play(0); }

  // Prepínač zvuku [X] — zdieľaný medzi klávesou a tlačidlom #snd-btn, ktoré
  // malo pointer-events:auto a kurzor, ale NEMALO žiadny handler (klikal sa do
  // prázdna). Teraz obidve cesty volajú toto.
  const syncSndBtn = () => {
    const b = document.getElementById('snd-btn');
    if (b) b.textContent = state.muted ? 'ZVUK: OFF [X]' : 'ZVUK: ON [X]';
  };
  const toggleMute = () => {
    state.muted = !state.muted;
    sfx.setMuted(state.muted);
    setMuted(state.muted);
    storm.setMuted(state.muted);
    syncSndBtn();
  };
  document.getElementById('snd-btn')?.addEventListener('click', toggleMute);
  syncSndBtn();
  // Hudba [C] — rovnaký vzor ako zvuk: klávesa aj klikateľný topbar.
  document.getElementById('music-btn')?.addEventListener('click', () => toggleMusic());

  // Búrka [B] aj cheat BURKA — jedna cesta, nech sa stav hlási vždy rovnako.
  const toggleStorm = () => {
    storm.toggle();
    hud.toast(storm.isActive() ? 'BÚRKA: ZAP. [B] — blesky, dážď, mokrá vozovka' : 'BÚRKA: VYP. [B] — cesty schnú');
  };

  // klávesové skratky mimo input.js + cheat-kódy (GTA štýl: písanie hocikde)
  const cheatApi = {
    car, toast: (m) => hud.toast(m),
    playing: () => state.started && !state.paused,
    onWarp: () => { playerS = nearestRoute(car.x, car.z).s; },
    toggleStorm,
  };
  addEventListener('keydown', (e) => {
    // Labirint otvorený: klávesy patria iframe (štart/esc tatry) — žiadne
    // skratky, cheat buffer ani R reštart nesmú bežať pod overlayom.
    if (labOpen()) return;
    // cheat buffer: písmená a–z (WASD šliapu ďalej, pohyb sa nikdy nefiltruje)
    if (!e.repeat && e.key && e.key.length === 1 && /[a-zA-Z]/.test(e.key)) {
      cheatKey(e.key.toLowerCase(), cheatApi);
    } else if (!e.repeat && cheatTyping()) {
      cheatCancel(); // iná klávesa zruší písanie kódu
    }
    const typing = cheatLocked();
    // Pešo: 1–5 zbraň, R prebiť, ENTER vystúpiť/nastúpiť — pred ostatnými
    // skratkami (inak by R reštartoval hru a Enter nič nerobil). Enter v aute
    // vystúpi; ENTER pešo pri aute nastúpi.
    if (!typing && state.started && !state.paused && onfoot.handleKey(e.code)) return;
    if (e.code === 'KeyH' && state.started && !typing) sfx.honk();
    if (e.code === 'KeyQ' && !typing) radio.prev();
    if (e.code === 'KeyE' && !typing && !isNoclip()) radio.next();
    if (e.code === 'KeyF' && state.started && !typing) {
      peterTalk({ car, toast: (m) => hud.toast(m) });
    }
    if (e.code === 'KeyT' && state.started && !typing) toggleTurbo((m) => hud.toast(m));
    if (e.code === 'KeyV' && state.started && !typing) {
      hud.toast(engineViz.toggle() ? 'Motor: SLOW-MO vizualizácia ×0,08' : 'Motor: vizualizácia v reálnych otáčkach');
    }
    if (e.code === 'KeyX' && !typing) toggleMute();
    if (e.code === 'KeyC' && !typing) toggleMusic();
    if (e.code === 'KeyG' && !typing) garage.toggle(); // GARÁŽ (auto + motor v ňom)
    if (e.code === 'KeyB' && !typing) toggleStorm();
    if (e.code === 'KeyR' && state.started && !typing) {
      routePose(8, _v3, _hWrap, LANE_OFF);
      Object.assign(car, { x: _v3.x, z: _v3.z, h: _hWrap.v, speed: 0, temp: 0.2, stress: 0, fuel: 1, trip: 0 });
      playerS = 8;
      resetDrift();
      missionReset();
      peterReset();
      dash.selfTest();
      hud.toast('Reštart na štarte kolóny. Nádrž dotankovaná.');
    }
    if (e.code === 'F3') {
      e.preventDefault();
      bloom.setMode((bloom.getMode() + 1) % 3);
      hud.toast('Bloom: ' + ['VYP.', 'SLABÝ', 'JASNÝ'][bloom.getMode()]);
    }
  });
  // #radio-prev / #radio-next mali pointer-events:auto ako klikateľné, ale žiadny
  // handler — myšou sa nedalo prepnúť stanicu (fungovalo len Q/E). Obidve
  // tlačidlá teraz volajú tie isté metódy rádia ako klávesy.
  document.getElementById('radio-prev')?.addEventListener('click', () => radio.prev());
  document.getElementById('radio-next')?.addEventListener('click', () => radio.next());
  // mobil / myš: klik na Petra = to isté ako [F]
  document.getElementById('peter')?.addEventListener('click', () => {
    if (state.started && !state.paused) peterTalk({ car, toast: (m) => hud.toast(m) });
  });
  // bigmap (src/ui/menus.js) tiež nastavuje state.paused; tento príznak hovorí,
// či pauzu spôsobil samotný tab — inak by sa hra odomkla aj pri otvorenej mape.
  let pausedByTab = false;
  // Skrytý tab = pauza (motor stíchne, svet nespadne do chaosu).
  // Návrat do tabu odomyká IBA ak pauzu spôsobil samotný tab — ak je práve otvorená
  // veľká mapa (tá tiež nastavuje state.paused), hra musí zostať stáť.
  document.addEventListener('visibilitychange', () => {
    if (!state.started) return;
    if (document.hidden && !state.paused) {
      state.paused = true;
      pausedByTab = true;
      hud.toast('PAUZA — vráť sa do tabu.');
    } else if (!document.hidden && pausedByTab) {
      pausedByTab = false;
      // Ak je otvorený labirint (ten drží pauzu sám), tab návrat neodomkne.
      if (!lab.isOpen()) state.paused = false;
    }
  });

  // 5) SLUČKA
  await step(0.97, 'hotovo ✔');
  await nextFrame();
  let hudAcc = 1, slowAcc = 0, fpsAcc = 0, fpsN = 0;
  let playerLat = 0; // priečna odchýlka od osi trasy (pre mostovku)
  const camPos = new THREE.Vector3(_v3.x - Math.sin(car.h) * 9, car.y + 3.5, _v3.z - Math.cos(car.h) * 9);
  camera.position.copy(camPos);

  // ---- NULOVÉ ALOKÁCIE V SLUČKE --------------------------------------------
  // Callback-y a options-objekty sa STAVUJÚ RAZ tu, nie každý snímok: pri 150 FPS
  // capu to bolo ~900 odpadných objektov/s len na `{…}` a `(m) => …` v ticku.
  const toastFn = (m) => hud.toast(m);
  const missionApi = {
    car, playerS: 0, routeLen: S.routeLen,
    toast: toastFn,
    onWin: (m) => hud.toast(m || 'MISIA SPLNENÁ ✔'),
    onFail: (m) => hud.toast(m || 'Misia zlyhala'),
  };
  const peterApi = { toast: toastFn, started: false };
  // Telemetria z updateVehicle je modulový scratch (vehicle.js TEL) — `tel` je
  // len alias naň, žiadna alokácia.
  let tel = vehicleTelemetry();

  engine.onTick((dt, t) => {
    state.time = t;
    S.UNI.time.value = t; // vietor v korunách (src/world/nature.js), jedna uniforma
    // Mokrosť povrchov (src/world/surface.js): búrka nastavuje cieľ, prechod
    // do mokra/do sucha je plynulý. Beží aj v menu — mokré cesty nechajú vyschnúť.
    updateSurfaceWet(dt);
    updatePuddleTime(dt); // animácia vĺn na kalužách
    // Padajúce listy: rodia sa v korunách stromov okolo kamery.
    updateLeaves(dt, camera.position.x, camera.position.z);
    if (!state.started || state.paused) {
      // menu orbitka okolo štartu
      const a = t * 0.12;
      camera.position.set(car.x + Math.sin(a) * 26, car.y + 10, car.z + Math.cos(a) * 26);
      camera.lookAt(car.x, car.y + 2, car.z);
      syncMesh(playerMesh, car.x, car.y, car.z, car.h, 0, 0, car.pitch, car.roll, car.steer);
      engineViz.update(car.rpm, dt);
      return;
    }

    // — hráč: pešo (chôdza + zbrane, auto stojí) alebo za volantom (fyzika,
    //   turbo, noclip). Pešia vetva beží PRED dopravou, tá ide s foot pozíciou.
    const walking = onfoot.active;
    let impact = 0;
    if (walking) {
      onfoot.updateActive(dt);
      Object.assign(state.player, {
        x: onfoot.foot.x, y: onfoot.foot.y, z: onfoot.foot.z, h: onfoot.foot.h,
        speed: 0, temp: car.temp, stress: car.stress, rpm: 0, gear: 0,
        fuel: car.fuel, trip: car.trip, odo: car.odo, oilT: car.oilT,
      });
      engineViz.update(0, dt);
    } else {
      car.vmax = turboActive() ? engineDef().turboVmax : engineDef().vmax;
      updateTurbo(dt, toastFn);
      tel = vehicleTelemetry();
      tel.kmh = Math.abs(car.speed) * KMH_PER_MPS;
      tel.drifting = false;
      tel.accel = 0;
      if (isNoclip()) {
        updateNoclip(dt, car, input);
      } else {
        // Skutočná priečna odchýlka od trasy: mostovka platí len ±7 m od osi
        // (s lat=0 by deckBlend dvíhal auto do nekonečna do strán).
        const gy = driveY(car.x, car.z, playerS, playerLat);
        tel = updateVehicle(car, input, dt, gy, turboActive() ? TURBO_TQ : 1);
        impact = collideWorld(car, traffic.cars);
      }
      car.stress = Math.max(0, Math.min(1, car.stress + impact * 0.03 - dt * 0.02));
      if (impact > 0.15) {
        sfx.crash(Math.min(1, impact / 6));
        if (impact > 1.2) {
          emitSparks(car.x, car.y + 0.6, car.z, Math.min(24, (impact * 2) | 0));
          car.oilT = 2.5; // olejka bliká po tvrdej rane
        }
      }
      // — drift + častice —
      updateDrift(dt, car, input);
      if (tel.drifting) emitDriftSmoke(car);
      // Dynamické gumové stopy: drift, ručná brzda alebo tvrdé brzdenie.
      if (!isNoclip()) {
        updateSkidMarks(car, tel.drifting ||
          (Math.abs(car.speed) > 4 && (input.handbrake() || input.brake() > 0.5)));
      }
      Object.assign(state.player, {
        x: car.x, y: car.y, z: car.z, h: car.h, speed: car.speed,
        temp: car.temp, stress: car.stress, rpm: car.rpm, gear: car.gear,
        fuel: car.fuel, trip: car.trip, odo: car.odo, oilT: car.oilT,
      });
      engineViz.update(car.rpm, dt);
      // Chodci žijú aj za volantom (chôdza po chodníkoch okolo áut).
      onfoot.updateAmbient(dt, car.x, car.z, isNoclip() ? null : car);
    }
    updateParticles(dt);

    // Pešo je ohniskom sveta chodec, inak auto (dážď, tiene, culling, kamera).
    const focusX = walking ? onfoot.foot.x : car.x;
    const focusY = walking ? onfoot.foot.y : car.y;
    const focusZ = walking ? onfoot.foot.z : car.z;

    // — dvere do labirintu: blízkosť portálu spustí iframe (pešo aj autom) —
    lab.update(dt, focusX, focusZ);

    // — projekcia na trasu (10 Hz): s + priečna odchýlka pre mostovku —
    slowAcc += dt;
    if (slowAcc > ROUTE_PROJECTION_INTERVAL) {
      slowAcc = 0;
      const nr = nearestRoute(focusX, focusZ);
      playerS = nr.s;
      // lat = priemet do pravého smeru trasy (routePose: posun = (-cos h, +sin h) * L)
      playerLat = -(focusX - nr.x) * Math.cos(nr.h) + (focusZ - nr.z) * Math.sin(nr.h);
      // ciel misie: koniec trasy (pešo sa misia neplní — auto stojí)
      if (!walking && playerS > S.routeLen - 25 && !state.finished) {
        state.finished = true; state.started = false;
        sfx.win();
        const mins = Math.floor(state.time / 60), secs = Math.floor(state.time % 60);
        const km = (car.odo / 1000).toFixed(1);
        document.getElementById('end-title').textContent = 'UŠIEL SI!';
        document.getElementById('end-sub').textContent = 'Hlohovec ostal v spätnom zrkadle.';
        // #end-text / #end-stats boli v HTML od začiatku prázdne a nikto ich
        // neplnil — pri víťazstve ostali prázdne. Vyplnené aspoň so súhrnom.
        document.getElementById('end-text').textContent =
          'Prešiel si celú trasu 513 z Hlohovca von z mesta.';
        document.getElementById('end-stats').innerHTML =
          `ČAS <b>${mins}:${String(secs).padStart(2, '0')}</b><br>` +
          `NAJAZD <b>${km} km</b><br>` +
          `NÁDRŽ <b>${Math.round(car.fuel * 100)} %</b><br>` +
          `DRIFT REKORD <b>${Math.round(DR.best)}</b>`;
        document.getElementById('ov-end')?.classList.remove('hidden');
      }
    }

    // — doprava + misie + Peter (options-objekty hotové od štantu, vidri vyššie) —
    updateTraffic(traffic, dt, state.player, playerS, S.routeLen);
    missionApi.playerS = playerS;      // playerS je `let` — poloha beží
    peterApi.started = state.started;
    // Pešo sa misie nehodnotia (auto stojí, únik pokračuje až za volantom).
    if (!walking) updateMissions(dt, missionApi);
    updatePeter(dt, t, car, peterApi);
    // Otáčkový pomer z aktívneho profilu (TDI 900–8000 / wankel 1100–15000).
    // Pešo motor mlčí (setEngineActive ho stlmil pri vystúpení).
    const rpm01 = (car.rpm - engineDef().idle) / engineDef().range;
    if (!walking) {
      sfx.engine(rpm01, input.throttle());
      // Plamene z výfuku pri pustení plynu (len hráč, nie ghost-cam;
      // wankel strieľa výraznejšie).
      if (!isNoclip()) {
        updateExhaustFlames(dt, car, input.throttle(), rpm01, engineDef().id === 'wankel' ? 1.7 : 1);
        // Sivý dym z výfuku: pri plyne hustejší, v kolóne jemný obláčik.
        updateExhaustSmoke(dt, car, input.throttle(), Math.abs(car.speed));
      }
    }

    // — meshe —
    if (playerMesh.bodyMat.color.getHex() !== state.player.color) {
      playerMesh.bodyMat.color.setHex(state.player.color);
    }
    syncMesh(playerMesh, car.x, car.y, car.z, car.h, car.speed, dt, car.pitch, car.roll, car.steer);
    // Reflektory (kužele) + žiara brzdoviek/spätných svetiel — noc aj deň.
    const brakingViz = !walking &&
      (input.brake() > 0.05 || (Math.abs(car.speed) > 0.5 && input.throttle() < 0.06));
    updatePlayerLights(playerMesh, NIGHT.value, brakingViz, !walking && car.speed < -0.3, camera.position);
    drawCars(); // všetky AI autá naraz (instancie + brzdové svetlá)
    updateLampGlow(); // jantárové škvrny pod lampami — len v noci (fx/night.js)

    // voda: vlny + fade odrazu + throttlovaný plánový odraz (pred renderom)
    updateWater(dt, settings.dist);
    updateSnow(dt, camera);

    // búrka: dážď okolo auta + blesky + hromy + prítmie (za pauzou sa nevolá —
    // tick sa vrátil skôr, takže dážď pri pauze stojí rovnako ako zvyšok sveta)
    storm.update(dt, walking ? onfoot.foot : car);
    // deň/noc: beh cyklu (10 min) + aplikácia svetiel/oblohy. Musí ísť PO
    // storm.update — zlepuje aj prítmie búrky, ktoré storm nastavil setSkyGloom.
    updateDayNight(dt);
    // dúhové svetlá mosta + Caramelldansen do rytmu pesničky (hráč pri moste)
    updateBridgeLights(dt, t, focusX, focusZ, playerS, playerLat, state.muted, toastFn);

    // dynamické tiene: frustum cestuje s hráčom (RT toggle v nastaveniach)
    if (settings.rt) {
      const diag = updateSunShadow(sun, focusX, focusY, focusZ, settings.dist, shadowTierR(), t);
      if (diag) setShadowDiag(diag.texel, diag.depth);
    }
    // distance culling: chunky (budovy + vegetácia) a blízke štítky, oboje 2 Hz.
    // Obe boli naplnené, ale nikdy neprefiltrované — mení len .visible, teda
    // frustum culling aj fyzika (S.BX/S.BF) ostávajú nedotknuté.
    cullChunks(focusX, focusZ, t);
    cullLabels(focusX, focusZ, t);

    // — kamera (naháňačka s vyhladením); pešo si kameru riadi onfoot sám —
    if (!walking) {
      const fx = Math.sin(car.h), fz = Math.cos(car.h);
      const speed = Math.abs(car.speed || 0);
      // vzdialenosť kamery za autom rastie s rýchlosťou (cinematic, GTA štýl)
      const dist = 8 + Math.min(6, speed * 0.06);
      const height = 3.2 + Math.min(1.4, speed * 0.012);
      const lookAhead = 6 + Math.min(4, speed * 0.04);
      const k = Math.min(1, 3.2 * dt);
      const ty = car.y + height;
      camPos.x += (car.x - fx * dist - camPos.x) * k;
      camPos.y += (ty - camPos.y) * Math.min(1, 2.4 * dt);
      camPos.z += (car.z - fz * dist - camPos.z) * k;
      camera.position.copy(camPos);
      camera.lookAt(car.x + fx * lookAhead, car.y + 1.5, car.z + fz * lookAhead);
      // jemné FOV závislé od rýchlosti (dynamické zrýchlenie)
      const targetFov = 68 + Math.min(8, speed * 0.05);
      camera.fov += (targetFov - camera.fov) * Math.min(1, 2.0 * dt);
      camera.updateProjectionMatrix();
    }

    // — HUD (5 Hz) —
    hudAcc += dt;
    if (hudAcc > HUD_INTERVAL) {
      hudAcc = 0;
      hud.update(dt, t, playerS, S.routeLen, osm);
      dash.update(state.player, dt);
      updateDriftHUD();
      updateMissionHUD(car);
      updateBoostHUD();
    }
    minimap.update(dt); // 20 Hz throttle (pozri createMinimap.update)
    fpsAcc += dt; fpsN++;
    if (fpsAcc > FPS_STATS_INTERVAL) {
      const el = document.getElementById('fps');
      // draw calls + trojuholníky: jediný spoľahlivý ukazov, kde sa reálne
      // stráca výkon (drawCars, bloom, odraz Váhu). Bez toho je každá ďalšia
      // optimalizácia odhadom. engine.stats je kópia z POSLEDNÉHO dokončeného
      // snímku (renderer.info sa počas ticku resetuje, takže by ukazoval nuly)
      // a zahŕňa tieňový priechod, odraz hladiny aj bloom — nie len scénu.
      const info = engine.stats;
      if (el) el.textContent = `${Math.round(fpsN / fpsAcc)} FPS · ${info.calls} DC · ${(info.triangles / 1000) | 0}k tri`;
      fpsAcc = 0; fpsN = 0;
    }
  });
  // OBLONA: kupola sa musí stredovať na kameru KAŽDÝ snímok. Doteraz ju posunul
  // len water.js pri odraze Váhu (a hneď vrátil) — mimo neho zostala na svetovom
  // počiatku, takže pri jazde preč od počiatku sa jej okraj (pologuľa r=4000)
  // ukazoval ako obrovská "sféra" nad horizontom a zadná polovica sa strácala
  // vo far plane kamery (5000 m). Sync beží ako druhý tick listener, teda po
  // hlavnom update-e kamery a tesne pred renderom; menu orbitku a chôdzu to
  // pokryje tiež. Vodný odraz ju medzitým dočasne presunie a vo finally vráti.
  engine.onTick(() => { if (skyDome) skyDome.position.copy(camera.position); });
  // FPS limit už nastavil wireSettingsUI → applyAll z uloženého settings.fps.
  // Tento riadok ho prepisoval natvrdo na 60 a zahodil nastavenie pri každom starte.
  engine.start();

  // Diagnostický hák (len na čítanie, nič v hre ho nepoužíva): z konzoly sa dá
  // prepnúť bloom/tiene/voda a zmerať renderer.info bez reloadu — bez toho je
  // každá ďalšia optimalizácia odhad. `__kruhac.stats()` vráti čísla snímku.
  // Debug hook pre Playwright/konzolu: stav sveta, kamery a AI (bez vplyvu na beh).
  globalThis.__kruhac = {
    renderer, scene, camera, sun, engine, S, bloom, settings, osm, state,
    onfoot, traffic,
    water: { setQuality: setWaterQuality },
    setDynScale,
    stats() {
      const r = renderer.info.render;
      return { calls: r.calls, triangles: r.triangles, programs: renderer.info.programs?.length ?? 0,
        geometries: renderer.info.memory.geometries, textures: renderer.info.memory.textures };
    },
  };

  pre.finish();
  console.info(`[boot] ${VERSION} · route ${S.routeLen | 0} m · blds ${(osm.blds || []).length} · roads ${(osm.roads || []).length}`);
  return { state, hud };
}

// ---------- HLAVNÉ MENU: DVE LOKALITY ----------
// Jedno kliknutie = mapa sa načíta a hra sa rovno spustí. Žiadne ďalšie
// tlačidlo na "štart", žiadne čakanie na ďalšie kliknutie.
const MAPS = {
  hlohovec: {
    title: 'Kruháč Simulator: Útek z Hlohovca',
    pre: 'NAČÍTAVAM HLOHOVEC · pripravujem útek…',
  },
  drahovce: {
    title: 'Kruháč Simulator: Drahovce',
    pre: 'NAČÍTAVAM DRAHOVCE · pripravujem útek…',
  },
};

// Vracia Promise s ID mapy. Ak je v URL `?map=...`, mapa sa vyberie priamo
// (bez menu) — to používajú priame odkazy na lokalitu.
function pickMap() {
  const params = new URLSearchParams(location.search);
  const fromUrl = params.get('map');
  if (fromUrl && MAPS[fromUrl]) {
    // Menu sa defaultne zobrazuje — priamy odkaz ho musí sám skryť.
    document.getElementById('map-select')?.classList.add('hidden');
    return Promise.resolve(fromUrl);
  }
  return new Promise((resolve) => {
    const sel = document.getElementById('map-select');
    if (!sel) { resolve('hlohovec'); return; }
    sel.classList.remove('hidden');
    sel.querySelectorAll('button[data-map]').forEach((b) => {
      b.addEventListener('click', () => {
        sel.classList.add('hidden');
        resolve(b.dataset.map || 'hlohovec');
      }, { once: true });
    });
  });
}

(async () => {
  // RTX výber v hlavnom menu musí byť živý ešte pred bootom (bloom/renderer
  // vznikajú až v boote) — zapisuje do store, boot ho potom prenesie do GPU.
  wireMenuRTX();
  // Manifest stiahni už počas výberu mapy (bez gesta to nevadí — len fetch),
  // aby bol pri kliku pripravený a autoplay sa nestratil čakaním na sieť.
  const radioManifestPromise = loadRadioManifest();
  const mapId = await pickMap();
  const meta = MAPS[mapId] || MAPS.hlohovec;
  document.title = meta.title;
  let radioManifest = { list: [], base: '' };
  try { radioManifest = await radioManifestPromise; } catch (_e) { /* offline */ }
  const bgmEl = document.getElementById('bgm');
  if (radioManifest.list && radioManifest.list.length) {
    const st = radioManifest.list[0];
    try {
      bgmEl.src = radioManifest.base + String(st.file).replace(/^audio\//, '');
      if (settings.music !== 0) bgmEl.play().catch(() => {});
    } catch (_e) { /* noop */ }
  }
  // Preloader sa zobrazí až po výbere mapy — predtým je viditeľné menu.
  document.getElementById('preloader')?.classList.remove('off');
  const pt = document.getElementById('pre-title');
  if (pt) pt.textContent = meta.pre;
  const { state: st, hud } = await boot(mapId, radioManifest);
  // Rovno do hry — používateľ už nič ďalšie netlačí.
  st.started = true;
  try { hud.show(); } catch (e) { console.error('hud.show err', e); }
})().catch((e) => {
  console.error(e);
  pre.step(1, 'CHYBA: ' + e.message + '\nSkús `npm run dev` a pozri konzolu.');
});
