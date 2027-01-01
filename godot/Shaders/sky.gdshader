shader_type sky;

// Procedurálna obloha: gradient, opar pri obzore, teplý pás pri západe,
// slnečný kotúč so žiarou, hviezdy, mesiac a statické oblaky (fbm).
// Zámerne nepoužíva TIME — radiačná mapa sa tak nemusí prepočítavať
// každú snímku; Main mení uniformy len po kvantovaní fázy dňa.
// Farby sú v lineárnom HDR priestore (žiadny source_color prevod), aby
// ladili s expozíciou a ACES tonemappingom.

uniform vec3 top_color = vec3(0.15, 0.34, 0.68);
uniform vec3 horizon_color = vec3(0.64, 0.76, 0.89);
uniform vec3 ground_color = vec3(0.19, 0.23, 0.17);
uniform vec3 sunset_color = vec3(0.95, 0.52, 0.28);
uniform vec3 sun_dir = vec3(0.0, 1.0, 0.0);
uniform vec3 sun_color = vec3(1.0, 0.95, 0.86);
uniform float sun_energy = 1.0;
uniform vec3 moon_dir = vec3(0.0, 1.0, 0.0);
uniform float night_amount = 0.0;
uniform float sunset_amount = 0.0;
uniform float star_amount = 0.0;
uniform float cloud_amount = 0.34;
uniform vec3 cloud_color = vec3(0.78, 0.83, 0.90);
uniform float cloud_dark = 0.0;
uniform float sun_rays = 0.0; // 0 = žiadne, 1 = plné slnečné lúče (Main podľa fázy dňa a búrky)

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
    for (int i = 0; i < 4; i++) {
        v += a * value_noise(p);
        p = p * 2.03 + vec2(17.1, 9.2);
        a *= 0.5;
    }
    return v;
}

void sky() {
    vec3 dir = normalize(EYEDIR);
    float h = dir.y;
    vec3 sdir = normalize(sun_dir);
    vec3 mdir = normalize(moon_dir);

    // gradient oblohy
    float up = clamp(h, 0.0, 1.0);
    vec3 col = mix(horizon_color, top_color, pow(up, 0.48));

    // opar pri obzore + teplý pás pri západe/východe v smere slnka
    float horizon_band = exp(-abs(h) * 5.5);
    vec2 dir_xz = normalize(vec3(dir.x, 0.0001, dir.z)).xz;
    vec2 sun_xz = normalize(vec3(sdir.x, 0.0001, sdir.z)).xz;
    float sun_az = max(dot(dir_xz, sun_xz), 0.0);
    col = mix(col, sunset_color, clamp(sunset_amount * horizon_band * (0.25 + 0.75 * pow(sun_az, 2.5)), 0.0, 0.85));

    // slnko: žiara + kotúč (pod obzorom zmizne)
    float sd = max(dot(dir, sdir), 0.0);
    float sun_visible = smoothstep(-0.08, 0.06, sdir.y);
    col += sun_color * sun_energy * sun_visible *
           (pow(sd, 900.0) * 14.0 + pow(sd, 36.0) * 0.42 + pow(sd, 6.0) * 0.08);

    // slnečné lúče (god rays): uhlové prúžky okolo smeru slnka, miznú
    // ďalej od slnka aj pod obzorom; kreslia sa pred oblakmi, takže oblaky
    // ich prirodzene prekryjú
    if (sun_rays > 0.001 && sun_visible > 0.001) {
        vec3 rup = abs(sdir.y) < 0.98 ? vec3(0.0, 1.0, 0.0) : vec3(1.0, 0.0, 0.0);
        vec3 rx = normalize(cross(rup, sdir));
        vec3 ry = cross(sdir, rx);
        float facing = dot(dir, sdir);
        vec2 rp = vec2(dot(dir, rx), dot(dir, ry)) / max(facing, 0.06);
        float ang = atan(rp.y, rp.x);
        float dist = length(rp);
        // dva octavy šumu po uhle → rôzne dlhé prúžky
        float rn = value_noise(vec2(ang * 5.0 + 2.3, 3.1)) * 0.62
                 + value_noise(vec2(ang * 13.0 + 7.7, 8.4)) * 0.38;
        float streak = smoothstep(0.46, 0.86, rn);
        float radial = exp(-dist * 1.9) * smoothstep(0.0, 0.08, facing);
        // nad obzorom, nech lúče nesvietia cez zem
        float above = smoothstep(-0.04, 0.22, h);
        col += sun_color * sun_energy * sun_visible * sun_rays *
               streak * radial * above * 0.85;
    }

    // hviezdy: statické bodky v sférických bunkách, jas aj teplota podľa hashu
    if (star_amount > 0.001 && h > -0.02) {
        vec2 sp = vec2(atan(dir.z, dir.x), asin(clamp(h, -1.0, 1.0)));
        vec2 g = sp * vec2(72.0, 92.0);
        vec2 gi = floor(g);
        vec2 gf = fract(g) - 0.5;
        float rnd = hash12(gi);
        vec2 off = vec2(hash12(gi + vec2(5.3, 1.7)), hash12(gi + vec2(9.1, 4.3))) - 0.5;
        float d = length(gf - off * 0.66);
        float star = step(0.935, rnd) * smoothstep(0.14, 0.015, d);
        float mag = 0.35 + 0.65 * hash12(gi + vec2(13.7, 3.1));
        vec3 tint = mix(vec3(0.78, 0.86, 1.0), vec3(1.0, 0.90, 0.74), hash12(gi + vec2(2.9, 8.4)));
        col += tint * star * mag * star_amount * smoothstep(-0.02, 0.18, h) * 1.4;
    }

    // mesiac: kotúč s mäkkým okrajom + halo
    float md = max(dot(dir, mdir), 0.0);
    float moon_vis = smoothstep(-0.05, 0.08, mdir.y);
    col += vec3(0.82, 0.88, 1.0) * night_amount * moon_vis *
           (smoothstep(0.99935, 0.99972, md) * 1.9 + pow(md, 180.0) * 0.35 + pow(md, 16.0) * 0.05);

    // oblaky: statické fbm v projekcii na oblohu, vysoko nad obzorom
    if (cloud_amount > 0.001 && h > 0.01) {
        vec2 cp = dir.xz / (h + 0.22);
        float c = fbm(cp * 1.25 + vec2(3.7, 1.9));
        float c2 = fbm(cp * 2.7 + vec2(-7.2, 4.4));
        float cloud = smoothstep(0.50, 0.78, c * 0.78 + c2 * 0.22);
        float fade = smoothstep(0.01, 0.22, h);
        vec3 cc = mix(cloud_color, vec3(0.07, 0.09, 0.14), cloud_dark);
        // slnečné podsvietenie okrajov oblakov
        cc += sun_color * sun_energy * sun_visible * pow(sd, 6.0) * 0.35;
        col = mix(col, cc, cloud * cloud_amount * fade);
    }

    // pod obzorom plynulý prechod do zeme (žiadny tvrdý šev)
    col = mix(col, ground_color, smoothstep(0.0, -0.12, h));
    COLOR = col;
}
