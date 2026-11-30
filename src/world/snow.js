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
let n = 0;
let px, py, pz, spd, ph;
let seed = 20261224;
let inited = false;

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

export function initSnow(scene) {
  if (points) return;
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

export function updateSnow(dt, camera) {
  if (!points) return;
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
