// src/ai/carmodels.js — geometrie TYPÓV AI áut (sedan / hatch / van / SUV).
// GTA IV aesthetic: smooth curved bodies, proper fenders, recessed windows,
// detailed grilles, light clusters, 3D wheel wells, roof rails, exhaust tips.
// Vertex colors: 1.00=body paint (tinted), 0.10=dark trim, 0.38=mid-tone,
// 0.80=chrome. Two groups per type: body (instanced color) + glass.
// 4 types = 8 draw calls total. +Z forward, final geometry translated -0.62.
import * as THREE from 'three';
import { RoundedBoxGeometry } from 'three/addons/geometries/RoundedBoxGeometry.js';
import { mergeGeometries } from 'three/addons/utils/BufferGeometryUtils.js';

const TONE_PAINT = 1.0, TONE_DARK = 0.10, TONE_MID = 0.38, TONE_CHR = 0.80;

// Helper: create a smooth curved panel (extruded profile along Z)
function curvedPanel(w, h, d, x, y, z, tone, frontTaper = 1.0, rearTaper = 1.0) {
  // Use BoxGeometry with modified vertices for curved profile
  const geo = new THREE.BoxGeometry(w, h, d, 6, 3, 16);
  const pos = geo.attributes.position;
  for (let i = 0; i < pos.count; i++) {
    const px = pos.getX(i);
    const py = pos.getY(i);
    const pz = pos.getZ(i);
    const t = (pz + d/2) / d; // 0=front, 1=rear
    let scaleX = 1.0;
    if (t < 0.3) scaleX = frontTaper + (1 - frontTaper) * (t / 0.3);
    else if (t > 0.7) scaleX = rearTaper + (1 - rearTaper) * ((1-t) / 0.3);
    pos.setX(i, px * scaleX);
    // Smooth side normals
    if (Math.abs(px) > w/2 * 0.85) {
      const nx = geo.attributes.normal.getX(i);
      geo.attributes.normal.setX(i, Math.sign(px) * 0.5);
    }
  }
  geo.computeVertexNormals();
  if (x || y || z) geo.translate(x, y, z);
  const n = pos.count;
  const ca = new Float32Array(n * 3);
  for (let i = 0; i < n; i++) { ca[i*3]=tone; ca[i*3+1]=tone; ca[i*3+2]=tone; }
  geo.setAttribute('color', new THREE.BufferAttribute(ca, 3));
  return geo;
}

// Helper: wheel well (inner fender liner)
function wheelWell(x, y, z, tone) {
  const geo = new THREE.CylinderGeometry(0.38, 0.38, 0.28, 12, 3, true);
  geo.rotateX(Math.PI/2);
  geo.translate(x, y, z);
  const n = geo.attributes.position.count;
  const ca = new Float32Array(n * 3);
  for (let i = 0; i < n; i++) { ca[i*3]=tone; ca[i*3+1]=tone; ca[i*3+2]=tone; }
  geo.setAttribute('color', new THREE.BufferAttribute(ca, 3));
  return geo;
}

// Helper: grille mesh (horizontal bars)
function grilleMesh(w, h, d, x, y, z, bars, tone) {
  const parts = [];
  for (let i = 0; i < bars; i++) {
    const bar = new RoundedBoxGeometry(w, h, d, 1, 0.005);
    bar.translate(x, y - i * (h + 0.008), z);
    parts.push(bar);
  }
  const geo = fuse(parts);
  const n = geo.attributes.position.count;
  const ca = new Float32Array(n * 3);
  for (let i = 0; i < n; i++) { ca[i*3]=tone; ca[i*3+1]=tone; ca[i*3+2]=tone; }
  geo.setAttribute('color', new THREE.BufferAttribute(ca, 3));
  return geo;
}

// Helper: create part geometry
function createPart(w, h, d, x, y, z, tone, rx, r, seg) {
  const rr = Math.max(0.005, Math.min(r, w/2-0.01, h/2-0.01, d/2-0.01));
  const g = new RoundedBoxGeometry(w, h, d, seg, rr);
  if (rx) g.rotateX(rx);
  g.translate(x, y, z);
  const n = g.attributes.position.count;
  const ca = new Float32Array(n * 3);
  for (let i = 0; i < n; i++) { ca[i*3]=tone; ca[i*3+1]=tone; ca[i*3+2]=tone; }
  g.setAttribute('color', new THREE.BufferAttribute(ca, 3));
  return g;
}

// Helper: detailed part with rounded box (backwards compatible). Vracia
// geometriu — specy nižšie používajú aj tvar `part([], …)` priamo v poli,
// takže bez returnu boli v CAR_TYPES.P undefined a buildTypeGeometry spadol.
function part(list, w, h, d, x, y, z, tone, rx, r, seg) {
  const g = createPart(w, h, d, x, y, z, tone, rx, r, seg);
  list.push(g);
  return g;
}

function fuse(list) {
  // Zjednotiť indexáciu: RoundedBoxGeometry je non-indexed, BoxGeometry
  // (curvedPanel) aj CylinderGeometry (wheelWell) indexované. mergeGeometries
  // na miešanom poli vráti null a buildTypeGeometry spadne na `.translate`.
  const flat = list.map((g) => (g.index ? g.toNonIndexed() : g));
  const g = mergeGeometries(flat);
  for (let i = 0; i < flat.length; i++) {
    if (flat[i] !== list[i]) flat[i].dispose();
  }
  for (let i = 0; i < list.length; i++) list[i].dispose();
  return g;
}

// ---------- SILUETY ----------
// Každý typ: pole dielov [w,h,d,x,y,z,tone,rx,r,seg] pre karoséru (P) a sklo (G).
// plus wp = nápravy (x,z), head/brake = svetlá (x,y,z od stredu), blob = tieň.

const SEDAN = {
  P: [
    // Main body shell - smooth curved panels
    ...(() => {
      const parts = [];
      // Lower body with subtle fender flares
      parts.push(curvedPanel(1.80, 0.50, 4.20, 0, 0.62, 0, TONE_PAINT, 0.92, 0.92));
      // Hood
      parts.push(curvedPanel(1.72, 0.16, 1.30, 0, 0.90, 1.38, TONE_PAINT, 0.95, 1.0));
      // Trunk
      parts.push(curvedPanel(1.72, 0.16, 1.00, 0, 0.90, -1.52, TONE_PAINT, 1.0, 0.88));
      // Roof
      parts.push(curvedPanel(1.58, 0.12, 1.60, 0, 1.40, -0.10, TONE_PAINT, 1.0, 1.0));
      return parts;
    })(),
    // Front fender flares
    ...(() => {
      const parts = [];
      for (const sx of [-1, 1]) {
        parts.push(curvedPanel(0.22, 0.35, 0.8, sx * 0.92, 0.75, 1.1, TONE_PAINT));
        parts.push(wheelWell(sx * 0.85, 0.33, 1.35, TONE_DARK));
        parts.push(curvedPanel(0.22, 0.35, 0.8, sx * 0.92, 0.75, -1.1, TONE_PAINT));
        parts.push(wheelWell(sx * 0.85, 0.33, -1.35, TONE_DARK));
      }
      return parts;
    })(),
    // Pillars
    part([], 0.07, 0.56, 0.10, 0.74, 1.18, 0.60, TONE_PAINT, -0.50, 0.03, 1),
    part([], 0.07, 0.56, 0.10, -0.74, 1.18, 0.60, TONE_PAINT, -0.50, 0.03, 1),
    part([], 0.07, 0.56, 0.10, 0.74, 1.18, -0.88, TONE_PAINT, 0.45, 0.03, 1),
    part([], 0.07, 0.56, 0.10, -0.74, 1.18, -0.88, TONE_PAINT, 0.45, 0.03, 1),
    part([], 0.05, 0.50, 0.07, 0.77, 1.16, -0.12, TONE_DARK, 0, 0.02, 1),
    part([], 0.05, 0.50, 0.07, -0.77, 1.16, -0.12, TONE_DARK, 0, 0.02, 1),
    // Bumpers
    part([], 1.84, 0.24, 0.20, 0, 0.50, 2.04, TONE_PAINT, 0, 0.07, 1),
    part([], 1.84, 0.24, 0.20, 0, 0.50, -2.04, TONE_PAINT, 0, 0.07, 1),
    // Grille mesh (horizontal bars)
    grilleMesh(1.6, 0.012, 0.05, 0, 0.68, 2.12, 12, TONE_DARK),
    // Grille surround
    part([], 0.80, 0.16, 0.06, 0, 0.68, 2.12, TONE_DARK, 0, 0.02, 1),
    // Rear license plate strip
    part([], 1.50, 0.10, 0.05, 0, 0.88, -2.11, TONE_DARK, 0, 0.02, 1),
    // Rocker panels
    part([], 1.86, 0.08, 2.40, 0, 0.38, 0, TONE_MID, 0, 0.03, 1),
    // Mirrors
    part([], 0.12, 0.05, 0.06, 0.90, 1.06, 0.52, TONE_DARK, 0, 0.015, 1),
    part([], 0.12, 0.05, 0.06, -0.90, 1.06, 0.52, TONE_DARK, 0, 0.015, 1),
    part([], 0.10, 0.13, 0.18, 0.985, 1.06, 0.52, TONE_DARK, 0, 0.03, 1),
    part([], 0.10, 0.13, 0.18, -0.985, 1.06, 0.52, TONE_DARK, 0, 0.03, 1),
    // Exhaust tip
    part([], 0.14, 0.07, 0.06, 0.55, 0.36, -2.13, TONE_CHR, 0, 0.02, 1),
    // Door handles
    part([], 0.02, 0.04, 0.16, 0.905, 0.92, 0.35, TONE_CHR, 0, 0.012, 1),
    part([], 0.02, 0.04, 0.16, -0.905, 0.92, 0.35, TONE_CHR, 0, 0.012, 1),
    part([], 0.02, 0.04, 0.16, 0.905, 0.92, -0.55, TONE_CHR, 0, 0.012, 1),
    part([], 0.02, 0.04, 0.16, -0.905, 0.92, -0.55, TONE_CHR, 0, 0.012, 1),
    // Roof antenna
    part([], 0.012, 0.30, 0.012, 0.45, 1.55, -0.65, TONE_CHR, 0, 0.006, 6),
  ],
  G: [
    [1.46, 0.045, 0.80, 0, 1.20, 0.58, 1, -0.50, 0.02, 1],   // čelné
    [1.42, 0.045, 0.72, 0, 1.19, -0.86, 1, 0.45, 0.02, 1],   // zadné
    [0.03, 0.46, 1.46, 0.775, 1.16, -0.14, 1, 0, 0.015, 1],  // bočné P
    [0.03, 0.46, 1.46, -0.775, 1.16, -0.14, 1, 0, 0.015, 1], // bočné V
  ],
  wp: [[-0.85, 1.35], [0.85, 1.35], [-0.85, -1.35], [0.85, -1.35]],
  head: [0.58, 0.70, 2.10], brake: [0.58, 0.78, -2.10], blob: [1.05, 2.25],
};

const HATCH = {
  P: [
    // Main body shell - compact hatchback
    ...(() => {
      const parts = [];
      // Lower body
      parts.push(curvedPanel(1.78, 0.52, 3.95, 0, 0.64, 0, TONE_PAINT, 0.92, 0.88));
      // Hood
      parts.push(curvedPanel(1.70, 0.15, 1.15, 0, 0.93, 1.30, TONE_PAINT, 0.95, 1.0));
      // Rear hatch (sloped)
      parts.push(curvedPanel(1.60, 0.12, 1.90, 0, 1.46, -0.28, TONE_PAINT, 1.0, 0.75));
      // Roof (higher rear for hatchback)
      parts.push(curvedPanel(1.66, 0.50, 0.16, 0, 1.15, -1.88, TONE_PAINT, 1.0, 1.0));
      return parts;
    })(),
    // Front fender flares
    ...(() => {
      const parts = [];
      for (const sx of [-1, 1]) {
        parts.push(curvedPanel(0.20, 0.35, 0.7, sx * 0.90, 0.75, 1.0, TONE_PAINT));
        parts.push(wheelWell(sx * 0.83, 0.33, 1.20, TONE_DARK));
        parts.push(curvedPanel(0.20, 0.35, 0.7, sx * 0.90, 0.75, -1.0, TONE_PAINT));
        parts.push(wheelWell(sx * 0.83, 0.33, -1.28, TONE_DARK));
      }
      return parts;
    })(),
    // Pillars
    part([], 0.07, 0.60, 0.10, 0.75, 1.24, 0.66, TONE_PAINT, -0.55, 0.03, 1),
    part([], 0.07, 0.60, 0.10, -0.75, 1.24, 0.66, TONE_PAINT, -0.55, 0.03, 1),
    part([], 0.07, 0.62, 0.10, 0.76, 1.24, -1.24, TONE_PAINT, 0.62, 0.03, 1),
    part([], 0.07, 0.62, 0.10, -0.76, 1.24, -1.24, TONE_PAINT, 0.62, 0.03, 1),
    part([], 0.05, 0.54, 0.07, 0.78, 1.22, -0.20, TONE_DARK, 0, 0.02, 1),
    part([], 0.05, 0.54, 0.07, -0.78, 1.22, -0.20, TONE_DARK, 0, 0.02, 1),
    // Bumpers
    part([], 1.82, 0.24, 0.18, 0, 0.52, 1.92, TONE_PAINT, 0, 0.07, 1),
    part([], 1.82, 0.24, 0.18, 0, 0.52, -1.94, TONE_PAINT, 0, 0.07, 1),
    // Grille mesh
    grilleMesh(1.5, 0.012, 0.05, 0, 0.70, 1.99, 10, TONE_DARK),
    // Grille surround
    part([], 0.78, 0.15, 0.06, 0, 0.70, 1.99, TONE_DARK, 0, 0.02, 1),
    // Rear hatch strip
    part([], 1.52, 0.12, 0.05, 0, 0.95, -2.00, TONE_DARK, 0, 0.02, 1),
    // Rocker panels
    part([], 1.84, 0.08, 2.20, 0, 0.40, 0, TONE_MID, 0, 0.03, 1),
    // Mirrors
    part([], 0.12, 0.05, 0.06, 0.89, 1.10, 0.56, TONE_DARK, 0, 0.015, 1),
    part([], 0.12, 0.05, 0.06, -0.89, 1.10, 0.56, TONE_DARK, 0, 0.015, 1),
    part([], 0.10, 0.13, 0.18, 0.975, 1.10, 0.56, TONE_DARK, 0, 0.03, 1),
    part([], 0.10, 0.13, 0.18, -0.975, 1.10, 0.56, TONE_DARK, 0, 0.03, 1),
    // Door handles
    part([], 0.02, 0.04, 0.15, 0.895, 0.95, 0.40, TONE_CHR, 0, 0.012, 1),
    part([], 0.02, 0.04, 0.15, -0.895, 0.95, 0.40, TONE_CHR, 0, 0.012, 1),
    part([], 0.02, 0.04, 0.15, 0.895, 0.95, -0.45, TONE_CHR, 0, 0.012, 1),
    part([], 0.02, 0.04, 0.15, -0.895, 0.95, -0.45, TONE_CHR, 0, 0.012, 1),
    // Roof antenna
    part([], 0.012, 0.30, 0.012, 0.45, 1.55, -0.65, TONE_CHR, 0, 0.006, 6),
  ],
  G: [
    [1.46, 0.045, 0.85, 0, 1.26, 0.60, 1, -0.58, 0.02, 1],
    [1.40, 0.50, 0.04, 0, 1.22, -1.90, 1, 0.25, 0.02, 1],
    [0.03, 0.50, 1.60, 0.78, 1.22, -0.30, 1, 0, 0.015, 1],
    [0.03, 0.50, 1.60, -0.78, 1.22, -0.30, 1, 0, 0.015, 1],
  ],
  wp: [[-0.84, 1.20], [0.84, 1.20], [-0.84, -1.28], [0.84, -1.28]],
  head: [0.56, 0.72, 1.96], brake: [0.56, 0.80, -1.97], blob: [1.02, 2.05],
};

const VAN = {
  P: [
    // Main body shell - boxy van
    ...(() => {
      const parts = [];
      // Cargo box
      parts.push(curvedPanel(1.88, 1.30, 3.30, 0, 1.15, -0.50, TONE_PAINT, 1.0, 1.0));
      // Cab floor
      parts.push(curvedPanel(1.88, 0.50, 1.60, 0, 0.70, 1.45, TONE_PAINT, 1.0, 1.0));
      // Short hood
      parts.push(curvedPanel(1.84, 0.30, 0.75, 0, 0.98, 1.95, TONE_PAINT, 1.0, 1.0));
      // Roof
      parts.push(curvedPanel(1.80, 0.06, 3.20, 0, 1.83, -0.50, TONE_PAINT, 1.0, 1.0));
      return parts;
    })(),
    // A-pillars
    part([], 0.08, 0.75, 0.10, 0.80, 1.30, 1.28, TONE_PAINT, -0.60, 0.03, 1),
    part([], 0.08, 0.75, 0.10, -0.80, 1.30, 1.28, TONE_PAINT, -0.60, 0.03, 1),
    // Rear doors
    part([], 1.80, 1.10, 0.08, 0, 1.20, -2.16, TONE_PAINT, 0, 0.05, 1),
    // Bumpers
    part([], 1.92, 0.30, 0.20, 0, 0.50, 2.28, TONE_PAINT, 0, 0.07, 1),
    part([], 1.92, 0.30, 0.18, 0, 0.50, -2.24, TONE_PAINT, 0, 0.07, 1),
    // Grille
    part([], 1.05, 0.28, 0.06, 0, 0.90, 2.32, TONE_DARK, 0, 0.02, 1),
    // Rocker panels
    part([], 1.90, 0.10, 3.60, 0, 0.36, 0, TONE_MID, 0, 0.03, 1),
    // Front fender flares & wheel wells
    ...(() => {
      const parts = [];
      for (const sx of [-1, 1]) {
        parts.push(curvedPanel(0.24, 0.45, 1.0, sx * 0.95, 0.85, 1.45, TONE_PAINT));
        parts.push(wheelWell(sx * 0.88, 0.35, 1.55, TONE_DARK));
        parts.push(curvedPanel(0.24, 0.45, 1.0, sx * 0.95, 0.85, -1.5, TONE_PAINT));
        parts.push(wheelWell(sx * 0.88, 0.35, -1.60, TONE_DARK));
      }
      return parts;
    })(),
    // Mirrors (large)
    part([], 0.14, 0.06, 0.08, 0.94, 1.30, 0.95, TONE_DARK, 0, 0.02, 1),
    part([], 0.14, 0.06, 0.08, -0.94, 1.30, 0.95, TONE_DARK, 0, 0.02, 1),
    part([], 0.10, 0.26, 0.20, 1.05, 1.30, 0.95, TONE_DARK, 0, 0.03, 1),
    part([], 0.10, 0.26, 0.20, -1.05, 1.30, 0.95, TONE_DARK, 0, 0.03, 1),
    // Door handles
    part([], 0.02, 0.05, 0.18, 0.945, 1.00, 0.60, TONE_CHR, 0, 0.012, 1),
    part([], 0.02, 0.05, 0.18, -0.945, 1.00, 0.60, TONE_CHR, 0, 0.012, 1),
    part([], 0.02, 0.05, 0.18, 0.945, 1.00, -0.70, TONE_CHR, 0, 0.012, 1),
    part([], 0.02, 0.05, 0.18, -0.945, 1.00, -0.70, TONE_CHR, 0, 0.012, 1),
    // Roof rails
    part([], 0.06, 0.06, 1.80, 0.70, 1.66, -0.20, TONE_DARK, 0, 0.025, 1),
    part([], 0.06, 0.06, 1.80, -0.70, 1.66, -0.20, TONE_DARK, 0, 0.025, 1),
    // Roof antenna
    part([], 0.012, 0.30, 0.012, 0.45, 1.95, -0.65, TONE_CHR, 0, 0.006, 6),
  ],
  G: [
    [1.70, 0.045, 1.10, 0, 1.42, 1.05, 1, -0.65, 0.02, 1],
    [0.03, 0.55, 0.95, 0.935, 1.25, 0.55, 1, 0, 0.015, 1],
    [0.03, 0.55, 0.95, -0.935, 1.25, 0.55, 1, 0, 0.015, 1],
  ],
  wp: [[-0.92, 1.55], [0.92, 1.55], [-0.92, -1.60], [0.92, -1.60]],
  head: [0.62, 0.95, 2.30], brake: [0.75, 1.10, -2.26], blob: [1.12, 2.50],
};

const SUV = {
  P: [
    // Main body shell - taller SUV with roof rails
    ...(() => {
      const parts = [];
      // Lower body
      parts.push(curvedPanel(1.86, 0.62, 4.35, 0, 0.74, 0, TONE_PAINT, 0.90, 0.90));
      // Hood (higher)
      parts.push(curvedPanel(1.78, 0.16, 1.25, 0, 1.06, 1.40, TONE_PAINT, 0.95, 1.0));
      // Rear body
      parts.push(curvedPanel(1.68, 0.12, 2.00, 0, 1.56, -0.20, TONE_PAINT, 1.0, 0.88));
      // Roof (higher)
      parts.push(curvedPanel(1.72, 0.42, 0.16, 0, 1.32, -2.00, TONE_PAINT, 1.0, 1.0));
      return parts;
    })(),
    // Front fender flares & wheel wells
    ...(() => {
      const parts = [];
      for (const sx of [-1, 1]) {
        parts.push(curvedPanel(0.25, 0.45, 1.0, sx * 0.95, 0.85, 1.2, TONE_PAINT));
        parts.push(wheelWell(sx * 0.88, 0.38, 1.38, TONE_DARK));
        parts.push(curvedPanel(0.25, 0.45, 1.0, sx * 0.95, 0.85, -1.2, TONE_PAINT));
        parts.push(wheelWell(sx * 0.88, 0.38, -1.40, TONE_DARK));
      }
      return parts;
    })(),
    // Pillars
    part([], 0.07, 0.60, 0.10, 0.78, 1.34, 0.70, TONE_PAINT, -0.48, 0.03, 1),
    part([], 0.07, 0.60, 0.10, -0.78, 1.34, 0.70, TONE_PAINT, -0.48, 0.03, 1),
    part([], 0.07, 0.60, 0.10, 0.79, 1.34, -1.15, TONE_PAINT, 0.38, 0.03, 1),
    part([], 0.07, 0.60, 0.10, -0.79, 1.34, -1.15, TONE_PAINT, 0.38, 0.03, 1),
    part([], 0.05, 0.55, 0.07, 0.80, 1.32, -0.25, TONE_DARK, 0, 0.02, 1),
    part([], 0.05, 0.55, 0.07, -0.80, 1.32, -0.25, TONE_DARK, 0, 0.02, 1),
    // Bumpers
    part([], 1.90, 0.30, 0.20, 0, 0.56, 2.10, TONE_PAINT, 0, 0.07, 1),
    part([], 1.90, 0.30, 0.20, 0, 0.56, -2.10, TONE_PAINT, 0, 0.07, 1),
    // Grille
    part([], 0.85, 0.22, 0.06, 0, 0.86, 2.18, TONE_DARK, 0, 0.02, 1),
    // Rear license strip
    part([], 1.55, 0.12, 0.05, 0, 1.02, -2.17, TONE_DARK, 0, 0.02, 1),
    // Rocker panels (wider)
    part([], 1.88, 0.09, 2.50, 0, 0.46, 0, TONE_MID, 0, 0.03, 1),
    // Mirrors
    part([], 0.12, 0.05, 0.06, 0.92, 1.20, 0.62, TONE_DARK, 0, 0.015, 1),
    part([], 0.12, 0.05, 0.06, -0.92, 1.20, 0.62, TONE_DARK, 0, 0.015, 1),
    part([], 0.11, 0.14, 0.18, 1.005, 1.20, 0.62, TONE_DARK, 0, 0.03, 1),
    part([], 0.11, 0.14, 0.18, -1.005, 1.20, 0.62, TONE_DARK, 0, 0.03, 1),
    // Door handles
    part([], 0.02, 0.04, 0.16, 0.935, 1.02, 0.40, TONE_CHR, 0, 0.012, 1),
    part([], 0.02, 0.04, 0.16, -0.935, 1.02, 0.40, TONE_CHR, 0, 0.012, 1),
    part([], 0.02, 0.04, 0.16, 0.935, 1.02, -0.55, TONE_CHR, 0, 0.012, 1),
    part([], 0.02, 0.04, 0.16, -0.935, 1.02, -0.55, TONE_CHR, 0, 0.012, 1),
    // Roof rails
    part([], 0.06, 0.06, 1.80, 0.70, 1.66, -0.20, TONE_DARK, 0, 0.025, 1),
    part([], 0.06, 0.06, 1.80, -0.70, 1.66, -0.20, TONE_DARK, 0, 0.025, 1),
    // Roof antenna
    part([], 0.012, 0.30, 0.012, 0.45, 1.85, -0.65, TONE_CHR, 0, 0.006, 6),
  ],
  G: [
    [1.52, 0.045, 0.85, 0, 1.36, 0.66, 1, -0.50, 0.02, 1],
    [1.48, 0.045, 0.80, 0, 1.34, -1.22, 1, 0.42, 0.02, 1],
    [0.03, 0.52, 1.70, 0.81, 1.32, -0.28, 1, 0, 0.015, 1],
    [0.03, 0.52, 1.70, -0.81, 1.32, -0.28, 1, 0, 0.015, 1],
  ],
  wp: [[-0.93, 1.40], [0.93, 1.40], [-0.93, -1.40], [0.93, -1.40]],
  head: [0.60, 0.90, 2.14], brake: [0.60, 0.98, -2.12], blob: [1.10, 2.35],
};

export const CAR_TYPES = [SEDAN, HATCH, VAN, SUV];

// Sklo kabíny: NIE S.MAT.glass (fasádne sklo je takmer zrkadlo s envMap 1.5 —
// obloha ho vypaluje do biela a kabína vyzerá ako otvorená vaňa). Auto-sklo je
// tmavý, mierne drsný laminát: silueta drží, odraz je rozmazaný a tlmený.
export function makeCarGlassMaterial() {
  return new THREE.MeshPhysicalMaterial({
    color: 0x141c26, roughness: 0.18, metalness: 0.0,
    clearcoat: 0.9, clearcoatRoughness: 0.12, envMapIntensity: 0.5,
  });
}

// distribúcia typov: sedan/hatch drvá, van občas, SUV málo (reálny mix mesta)
const VT_SEQ = [0, 1, 0, 1, 0, 2, 1, 0, 3, 1, 0, 2, 1, 3, 0, 1];
export function nextVt(seq) { return VT_SEQ[seq % VT_SEQ.length]; }

// vyskladá geometriu typu: group0 = lak+tmavé detaily (vertexColors),
// group1 = sklo. Anchor je (0,0,0) v bode, kam kreslí drawCars (y=0.62 nad zemou).
export function buildTypeGeometry(t) {
  const spec = CAR_TYPES[t];
  const paint = [], glass = [];
  for (const p of spec.P) {
    if (p instanceof THREE.BufferGeometry) paint.push(p);
    else part(paint, p[0], p[1], p[2], p[3], p[4], p[5], p[6], p[7], p[8], p[9]);
  }
  for (const g of spec.G) {
    if (g instanceof THREE.BufferGeometry) glass.push(g);
    else part(glass, g[0], g[1], g[2], g[3], g[4], g[5], 1, g[7], g[8], g[9]);
  }
  const fused = mergeGeometries([fuse(paint), fuse(glass)], true); // 2 groupy
  fused.translate(0, -0.62, 0);
  return fused;
}
