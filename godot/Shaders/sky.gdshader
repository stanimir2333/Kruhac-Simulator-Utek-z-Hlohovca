shader_type sky;

// Procedurálna obloha (GTA IV / zlatá hodina): atmosférický gradient,
// Mieho žiara a kotúč slnka, slnečné lúče, dve vrstvy objemovo tieňovaných
// oblakov (kumuly + vysoká cirrovitá vrstva), hviezdy s mliečnou dráhou
// a mesiac s fázou. Shader je statický (bez TIME), takže radiačná mapa sa
// prepočíta len po zmene uniformov (Main kvantuje fázu dňa).
// Farby sú v lineárnom HDR priestore (žiadny source_color prevod).

uniform vec3 top_color = vec3(0.08, 0.22, 0.50);
uniform vec3 horizon_color = vec3(0.60, 0.72, 0.86);
uniform vec3 ground_color = vec3(0.15, 0.18, 0.13);
uniform vec3 sunset_color = vec3(0.98, 0.54, 0.26);
uniform vec3 sun_dir = vec3(0.0, 1.0, 0.0);
uniform vec3 sun_color = vec3(1.0, 0.95, 0.86);
uniform float sun_energy = 1.0;
uniform vec3 moon_dir = vec3(0.0, 1.0, 0.0);
uniform float night_amount = 0.0;
uniform float sunset_amount = 0.0;
uniform float star_amount = 0.0;
uniform float cloud_amount = 0.42;
uniform vec3 cloud_color = vec3(0.90, 0.92, 0.96);
uniform float cloud_dark = 0.0;
uniform float sun_rays = 0.0;

float hash12(vec2 p) {
    vec3 p3 = fract(vec3(p.xyx) * 0.1031);
    p3 += dot(p3, p3.yzx + 33.33);
    return fract((p3.x + p3.y) * p3.z);
}

float value_noise(vec2 p) {
    vec2 i = floor(p);
    vec2 f = fract(p);
    f = f * f * (3.0 - 2.0 * f);
    float a = hash12(i);
    float b = hash12(i + vec2(1.0, 0.0));
    float c = hash12(i + vec2(0.0, 1.0));
    float d = hash12(i + vec2(1.0, 1.0));
    return mix(mix(a, b, f.x), mix(c, d, f.x), f.y);
}

float fbm(vec2 p) {
    float v = 0.0;
    float a = 0.5;
    for (int i = 0; i < 5; i++) {
        v += a * value_noise(p);
        p = p * 2.03 + vec2(17.1, 9.2);
        a *= 0.5;
    }
    return v;
}

// hustota chmár: domenová deformácia + erózia detailom
float cloud_field(vec2 cp) {
    vec2 warp = vec2(fbm(cp * 0.55 + vec2(4.1, 1.7)), fbm(cp * 0.55 + vec2(-2.3, 8.4)));
    float base = fbm(cp * 1.20 + warp * 0.85 + vec2(3.7, 1.9));
    float detail = fbm(cp * 3.10 + vec2(-7.2, 4.4));
    return base * 0.78 + detail * 0.22;
}

// Vysoká riedka vrstva (cirry) — dlhé ťahané prúžky
float cirrus_field(vec2 cp) {
    vec2 sp = vec2(cp.x * 0.55 + cp.y * 0.30, cp.y * 2.10 - cp.x * 0.35);
    float c = fbm(sp * 1.7 + vec2(11.3, 2.9));
    float c2 = fbm(sp * 4.3 + vec2(-3.1, 6.2));
    return smoothstep(0.50, 0.88, c * 0.70 + c2 * 0.30);
}

void sky() {
    vec3 dir = normalize(EYEDIR);
    float h = dir.y;
    vec3 sdir = normalize(sun_dir);
    vec3 mdir = normalize(moon_dir);

    float up = clamp(h, 0.0, 1.0);
    // ---------- atmosférický gradient ----------
    vec3 col = mix(horizon_color, top_color, pow(up, 0.42));
    // jemná tmavšia zenitová kupola, aby nebo nebolo ploché
    col = mix(col, top_color * 0.86, smoothstep(0.55, 1.0, up) * 0.55);

    float sun_visible = smoothstep(-0.085, 0.055, sdir.y);
    float mu = max(dot(dir, sdir), 0.0);
    float sd = dot(dir, sdir);

    // ---------- teplý pás pri obzore v smere slnka (západ/východ) ----------
    float horizon_band = exp(-abs(h) * 5.0);
    vec2 dir_xz = normalize(vec3(dir.x, 0.0001, dir.z)).xz;
    vec2 sun_xz = normalize(vec3(sdir.x, 0.0001, sdir.z)).xz;
    float sun_az = max(dot(dir_xz, sun_xz), 0.0);
    col = mix(col, sunset_color, clamp(sunset_amount * horizon_band * (0.18 + 0.82 * pow(sun_az, 2.2)), 0.0, 0.88));

    // ---------- slnko: Mieho opar + koróna + kotúč ----------
    // široký teplý opar okolo slnka (rozptyl v prachu)
    col += sun_color * sun_energy * sun_visible * (
        pow(mu, 6.0) * 0.12 +
        pow(mu, 36.0) * 0.40 +
        pow(mu, 340.0) * 2.20 +
        pow(mu, 2400.0) * 9.0);
    // samotný kotúč slnka s mäkkým okrajom
    float disk = smoothstep(0.99962, 0.99986, sd);
    col += sun_color * sun_energy * sun_visible * disk * 16.0;

    // ---------- slnečné lúče (uhlové prúžky) ----------
    if (sun_rays > 0.001 && sun_visible > 0.001) {
        vec3 rup = abs(sdir.y) < 0.98 ? vec3(0.0, 1.0, 0.0) : vec3(1.0, 0.0, 0.0);
        vec3 rx = normalize(cross(rup, sdir));
        vec3 ry = cross(sdir, rx);
        float facing = dot(dir, sdir);
        vec2 rp = vec2(dot(dir, rx), dot(dir, ry)) / max(facing, 0.06);
        float ang = atan(rp.y, rp.x);
        float dist = length(rp);
        float rn = value_noise(vec2(ang * 4.0 + 2.3, 3.1)) * 0.55
                 + value_noise(vec2(ang * 11.0 + 7.7, 8.4)) * 0.30
                 + value_noise(vec2(ang * 23.0 + 1.3, 5.6)) * 0.15;
        float streak = smoothstep(0.42, 0.86, rn);
        float radial = exp(-dist * 1.55) * smoothstep(0.0, 0.10, facing);
        float above = smoothstep(-0.04, 0.20, h);
        col += sun_color * sun_energy * sun_visible * sun_rays *
               streak * radial * above * 0.9;
    }

    // ---------- hviezdy + mliečna dráha ----------
    if (star_amount > 0.001 && h > -0.02) {
        vec2 sp = vec2(atan(dir.z, dir.x), asin(clamp(h, -1.0, 1.0)));
        // malé aj veľké hviezdy v dvoch vrstvách
        for (int layer = 0; layer < 2; layer++) {
            float dens = layer == 0 ? 64.0 : 128.0;
            vec2 g = sp * vec2(dens, dens * 1.25);
            vec2 gi = floor(g);
            vec2 gf = fract(g) - 0.5;
            float rnd = hash12(gi + float(layer) * 17.0);
            vec2 off = vec2(hash12(gi + vec2(5.3, 1.7)), hash12(gi + vec2(9.1, 4.3))) - 0.5;
            float d = length(gf - off * 0.7);
            float thr = layer == 0 ? 0.945 : 0.975;
            float star = step(thr, rnd) * smoothstep(layer == 0 ? 0.16 : 0.10, 0.01, d);
            float mag = 0.35 + 0.65 * hash12(gi + vec2(13.7, 3.1));
            vec3 tint = mix(vec3(0.78, 0.86, 1.0), vec3(1.0, 0.90, 0.74), hash12(gi + vec2(2.9, 8.4)));
            col += tint * star * mag * star_amount * smoothstep(-0.02, 0.16, h) * (layer == 0 ? 2.3 : 1.3);
        }
        // jemná mliečna dráha: pás so šumom naprieč nebom
        float band = exp(-pow(dot(dir, normalize(vec3(0.45, 0.55, -0.70))) * 2.6, 2.0));
        float mw = band * (0.25 + 0.75 * fbm(sp * 3.5 + vec2(2.1, 5.4)));
        col += vec3(0.52, 0.60, 0.82) * mw * 0.10 * star_amount * smoothstep(0.0, 0.25, h);
    }

    // ---------- nočné svetlo mesta pri obzore (teplý oranžový opar) ----------
    if (night_amount > 0.001) {
        float city = exp(-abs(h) * 9.0) * smoothstep(-0.10, 0.06, h);
        col += vec3(0.30, 0.18, 0.09) * city * night_amount * 0.55;
    }

    // ---------- mesiac ----------
    float md = max(dot(dir, mdir), 0.0);
    float moon_vis = smoothstep(-0.05, 0.08, mdir.y);
    if (night_amount > 0.001) {
        float halo = pow(md, 180.0) * 0.35 + pow(md, 16.0) * 0.05 + pow(md, 3.0) * 0.012;
        float disc = smoothstep(0.99930, 0.99970, md);
        // jemné škvrny na kotúči (krátery)
        vec3 mup = abs(mdir.y) < 0.95 ? vec3(0.0, 1.0, 0.0) : vec3(1.0, 0.0, 0.0);
        vec3 mx = normalize(cross(mup, mdir));
        vec3 my = cross(mdir, mx);
        vec2 muv = vec2(dot(dir, mx), dot(dir, my)) * 9.0;
        float cr = fbm(muv * 1.7 + vec2(3.2, 7.1));
        float moon_shade = 0.80 + 0.20 * smoothstep(0.35, 0.65, cr);
        col += vec3(0.82, 0.88, 1.0) * night_amount * moon_vis *
               (disc * 2.1 * moon_shade + halo);
    }

    // ---------- oblaky ----------
    if (cloud_amount > 0.001 && h > 0.005) {
        vec2 cp = dir.xz / (h + 0.20);
        // smer posunu k slnku v rovine oblohy (pre vlastné tieňovanie oblakov)
        vec2 sun_shift = normalize(sdir.xz + vec2(0.0001, 0.0001)) * 0.46;

        // kumulová vrstva: svetlá strana k slnku, tmavšia spodná/odvrátená
        float dens = cloud_field(cp * 1.15);
        float cover = 0.52 - cloud_amount * 0.16;
        float cloud = smoothstep(cover, cover + 0.24, dens);
        if (cloud > 0.001) {
            float dens_sun = cloud_field((cp + sun_shift) * 1.15);
            // svetlo preniká tenkými časťami; husté jadro je tmavšie
            float lit = clamp(1.0 - (dens_sun - dens) * 2.4, 0.0, 1.0);
            float body = clamp(1.0 - dens * 0.85, 0.0, 1.0);
            float light_amt = clamp(lit * 0.75 + body * 0.45, 0.0, 1.0);
            // teplejší odlesk od slnka pri nízkej elevácii
            vec3 lit_col = cloud_color * (0.72 + 0.55 * light_amt);
            lit_col += sun_color * sun_energy * sun_visible * pow(mu, 10.0) * 0.30 * light_amt;
            vec3 dark_col = mix(cloud_color * 0.44, vec3(0.065, 0.085, 0.125), clamp(cloud_dark + 0.25, 0.0, 1.0));
            vec3 cc = mix(dark_col, lit_col, clamp(light_amt * 1.15, 0.0, 1.0));
            // tenké okraje presvitajú (silver lining)
            float edge = smoothstep(cover, cover + 0.10, dens);
            cc += sun_color * sun_energy * sun_visible * (1.0 - edge) * 0.35 * cloud;
            float fade = smoothstep(0.005, 0.20, h);
            col = mix(col, cc, cloud * cloud_amount * fade * 0.94);
        }

        // vysoká cirrovitá vrstva (riedke dlhé prúžky)
        if (h > 0.06) {
            vec2 cp2 = dir.xz / (h + 0.55);
            float ci = cirrus_field(cp2 * 1.15 + vec2(2.4, -1.8));
            vec3 ci_col = cloud_color * 0.95 + sun_color * sun_energy * sun_visible * pow(mu, 5.0) * 0.45;
            ci_col = mix(ci_col, vec3(0.09, 0.11, 0.16), clamp(cloud_dark, 0.0, 1.0) * 0.85);
            float ci_fade = smoothstep(0.06, 0.30, h);
            col = mix(col, ci_col, ci * cloud_amount * ci_fade * 0.42);
        }
    }

    // ---------- pod obzorom plynulý prechod do zeme ----------
    col = mix(col, ground_color, smoothstep(0.0, -0.12, h));
    COLOR = col;
}
