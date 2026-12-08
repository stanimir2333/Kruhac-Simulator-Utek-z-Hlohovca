// src/physics/vehicle.js — arkádová fyzika (6-stupňová prevodovka, profilový
// rýchlostný strop, OBB SAT kolízie, odpruženie) + kolízie s OSM budovami
// (exactBldAt, verbatim logika).
import { S } from '../world/shared.js';
import { gridQuery, GQ_MAX } from '../world/ground.js';

// ---------- MOTORY: 1.9 TDI vs 4-ROTOR WANKEL ----------
// Jeden zdroj pravdy pre voľnobeh, pásmo, zážihy/otáčku (TDI 4-takt = 2,
// wankel = 1 zážih na rotor a otáčku × 4 rotory), strop rýchlosti, turbo-strop
// aj prevodovku. TDI: 250 km/h pracant; wankel: 325 km/h bestia s dlhšími
// kvaltmi a väčším ťahom. Šestka je schválne dlhšia než turbo-strop (95/110):
// vädnutie ťahu k stropu kvaltu by inak turbo zadusilo skôr, než sa rozbehne
// (predtým 72 < 83.33, takže sľubovaných 300 nešlo dosiahnuť nikdy). Bez turba
// drží nižší profilový strop cez jemnú motorovú brzdu.
export const ENGINES = {
  tdi: { id: 'tdi', name: '1.9 TDI', idle: 900, range: 7100, firePerRev: 2,
    vmax: 69.444, turboVmax: 83.333,
    gearVmax: [0, 15, 25, 38, 52, 63, 95], gearAcc: [0, 17, 13, 10, 8, 7, 7],
    tachoMax: 7000, tachoTop: 70, tachoRed: 60,
    speedoMax: 260, speedoTop: 260, speedoStep: 20 },
  wankel: { id: 'wankel', name: '4-ROTOR WANKEL', idle: 1100, range: 13900, firePerRev: 4,
    vmax: 90.278, turboVmax: 100,
    gearVmax: [0, 17, 29, 44, 60, 76, 110], gearAcc: [0, 26, 21, 17, 14, 12, 10.5],
    tachoMax: 15000, tachoTop: 150, tachoRed: 120,
    speedoMax: 340, speedoTop: 340, speedoStep: 40 },
};
let ENG = ENGINES.tdi;
export function setEngine(id) {
  if (ENGINES[id]) ENG = ENGINES[id];
  return ENG;
}
export function engineDef() { return ENG; }

// ---------- FYZIKA HRÁČA: LADITEĽNÉ KONŠTANTY ----------
// JEDNO MIESTO pre celú jazdnú charakteristiku. Predtým boli konštanty
// roztrúsené po updateVehicle a zmena správania znamenala hľadať v 130
// riadkoch. Sekcie sú zoradené podľa toho, čo ovplyvňujú.
export const KMH_PER_MPS = 3.6;
const GRAVITY = 9.81;
const EMPTY_FUEL_MAX_KMH = 50;
const MIN_REVERSE_SPEED_MPS = -12;
const GEAR_SHIFT_KMH = [30, 60, 95, 135, 185];
const RPM_CYCLE_KMH = 42;
const FUEL_IDLE_PER_SEC = 0.0002;
const FUEL_THROTTLE_PER_SEC = 0.0009;
const STATIONARY_HEAT_PER_SEC = 0.03;
const CRUISING_COOL_PER_SEC = -0.012;
const ACCEL_HEAT_RATE = 0.0006;
const DRIFT_MIN_SPEED_MPS = 8;
const DRIFT_MIN_STEER = 0.4;
const DRIFT_MIN_SLIP_RAD = 0.12;   // ~7°; drift.js počíta vlastný uhol z latV

export const HANDLING = {
  // --- riadenie: uhol kolies klesá s rýchlosťou, vracanie je rýchlejšie ---
  steer: {
    low: 0.62,            // max. uhol kolies pri státí (rad)
    high: 0.10,           // max. uhol pri steer.ref (rad)
    ref: 35,              // m/s, nad ktorou sa uhol už nezmenšuje
    response: 9,          // 1/s pri držaní smeru
    returnBase: 6.5,      // 1/s samovoľné vracanie
    returnSpeed: 0.10,    // + toľko 1/s na každý m/s rýchlosti
    returnMax: 5,
  },
  // --- pneumatiky: oddelená pozdĺžna a priečna priľnavosť ---
  tire: {
    frontStiff: 11.0,     // laterálna tuhosť predku (g/rad)
    rearStiff: 10.2,      // zadok je mäkší -> jemnejší nástup šmyku
    frontMu: 1.00,        // predok je zámerne o chlp slabší = nedotáčavosť
    rearMu: 1.07,
    handMu: 0.45,         // ručná brzda = zadok na 45 % priľnavosti
    powerLoss: 0.16,      // strata zadku pri plnom plyne (power-slide)
    counterGain: 0.30,    // kontra-riadenie zadok chytá
    lowSpeed: 6.5,        // pod týmto m/s sa mieša kinematický model
    minMu: 0.12,
  },
  // --- pohon, brzdy, odpory ---
  drive: {
    brake: 15.5,          // m/s²
    reverse: 3.4,         // m/s² keď auto stojí a treba cúvať
    engineBrake: 1.1,     // m/s² pri pustení plynu
    rolling: 0.006,
    aero: 0.00012,        // malé, aby profilové stropy 250/325 km/h ostali
    handbrake: 4.2,       // m/s²
    overspeed: 14,        // dobrzdenie nad profilovým stropom
    driveGainMax: 1.4,    // strop násobiča pri cúvaní
    slideDrag: 0.10,      // 1/s — šmyk strháva rýchlosť (guma drhne)
  },
  // --- odpruženie: 4 rohy, z ktorých sa skladá pitch/squat/roll ---
  susp: {
    hz: 1.7,              // vlastná frekvencia
    damping: 0.62,        // tlmenie (1 = kritické)
    longTransfer: 0.0048, // m na m/s² pozdĺžneho zrýchlenia
    latTransfer: 0.0052,  // m na m/s² priečneho zrýchlenia
    travel: 0.115,        // max. zdvih jedného rohu (m)
    pitchGain: 1.30,
    rollGain: 1.45,
    pitchMax: 0.11,       // rad (~6,3°)
    rollMax: 0.13,        // rad (~7,4°)
    bumpGain: 8,          // impulz do odpruženia pri schode terénu
    bumpMax: 2.2,
    bumpSpeedLoss: 0.35,
  },
  // --- tuhosť karosérie (bicycle model) ---
  body: { mass: 1250, inertia: 1800, front: 1.15, rear: 1.40 },
  yawDamp: 0.50,          // 1/s, stabilita v diaľke
  slipYawDamp: 1.5,       // + 1/s pri plnom bočnom šmyku (inak sa ručná roztočí)
};

// Pomocné funkcie bez alokácií — updateVehicle beží každý snímok.
function clampf(x, lo, hi){ return x < lo ? lo : (x > hi ? hi : x); }
function smooth01(t){ t = t < 0 ? 0 : (t > 1 ? 1 : t); return t * t * (3 - 2 * t); }

const COLLISION_AXIS_EPSILON = 1e-9;
const COLLISION_PUSHOUT_SLOP_M = 0.02;
const COLLISION_SCAN_RADIUS_M = 60;
const COLLISION_SCAN_RADIUS2 = COLLISION_SCAN_RADIUS_M * COLLISION_SCAN_RADIUS_M;
const COLLISION_SOLVER_PASSES = 2;
const HARD_IMPACT_THRESHOLD = 1.2;
const SOFT_IMPACT_THRESHOLD = 0.15;
const HARD_IMPACT_REBOUND = 0.22;

export function createVehicle(opts = {}) {
  return {
    x: opts.x ?? 0, y: opts.y ?? 0, z: opts.z ?? 0, h: 0,
    prevX: opts.x ?? 0, prevZ: opts.z ?? 0,
    vx: 0, vz: 0, slip: 0, latV: 0, speed: 0, gear: 1, rpm: ENG.idle,
    steer: 0, yawRate: 0, temp: 0.2, stress: 0,
    fuel: 1, trip: 0, odo: 0, oilT: 0, // palivo 0–1, trip/odo v metroch, olejka-timer
    vmax: ENG.vmax, // m/s (profilový strop, main ho prepína aj pre turbo)
    // Štyri rohy odpruženia (0=ľavý predný, 1=pravý predný, 2=ľavý zadný,
    // 3=pravý zadný) a z nich odvodený náklon karosérie pre syncMesh.
    sus: new Float32Array(4), susV: new Float32Array(4),
    pitch: 0, roll: 0, accLong: 0, accLat: 0, grade: 0, slipAngle: 0,
  };
}

// (gearRatio odstránená: tabuľka pomerov sa nepoužívala — gearVmax/gearAcc
//  v profile definujú strop a ťah priamo pre 6 kvaltov.)

// Strop rýchlosti a záťah po kvaltoch berie updateVehicle z profilu (TDI končí
// na 250 km/h, wankel ťahá šestkou až k 325).

// Telemetria pre HUD/misie. Modulový scratch, NIE nový objekt: updateVehicle
// beží každý snímok a `return {…}` by hodil na smetisko ~6 objektov/s (pri 150 FPS
// FPS-capu). Prepisuje sa, volatelia NESMIU si výsledok podržať cez snímok —
// jediný caller je main.js, ktorý ho hneď spotrebuje.
const TEL = { kmh: 0, drifting: false, accel: 0 };

/** Krok fyziky — volá sa z main loopu s pevným dt (clamp 0.1). Vracia telemetriu pre HUD/police.
 * boost = násobok ťahu počas turba (TURBO_TQ z missions.js, inak 1).
 *
 * Model: bicykel s dvomi nápravami. Pozdĺžna a priečna zložka rýchlosti sú
 * oddelené (v.speed / v.latV), priečna sila každej nápravy saturuje cez tanh —
 * zadok tak pri ručnej/power-slide postupne púšťa a po kontra-riadení sa chytá.
 * Štyri rohy odpruženia integrujú prenos záťaže a z nich vzniká pitch (dive /
 * squat) a roll. Všetko beží v podkrokoch max 20 ms, aby bol model stabilný
 * aj keď hlavný loop spadne na 10 FPS.
 */
export function updateVehicle(v, input, dt, terrainY, boost = 1) {
  v.prevX = v.x; v.prevZ = v.z;
  const th = input.throttle(), br = input.brake(), steerIn = input.axis();
  const hand = input.handbrake();
  const HS = HANDLING.steer, HT = HANDLING.tire, HD = HANDLING.drive;
  const HB = HANDLING.body, SU = HANDLING.susp;

  if (!Number.isFinite(v.speed)) v.speed = 0;
  if (!Number.isFinite(v.latV)) v.latV = Number.isFinite(v.slip) ? v.slip : 0;
  if (!Number.isFinite(v.yawRate)) v.yawRate = 0;
  if (!v.sus || v.sus.length !== 4) { v.sus = new Float32Array(4); v.susV = new Float32Array(4); }

  // ---------- RIADENIE: uhol klesá s rýchlosťou, vracia sa samo ----------
  const aspd0 = Math.abs(v.speed);
  const steerMax = HS.high + (HS.low - HS.high) * (1 - smooth01(aspd0 / HS.ref));
  const sresp = Math.abs(steerIn) > 0.01 ? HS.response
    : HS.returnBase + Math.min(HS.returnMax, aspd0 * HS.returnSpeed);
  v.steer += (steerIn - v.steer) * Math.min(1, sresp * dt);
  v.steer = clampf(v.steer, -1, 1);
  const delta = v.steer * steerMax;

  // ---------- PREVODOVKA, PALIVO, STROP ----------
  // Ťah na kolesách s prevodovým stropom z profilu: každý kvalt má vlastné
  // vmax, sila lineárne vädne k nemu (plný plyn na šestke = limiter profilu).
  const gears = ENG.gearVmax.length - 1;
  const g = Math.max(1, Math.min(gears, v.gear | 0));
  const vg = ENG.gearVmax[g];
  // prázdna nádrž = núdzový režim do 50 km/h (palivo dotankuje R / FIXCAR)
  const vmaxEff = v.fuel <= 0 ? EMPTY_FUEL_MAX_KMH / KMH_PER_MPS : v.vmax;

  // ---------- SKLON A SCHOD TERÉNU (DEM, obrubníky, mostové nájazdy) ----------
  // Stúpanie merané z reálneho posunu výšky na prejdenú dráhu; gravitácia ho
  // premieňa na stratu/zisk rýchlosti, takže auto na kopci spomaľuje a z kopca
  // sa rozbehne aj bez plynu.
  const dy = terrainY - v.y;
  const grade = clampf(dy / Math.max(0.5, aspd0 * dt), -0.45, 0.45);
  v.grade += (grade - (v.grade || 0)) * Math.min(1, 8 * dt);
  let bump = 0;
  if (aspd0 > 0.8 && Math.abs(dy) > 0.05 && Math.abs(dy) < 0.8) {
    bump = clampf(dy * SU.bumpGain, -SU.bumpMax, SU.bumpMax);
    // obrubník/terénny schod uberie časť hybnosti, nie celú rýchlosť
    v.speed -= Math.sign(v.speed || 1) * Math.min(aspd0, Math.abs(dy) * SU.bumpSpeedLoss);
  }

  // ---------- INTEGRÁCIA (podkroky) ----------
  let vLong = v.speed, vLat = v.latV, r = v.yawRate;
  const steps = Math.max(1, Math.min(5, Math.ceil(dt / 0.02)));
  const sh = dt / steps;
  let ayFSum = 0, ayRSum = 0, longSum = 0, dist = 0;
  for (let s = 0; s < steps; s++) {
    const av = Math.abs(vLong);
    const dir = vLong >= 0 ? 1 : -1;

    // priečna dynamika: uhly šmyku oboch náprav voči smeru kolies.
    // Nápravy si delia váhu podľa polohy ťažiska, takže každá má vlastný
    // strop laterálnej sily (predtým mala každá plnú m*g = 2 g spolu).
    const absL = Math.max(0.5, av);
    const alphaF = Math.atan2(vLat + r * HB.front, absL) - delta * dir;
    const alphaR = Math.atan2(vLat - r * HB.rear, absL);
    let muF = HT.frontMu, muR = HT.rearMu;

    // Kontra-riadenie: pri šmyku smerom von (vLat) je kontra v rovnakom
    // znamienku ako vLat. Zadok sa vtedy chytá, aby sa dal šmyk vybrať.
    let counter = 0;
    if (Math.abs(steerIn) > 0.15 && Math.abs(vLat) > 0.3) {
      counter = clampf((steerIn * vLat) / (Math.abs(vLat) + 0.25), 0, 1) * Math.abs(steerIn);
    }
    if (hand) {
      muR *= HT.handMu;                       // ručná = zadok na 45 %
    } else {
      // power-slide: plný plyn na zadku uberá priľnavosť, kontra ju vracia
      const power = th * Math.min(1, av / 16) * (1 - counter * 0.75);
      muR *= 1 - HT.powerLoss * power;
      muR += HT.counterGain * counter;
    }
    muR = clampf(muR, HT.minMu, HT.rearMu);
    muF = clampf(muF, HT.minMu, HT.frontMu);

    // Pri státí pneumatika bočnú silu nema — inak by sa auto s vytočeným
    // volantom šmýkalo bokom rýchlosťou ~1 m/s. Do 3,25 m/s sila lineárne
    // nastupuje, potom je plná.
    const gripK = smooth01(av / (HT.lowSpeed * 0.5));
    const shareF = HB.rear / (HB.front + HB.rear);   // váha na predku
    const shareR = HB.front / (HB.front + HB.rear);  // váha na zadku
    const ayF = -muF * GRAVITY * shareF * Math.tanh((HT.frontStiff * alphaF) / (muF * shareF));
    const ayR = -muR * GRAVITY * shareR * Math.tanh((HT.rearStiff * alphaR) / (muR * shareR));

    // Trecia kružnica: bočné zaťaženie zadku uberá ťah. Bez toho sa auto
    // v šmyku rozbiehalo na stovky km/h, lebo motor tlačil dopredu aj keď
    // guma už všetku priľnavosť míňala na bok.
    const latUseR = Math.min(1, Math.abs(ayR) / Math.max(0.01, muR * GRAVITY * shareR));
    const driveScale = Math.sqrt(Math.max(0, 1 - latUseR * latUseR));

    // pohon + brzdy + odpory. Brzda zo stojky rovno cúva (arkádová konvencia
    // pôvodného modelu), inak brzdí proti smeru jazdy.
    const driveGain = Math.min(HD.driveGainMax, Math.max(0, 1 - Math.max(0, vLong) / vg));
    let longAcc = th * ENG.gearAcc[g] * boost * driveGain * driveScale;
    if (br > 0.01) {
      if (vLong > 0.3) longAcc -= br * HD.brake;
      else longAcc -= br * HD.reverse;
    }
    if (th < 0.05 && av > 1) longAcc -= dir * HD.engineBrake;
    longAcc -= vLong * HD.rolling + dir * HD.aero * vLong * vLong;
    longAcc -= GRAVITY * (v.grade || 0);
    if (hand) longAcc -= dir * HD.handbrake;
    longAcc -= dir * Math.abs(vLat) * HD.slideDrag;

    const mOverI = HB.mass / HB.inertia;
    r += mOverI * (HB.front * ayF - HB.rear * ayR) * gripK * sh;
    // tlmenie yaw rastie so šmykom — bez toho sa ručná roztočí na 700°/s
    const slipFrac = Math.min(1, Math.abs(vLat) / Math.max(2, av));
    r *= 1 - Math.min(0.5, (HANDLING.yawDamp + HANDLING.slipYawDamp * slipFrac) * sh);
    vLat += ((ayF + ayR) * gripK - vLong * r) * sh;
    vLong += longAcc * sh;

    // Pri malej rýchlosti prevláda kinematický model (auto sa nešmýka).
    const lowK = 1 - smooth01(av / HT.lowSpeed);
    if (lowK > 0.001) {
      const kin = vLong * Math.tan(delta) / (HB.front + HB.rear);
      r += (kin - r) * lowK * Math.min(1, 12 * sh);
      vLat *= 1 - lowK * Math.min(1, 12 * sh);
    }
    // cap nad 150 km/h: diaľničná stabilita, nie fyzikálny limit (ručná ho vypne)
    if (!hand && av > 30) {
      const cap = 0.6 + 1.9 * (1 - smooth01((av - 30) / 45));
      r = clampf(r, -cap, cap);
    }
    if (vLong < MIN_REVERSE_SPEED_MPS) vLong = MIN_REVERSE_SPEED_MPS;
    if (vLong > vmaxEff) vLong = Math.max(vmaxEff, vLong - HD.overspeed * sh);
    vLong = clampf(vLong, -1e4, 1e4);

    // svetová rýchlosť a posun
    const fx = Math.sin(v.h), fz = Math.cos(v.h);
    const wx2 = fx * vLong + fz * vLat;      // rx = fz (ľavá os)
    const wz2 = fz * vLong - fx * vLat;
    v.x += wx2 * sh;
    v.z += wz2 * sh;
    dist += Math.sqrt(wx2 * wx2 + wz2 * wz2) * sh;
    v.h += r * sh;
    ayFSum += ayF; ayRSum += ayR; longSum += longAcc;
  }
  v.speed = vLong; v.latV = vLat; v.slip = vLat; v.yawRate = r;
  if (!Number.isFinite(v.speed)) v.speed = 0;
  if (!Number.isFinite(v.latV)) v.latV = 0;
  if (!Number.isFinite(v.yawRate)) v.yawRate = 0;
  const fx = Math.sin(v.h), fz = Math.cos(v.h);
  v.vx = fx * v.speed + fz * v.latV;
  v.vz = fz * v.speed - fx * v.latV;
  v.trip += dist;
  v.odo += dist;
  v.x = Number.isFinite(v.x) ? v.x : v.prevX;
  v.z = Number.isFinite(v.z) ? v.z : v.prevZ;
  v.y = terrainY;

  // ---------- ODPRUŽENIE: 4 rohy -> pitch/squat/roll ----------
  const ayAvg = (ayFSum + ayRSum) / steps;
  const longAvg = longSum / steps;
  v.accLong += (longAvg - v.accLong) * Math.min(1, 10 * dt);
  v.accLat += (ayAvg - v.accLat) * Math.min(1, 10 * dt);
  const omega = 6.283185 * SU.hz, damp = 2 * SU.damping * omega;
  const frontT = -v.accLong * SU.longTransfer;   // brzdenie -> predok dolu
  const rearT = v.accLong * SU.longTransfer;     // akcelerácia -> zadok dolu
  const leftT = -v.accLat * SU.latTransfer;      // ľavá zákruta -> pravý bok dolu
  const rightT = v.accLat * SU.latTransfer;
  // Pružiny majú vlastnú frekvenciu 1,7 Hz — pri dt = 0,1 s by explicitná
  // Eulerova integrácia explodovala, preto aj odpruženie v podkrokoch.
  const ssteps = Math.max(1, Math.ceil(dt / 0.02));
  const ssh = dt / ssteps;
  for (let k = 0; k < ssteps; k++) {
    for (let i = 0; i < 4; i++) {
      const target = ((i < 2) ? frontT : rearT) + ((i === 0 || i === 2) ? leftT : rightT);
      if (bump && k === 0) v.susV[i] += bump;
      const acc = (target - v.sus[i]) * omega * omega - v.susV[i] * damp;
      v.susV[i] += acc * ssh;
      v.sus[i] += v.susV[i] * ssh;
      if (v.sus[i] > SU.travel) { v.sus[i] = SU.travel; if (v.susV[i] > 0) v.susV[i] = 0; }
      else if (v.sus[i] < -SU.travel) { v.sus[i] = -SU.travel; if (v.susV[i] < 0) v.susV[i] = 0; }
    }
  }
  const frontC = (v.sus[0] + v.sus[1]) * 0.5;
  const rearC = (v.sus[2] + v.sus[3]) * 0.5;
  const leftC = (v.sus[0] + v.sus[2]) * 0.5;
  const rightC = (v.sus[1] + v.sus[3]) * 0.5;
  const pitchT = clampf((frontC - rearC) * SU.pitchGain, -SU.pitchMax, SU.pitchMax);
  const rollT = clampf((rightC - leftC) * SU.rollGain, -SU.rollMax, SU.rollMax);
  v.pitch += (pitchT - v.pitch) * Math.min(1, 18 * dt);
  v.roll += (rollT - v.roll) * Math.min(1, 18 * dt);

  // ---------- TELEMETRIA, TEPLOTA, DRIFT ----------
  const kmh = Math.abs(v.speed) * KMH_PER_MPS;
  v.gear = kmh < GEAR_SHIFT_KMH[0] ? 1 : kmh < GEAR_SHIFT_KMH[1] ? 2 :
    kmh < GEAR_SHIFT_KMH[2] ? 3 : kmh < GEAR_SHIFT_KMH[3] ? 4 :
    kmh < GEAR_SHIFT_KMH[4] ? 5 : gears;
  v.rpm = ENG.idle + (kmh % RPM_CYCLE_KMH) / RPM_CYCLE_KMH * ENG.range;
  // Palivo + čas olejky: plná nádrž ≈ 30 min zmiešanej jazdy.
  v.fuel = Math.max(0, v.fuel - (FUEL_IDLE_PER_SEC + th * FUEL_THROTTLE_PER_SEC) * dt);
  v.oilT = Math.max(0, (v.oilT || 0) - dt);
  v.slipAngle = Math.atan2(Math.abs(v.latV), Math.max(1, Math.abs(v.speed)));
  // drift: buď skutočný uhol šmyku (latV), alebo ručná s veľkým rezonančným
  // uhlom — drift.js počíta skóre z latV, takže obe cesty sedia.
  const drifting = (Math.abs(v.speed) > DRIFT_MIN_SPEED_MPS && v.slipAngle > DRIFT_MIN_SLIP_RAD) ||
    (hand && Math.abs(v.speed) > DRIFT_MIN_SPEED_MPS && Math.abs(v.steer) > DRIFT_MIN_STEER);
  // teplota: státie varí, plynulá jazda chladí (z monolitu)
  v.temp += ((Math.abs(v.speed) < 1 ? STATIONARY_HEAT_PER_SEC : CRUISING_COOL_PER_SEC) +
    Math.abs(v.accLong) * ACCEL_HEAT_RATE) * dt;
  v.temp = Math.max(0, Math.min(1, v.temp));
  TEL.kmh = kmh; TEL.drifting = drifting; TEL.accel = v.accLong;
  return TEL;
}

/** Prístup k telemetrickému scratchu pre hráča bez fyziky (noclip) — bez alokácie. */
export function vehicleTelemetry() { return TEL; }

export const CAR_HW = 0.85, CAR_HL = 2.05;

// Exaktný test budovy: rohy/stred auta v polygone alebo hrana-hrana (verbatim
// logika z monolitu; BF = S.BF footprinty). Odhalí falošné zásahy v dvoroch.
export function exactBldAt(bi, px, pz, ph){
  const BF = S.BF;
  const fx = Math.sin(ph), fz = Math.cos(ph);
  const rx = -fz, rz = fx;
  const o = BF.o[bi], nn = BF.n[bi];
  for(let c=0;c<5;c++){
    let ox, oz;
    if(c === 4){ ox = 0; oz = 0; }
    else { ox = (c===0||c===3) ? CAR_HW : -CAR_HW; oz = (c<2) ? CAR_HL : -CAR_HL; }
    const qx = px + ox*rx + oz*fx, qz = pz + ox*rz + oz*fz;
    let ins = false;
    for(let e=0,j=nn-1;e<nn;j=e++){
      const xi = BF.p[o+e*2], zi = BF.p[o+e*2+1];
      const xj = BF.p[o+j*2], zj = BF.p[o+j*2+1];
      if(((zi > qz) !== (zj > qz)) && (qx < (xj-xi)*(qz-zi)/(zj-zi)+xi)) ins = !ins;
    }
    if(ins) return true;
  }
  for(let a2=0;a2<4;a2++){
    const b2 = (a2+1)%4;
    const aox = (a2===0||a2===3) ? CAR_HW : -CAR_HW;
    const aoz = (a2<2) ? CAR_HL : -CAR_HL;
    const box = (b2===0||b2===3) ? CAR_HW : -CAR_HW;
    const boz = (b2<2) ? CAR_HL : -CAR_HL;
    const p1x = px + aox*rx + aoz*fx, p1z = pz + aox*rz + aoz*fz;
    const p2x = px + box*rx + boz*fx, p2z = pz + box*rz + boz*fz;
    const exx = p2x-p1x, ezz = p2z-p1z;
    for(let e=0;e<nn;e++){
      const ne = (e+1)%nn;
      const q1x = BF.p[o+e*2], q1z = BF.p[o+e*2+1];
      const q2x = BF.p[o+ne*2], q2z = BF.p[o+ne*2+1];
      const fxx = q2x-q1x, fzz = q2z-q1z;
      const dd = exx*fzz - ezz*fxx;
      if(dd > -COLLISION_AXIS_EPSILON && dd < COLLISION_AXIS_EPSILON) continue;
      const tt = ((q1x-p1x)*fzz - (q1z-p1z)*fxx)/dd;
      const uu = ((q1x-p1x)*ezz - (q1z-p1z)*exx)/dd;
      if(tt > 0 && tt < 1 && uu > 0 && uu < 1) return true;
    }
  }
  return false;
}

// SAT vytlačenie z OBB (cx,cz,ch,hw,hl); mutuje p aj výstupný buffer.
// Bez odovzdaného bufferu vráti vlastný {hit, nx, nz, impact} objekt.
export function pushOutOBB(p, cx, cz, ch, hw, hl, result = { hit: false, nx: 0, nz: 0, impact: 0 }) {
  const ph = p.h;
  const f1x = Math.sin(ph), f1z = Math.cos(ph);
  const r1x = -f1z, r1z = f1x;
  const f2x = Math.sin(ch), f2z = Math.cos(ch);
  const r2x = -f2z, r2z = f2x;
  const dx = p.x - cx, dz = p.z - cz;
  let best = Infinity, bnx = 0, bnz = 0;
  for (let a = 0; a < 4; a++) {
    let ax, az;
    if (a === 0) { ax = f1x; az = f1z; }
    else if (a === 1) { ax = r1x; az = r1z; }
    else if (a === 2) { ax = f2x; az = f2z; }
    else { ax = r2x; az = r2z; }
    const t = dx * ax + dz * az;
    const at = t >= 0 ? t : -t;
    const r1 = CAR_HW * Math.abs(r1x * ax + r1z * az) + CAR_HL * Math.abs(f1x * ax + f1z * az);
    const r2 = hw * Math.abs(r2x * ax + r2z * az) + hl * Math.abs(f2x * ax + f2z * az);
    const o = (r1 + r2) - at;
    if (o <= 0) {
      result.hit = false; result.nx = 0; result.nz = 0; result.impact = 0;
      return result;
    }
    if (o < best) { best = o; const s = t >= 0 ? 1 : -1; bnx = ax * s; bnz = az * s; }
  }
  const depth = best + COLLISION_PUSHOUT_SLOP_M;
  p.x += bnx * depth;
  p.z += bnz * depth;
  result.hit = true; result.nx = bnx; result.nz = bnz;
  const vx = Number.isFinite(p.vx) ? p.vx : f1x * p.speed;
  const vz = Number.isFinite(p.vz) ? p.vz : f1z * p.speed;
  result.impact = -(vx * bnx + vz * bnz);
  return result;
}

// Výstupný buffer pre dotaz na budovy. Vlastný (pozri gridQuery v ground.js):
// vnorený dotaz by inak prepísal výsledok, ktorý tu ešte čítame.
const BLD_GQ = new Int32Array(GQ_MAX);
const COLLISION_RESULT = { hit: false, nx: 0, nz: 0, impact: 0 };

/** Kolízie hráča: budovy (BGRID + exact verify) + autá (pooly). Vracia max impact. */
export function collideWorld(p, cars = []) {
  let impact = 0, impactNx = 0, impactNz = 0;
  const nc = cars.length;
  // Podkrokuj iba dráhu hráča: pri vysokej rýchlosti kontrolný OBB môže
  // preskočiť úzke auto. Rozostup vzoriek je najviac 1,2 m, bez alokácií.
  const startX = Number.isFinite(p.prevX) ? p.prevX : p.x;
  const startZ = Number.isFinite(p.prevZ) ? p.prevZ : p.z;
  const endX = p.x, endZ = p.z;
  const pathX = endX - startX, pathZ = endZ - startZ;
  const pathLen = Math.sqrt(pathX * pathX + pathZ * pathZ);
  // Preskoč teleporta/warp, no skutočný krok pri rýchlosti auta nepresiahne ~12 m.
  const teleport = pathLen > 20;
  const steps = !teleport && pathLen > 1.2 ? Math.min(16, Math.ceil(pathLen / 1.2)) : 0;
  let sweepHit = false, sweepX = endX, sweepZ = endZ;
  for (let step = 1; step <= steps; step++) {
    p.x = startX + pathX * (step / steps);
    p.z = startZ + pathZ * (step / steps);
    let sampleHit = false;
    for (let ci = 0; ci < nc; ci++) {
      const c = cars[ci];
      if (c.hidden) continue;
      const dx = c.x - p.x, dz = c.z - p.z;
      if (dx * dx + dz * dz > COLLISION_SCAN_RADIUS2) continue;
      const r = pushOutOBB(p, c.x, c.z, c.h, CAR_HW, CAR_HL, COLLISION_RESULT);
      if (r.hit) {
        sampleHit = true;
        if (r.impact > impact) { impact = r.impact; impactNx = r.nx; impactNz = r.nz; }
      }
    }
    const bn = gridQuery(S.BGRID, p.x, p.z, 1, BLD_GQ);
    for (let i = 0; i < bn; i++) {
      const b = BLD_GQ[i];
      const dx = S.BX.x[b] - p.x, dz = S.BX.z[b] - p.z;
      if (dx * dx + dz * dz > COLLISION_SCAN_RADIUS2) continue;
      const beforeX = p.x, beforeZ = p.z;
      const r = pushOutOBB(p, S.BX.x[b], S.BX.z[b], S.BX.rot[b], S.BX.hw[b], S.BX.hl[b], COLLISION_RESULT);
      if (!r.hit) continue;
      if (!exactBldAt(b, beforeX, beforeZ, p.h)) { p.x = beforeX; p.z = beforeZ; continue; }
      sampleHit = true;
      if (r.impact > impact) { impact = r.impact; impactNx = r.nx; impactNz = r.nz; }
    }
    if (sampleHit) {
      sweepHit = true; sweepX = p.x; sweepZ = p.z;
      break;
    }
  }
  if (sweepHit) { p.x = sweepX; p.z = sweepZ; }
  else { p.x = endX; p.z = endZ; }
  for (let pass = 0; pass < COLLISION_SOLVER_PASSES; pass++) {
    for (let ci = 0; ci < nc; ci++) {
      const c = cars[ci];
      if (c.hidden) continue;
      const dx = c.x - p.x, dz = c.z - p.z;
      if (dx * dx + dz * dz > COLLISION_SCAN_RADIUS2) continue;
      const r = pushOutOBB(p, c.x, c.z, c.h, CAR_HW, CAR_HL, COLLISION_RESULT);
      if (r.hit && r.impact > impact) { impact = r.impact; impactNx = r.nx; impactNz = r.nz; }
    }
    const bn = gridQuery(S.BGRID, p.x, p.z, 1, BLD_GQ);
    for (let i = 0; i < bn; i++) {
      const b = BLD_GQ[i];
      const dx = S.BX.x[b] - p.x, dz = S.BX.z[b] - p.z;
      if (dx * dx + dz * dz > COLLISION_SCAN_RADIUS2) continue;
      const svx = p.x, svz = p.z;
      const r = pushOutOBB(p, S.BX.x[b], S.BX.z[b], S.BX.rot[b], S.BX.hw[b], S.BX.hl[b], COLLISION_RESULT);
      if (r.hit) {
        if (!exactBldAt(b, svx, svz, p.h)) { p.x = svx; p.z = svz; }
        else if (r.impact > impact) { impact = r.impact; impactNx = r.nx; impactNz = r.nz; }
      }
    }
  }
  if (impact > SOFT_IMPACT_THRESHOLD) {
    const vx = Number.isFinite(p.vx) ? p.vx : Math.sin(p.h) * p.speed;
    const vz = Number.isFinite(p.vz) ? p.vz : Math.cos(p.h) * p.speed;
    const normalSpeed = vx * impactNx + vz * impactNz;
    const tangentX = vx - impactNx * normalSpeed;
    const tangentZ = vz - impactNz * normalSpeed;
    const hard = impact > HARD_IMPACT_THRESHOLD;
    const normalOut = normalSpeed < 0
      ? -normalSpeed * (hard ? HARD_IMPACT_REBOUND : 0.45)
      : normalSpeed * (hard ? 0.2 : 0.55);
    p.vx = tangentX * (hard ? 0.82 : 0.94) + impactNx * normalOut;
    p.vz = tangentZ * (hard ? 0.82 : 0.94) + impactNz * normalOut;
    const fx = Math.sin(p.h), fz = Math.cos(p.h);
    const rx = fz, rz = -fx;
    p.speed = p.vx * fx + p.vz * fz;
    p.slip = p.vx * rx + p.vz * rz;
    p.latV = p.slip; // nový model číta laterálnu zložku odtiaľto (drift.js)
  }
  return impact;
}
