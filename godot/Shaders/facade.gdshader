shader_type spatial;
render_mode cull_disabled, diffuse_burley, specular_schlick_ggx;

// Procedurálna fasáda budov (Forward+):
//  - okná v 3×3 m module (UV.x = vzdialenosť po stene / 3, UV.y = výška od
//    základu budovy / 3), podlažia a variácia okien cez svetovú výšku a hash
//    zo svetových súradníc (MODEL_MATRIX vo vertex shaderi → world pos),
//  - rám + vnorený otvor + parapet so reliéfom (NORMAL_MAP / ROUGHNESS),
//  - sklo s odrazom oblohy (nízka roughness + metallic/Fresnel) a jemnou
//    hĺbkou interiéru (strop, rohy, záclony/žalúzie, náhodná tmavosť),
//  - v noci teplá emisia niektorých okien (uniform night, SetNight),
//  - COLOR.rgb = vertex tint steny (špina, sokel, mach, rímsa), COLOR.a =
//    maska fasády (1 = hlavná plocha, 0 = sokel/mach/špina/rímsa/dvere/
//    balkóny/strešná technika) — cez masku sa okná nekreslia.

uniform int zone_kind = 0;       // 0 dom, 1 panelák, 2 priemysel, 3 kostol, 4 občianske, 5 služby
uniform int light_variant = 0;   // 0..2 variant rozsvietenia
uniform float night = 0.0;       // 0 = deň, 1 = noc (Main → BuildingBuilder.SetNight)
uniform vec3 wall_tint : source_color = vec3(0.88, 0.85, 0.78);
// foto PBR textúry steny (Data/buildings, prevzaté z web assets);
// photo_mix = 0 → stará procedurálna omietka, 1 → fototextúra
uniform sampler2D wall_diffuse : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D wall_normal : hint_normal, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D wall_roughness : filter_linear_mipmap_anisotropic, repeat_enable;
uniform float photo_mix = 0.0;
uniform float wall_tile = 2.5;   // veľkosť jedného opakovania textúry steny v metroch

varying vec3 v_world_pos;
varying vec3 v_world_n;

float hash12(vec2 p) {
    vec3 p3 = fract(vec3(p.xyx) * 0.1031);
    p3 += dot(p3, p3.yzx + 33.33);
    return fract((p3.x + p3.y) * p3.z);
}

float hash13(vec3 p3) {
    p3 = fract(p3 * 0.1031);
    p3 += dot(p3, p3.zyx + 31.32);
    return fract((p3.x + p3.y) * p3.z);
}

float vnoise(vec2 p) {
    vec2 i = floor(p);
    vec2 f = fract(p);
    f = f * f * (3.0 - 2.0 * f);
    float a = hash12(i);
    float b = hash12(i + vec2(1.0, 0.0));
    float c = hash12(i + vec2(0.0, 1.0));
    float d = hash12(i + vec2(1.0, 1.0));
    return mix(mix(a, b, f.x), mix(c, d, f.x), f.y);
}

// SDF obdĺžnika: < 0 vnútri
float sd_rect(vec2 p, vec2 c, vec2 h) {
    vec2 d = abs(p - c) - h;
    return max(d.x, d.y);
}

// Smer normály k najbližšej hrane obdĺžnika (pre reliéf rámu/otvoru)
vec2 rect_grad(vec2 p, vec2 c, vec2 h) {
    vec2 q = p - c;
    if (abs(q.x) / max(h.x, 0.001) > abs(q.y) / max(h.y, 0.001))
        return vec2(sign(q.x), 0.0);
    return vec2(0.0, sign(q.y));
}

// Výška fasády v metroch pre parallax (POM): 0 = stena, záporné = hĺbka.
// Okenný otvor je vpustený (špaleta 0,13 m), sklo ešte hlbšie (ďalších 0,24 m).
float pom_height(vec2 q, vec2 c1, vec2 h1, vec2 c2, vec2 h2, float two, vec2 fpad) {
    vec2 open_pad = fpad + vec2(0.15, 0.13);
    float dO = min(sd_rect(q, c1, h1 + open_pad), two > 0.5 ? sd_rect(q, c2, h2 + open_pad) : 1000.0);
    float dG = min(sd_rect(q, c1, h1), two > 0.5 ? sd_rect(q, c2, h2) : 1000.0);
    float recess = -0.14 * smoothstep(0.0, 0.12, -dO);
    float deep = -0.23 * smoothstep(0.0, 0.08, -dG);
    return recess + deep;
}

void vertex() {
    v_world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
    v_world_n = normalize((MODEL_MATRIX * vec4(NORMAL, 0.0)).xyz);
}

void fragment() {
    float mask = smoothstep(0.35, 0.65, COLOR.a);
    // Hlavná fasáda nesie zónový odtieň; sokel/mach/špina/rímsa/balkóny majú
    // vlastnú farbu vo vertex farbe a zónový nádych im len jemne prifarbí betón.
    vec3 masked_wall = mix(wall_tint, vec3(1.0), 0.75) * COLOR.rgb;
    vec3 wall = mix(masked_wall, wall_tint * COLOR.rgb, mask);

    // svetová výška → identita podlažia; UV.y je skutočná výška od základu
    // budovy / 3 m (rastie nahor), takže podlažie aj modul sedia na svetovú výšku
    float world_y = v_world_pos.y;
    float ux = UV.x;
    float vy = UV.y;
    float floor_f = floor(vy);
    // svetová výška základne podlažia (konštantná v celom module)
    float module_world_y = world_y - fract(vy) * 3.0;

    // lokálne súradnice v 3×3 m module (x po stene, y výška od podlahy)
    vec2 p = vec2(fract(ux) * 3.0, fract(vy) * 3.0);

    // stabilný hash okna zo svetovej pozície: stĺpec pozdĺž steny, podlažie
    // zo svetovej výšky a orientácia steny (rôzne steny = rôzne okná)
    vec2 wn = normalize(v_world_n.xz + vec2(1e-4, 1e-4));
    float along = dot(v_world_pos.xz, vec2(-wn.y, wn.x));
    float col_id = floor(along / 3.0);
    float wall_seed = dot(wn, vec2(37.0, 53.0));

    // ---------- geometria okien podľa zóny (rovnaké pre POM aj masky) ----------
    vec2 c1;
    vec2 h1;
    vec2 c2;
    vec2 h2;
    bool two = true;
    if (zone_kind == 1) {
        // panelák: široké okno v strede modulu
        c1 = vec2(1.56, 2.01);
        h1 = vec2(0.63, 0.57);
        c2 = c1;
        h2 = vec2(0.0);
        two = false;
    } else if (zone_kind == 2) {
        // hala: vysoké pásové okno cez takmer celý modul
        c1 = vec2(1.50, 2.10);
        h1 = vec2(1.27, 0.40);
        c2 = c1;
        h2 = vec2(0.0);
        two = false;
    } else if (zone_kind == 3 || zone_kind == 4) {
        // kostol / občianska budova: dve vysoké úzke okná
        c1 = vec2(0.75, 2.10);
        h1 = vec2(0.24, 0.66);
        c2 = vec2(2.25, 2.10);
        h2 = vec2(0.24, 0.66);
    } else {
        // rodinný dom / služby: dve okná s rámom
        c1 = vec2(0.81, 2.10);
        h1 = vec2(0.36, 0.45);
        c2 = vec2(2.13, 2.10);
        h2 = vec2(0.36, 0.45);
    }
    vec2 frame_pad = vec2(0.09, 0.08);

    // ---------- POM (parallax occlusion mapping): skutočná hĺbka okien ----------
    // Lúč z kamery sa v tangentovej rovine steny (os po stene, os nahor)
    // pochodí výškovým poľom fasády; nájde sa priesečník s vnoreným oknom,
    // takže z bočného pohľadu vidno špaletu rámu a sklo je naozaj hlbšie.
    // Vzdialené budovy (mimo detailu) POM vypnú, aby netrpela mobilná GPU.
    vec3 Nw = normalize(v_world_n);
    vec3 camW = (INV_VIEW_MATRIX * vec4(0.0, 0.0, 0.0, 1.0)).xyz;
    vec3 viewW = camW - v_world_pos;
    float viewDist = length(viewW);
    viewW /= max(viewDist, 0.0001);
    float dn = clamp(dot(viewW, Nw), 0.22, 1.0);
    vec3 Tw = normalize(vec3(Nw.z, 0.0, -Nw.x) + vec3(1e-4, 0.0, 1e-4));
    float pomFade = (1.0 - smoothstep(28.0, 95.0, viewDist)) * step(0.5, mask);
    vec2 vt = vec2(dot(viewW, Tw), viewW.y) * pomFade;
    vec2 pomShift = vec2(0.0);
    float pomDepthHit = 0.0;
    if (pomFade > 0.01) {
        float twoF = two ? 1.0 : 0.0;
        int steps = int(mix(12.0, 4.0, clamp(viewDist / 75.0, 0.0, 1.0)));
        const float MaxD = 0.38;
        float prevT = 0.0;
        float prevDiff = 0.0;
        for (int i = 1; i <= 12; i++) {
            if (i > steps) break;
            float t = MaxD * float(i) / float(steps);
            float rayD = dn * t;
            vec2 q = mod(p - vt * t, 3.0);
            float surfD = -pom_height(q, c1, h1, c2, h2, twoF, frame_pad);
            float diff = surfD - rayD;
            if (diff <= 0.0) {
                float frac = prevDiff / max(prevDiff - diff, 1e-4);
                float tHit = mix(prevT, t, clamp(frac, 0.0, 1.0));
                pomShift = -vt * tHit;
                float sl = length(pomShift);
                if (sl > 0.85) pomShift *= 0.85 / sl;
                pomDepthHit = max(-pom_height(mod(p + pomShift, 3.0),
                                             c1, h1, c2, h2, twoF, frame_pad), 0.0);
                break;
            }
            prevT = t;
            prevDiff = diff;
        }
    }
    p = mod(p + pomShift, 3.0);

    // ---------- foto PBR textúra steny (svetové súradnice pozdĺž steny) ----------
    // vzorkuje sa na posunutej svetovej pozícii, aby textúra sedela na špalete
    vec2 wuv = vec2(along + pomShift.x, world_y + pomShift.y) / max(wall_tile, 0.05);
    vec3 photo_d = texture(wall_diffuse, wuv).rgb;
    vec2 photo_n = texture(wall_normal, wuv).xy * 2.0 - 1.0;
    float photo_r = texture(wall_roughness, wuv).r;

    // ---------- základná omietka / panel / plech ----------
    float plaster = vnoise(v_world_pos.xz * 0.55 + vec2(v_world_pos.y * 0.37, 0.0));
    float fine = vnoise(v_world_pos.xz * 2.3 + vec2(0.0, v_world_pos.y * 1.7));
    vec3 proc_wall = wall * (0.93 + 0.09 * plaster + 0.035 * fine);
    // fototextúra je odtienená zónovým odtieňom + vertex farbou (špina, sokel)
    vec3 photo_wall = photo_d * mix(vec3(1.0), wall, 0.75) * 1.32;
    photo_wall *= 0.94 + 0.06 * plaster + 0.03 * fine;
    vec3 albedo = mix(proc_wall, photo_wall, photo_mix);
    float rough = mix(0.88 - 0.04 * plaster, clamp(photo_r, 0.10, 1.0), photo_mix);
    float metal = 0.0;
    float spec = 0.30;
    vec2 nrm_xy = photo_n * 0.70 * photo_mix * mask;
    float ao = 1.0;
    float seam = 0.0;

    // GTA IV špina: zvislé stopy dažďa, tmavší sokel a zašednuté steny
    if (mask > 0.01) {
        float streak = vnoise(vec2(along * 1.9 + wall_seed, world_y * 0.21 + 3.0));
        float streak2 = vnoise(vec2(along * 5.1, world_y * 0.45));
        float height_fade = 1.0 - smoothstep(0.0, 16.0, world_y);
        float grime = (0.10 + 0.16 * height_fade) * smoothstep(0.42, 0.86, streak)
                    + 0.08 * smoothstep(0.55, 0.92, streak2)
                    + 0.14 * (1.0 - smoothstep(0.0, 2.4, world_y));
        // špinavý odtieň: menej sýty, viac do hnedosiva
        vec3 dirty = mix(albedo, vec3(dot(albedo, vec3(0.333))) * vec3(0.92, 0.88, 0.80), 0.55);
        albedo = mix(albedo, dirty * 0.72, clamp(grime, 0.0, 0.55) * mask);
    }

    // panelové škáry medzi modulmi (len na hlavnej fasáde)
    if (zone_kind == 1) {
        float sx = min(fract(ux), 1.0 - fract(ux));
        float sy = min(fract(vy), 1.0 - fract(vy));
        seam = max(1.0 - smoothstep(0.008, 0.024, sx),
                   1.0 - smoothstep(0.008, 0.024, sy));
        albedo *= 1.0 - 0.16 * seam * mask;
        ao *= 1.0 - 0.30 * seam * mask;
    }
    // vlnitý plech priemyselných hál
    if (zone_kind == 2) {
        float wave = sin(fract(ux) * 3.14159265 * 2.0 * 12.0);
        albedo *= 1.0 + 0.045 * wave;
        nrm_xy.x += 0.10 * cos(fract(ux) * 3.14159265 * 2.0 * 12.0);
        rough = 0.78;
    }

    // ---------- okná (masky na posunutej súradnici z POM) ----------
    // Vonkajší otvor v stene je väčší ako rám: medzi stenou a rámom je
    // vidno špaletu (boky vnoreného okna), ktorá pri bočnom pohľade ukáže
    // skutočnú hĺbku otvoru. Rám je samostatný pášik okolo skla.
    vec2 reveal_pad = vec2(0.15, 0.13);
    float d1_out = sd_rect(p, c1, h1 + frame_pad + reveal_pad);
    float d2_out = two ? sd_rect(p, c2, h2 + frame_pad + reveal_pad) : 1000.0;
    float d_out = min(d1_out, d2_out);
    bool first = d1_out <= d2_out;
    vec2 wc = first ? c1 : c2;
    vec2 wh = first ? h1 : h2;
    float wid = first ? 0.0 : 1.0;

    float d_frame = sd_rect(p, wc, wh + frame_pad);
    float d_glass = sd_rect(p, wc, wh);
    float in_outer = 1.0 - smoothstep(-0.014, 0.014, d_out);
    float in_frame = 1.0 - smoothstep(-0.014, 0.014, d_frame);
    float in_glass = 1.0 - smoothstep(-0.012, 0.012, d_glass);
    float reveal_mask = clamp(in_outer - in_frame, 0.0, 1.0);
    float frame_mask = clamp(in_frame - in_glass, 0.0, 1.0);

    // parapetná doska + tieň pod ňou
    float d_sill = sd_rect(p, wc + vec2(0.0, -wh.y - 0.140),
                           vec2(wh.x + frame_pad.x + reveal_pad.x - 0.01, 0.060));
    float sill_mask = 1.0 - smoothstep(-0.014, 0.014, d_sill);
    float d_sill_shadow = sd_rect(p, wc + vec2(0.0, -wh.y - 0.220),
                                  vec2(wh.x + frame_pad.x + reveal_pad.x - 0.03, 0.034));
    float sill_shadow = 1.0 - smoothstep(-0.020, 0.020, d_sill_shadow);

    // priečne stĺpiky rámu (rôzne podľa zóny)
    vec2 q = (p - wc) / max(wh, vec2(0.001));
    float mullion = 0.0;
    if (zone_kind == 0 || zone_kind == 1 || zone_kind == 5) {
        float bx = abs(q.x) < (0.034 / max(wh.x, 0.001)) ? 1.0 : 0.0;
        float by = abs(q.y) < (0.030 / max(wh.y, 0.001)) ? 1.0 : 0.0;
        mullion = max(bx, by);
    } else if (zone_kind == 2) {
        float seg = abs(fract((p.x - wc.x) / 0.56 + 0.5) - 0.5);
        mullion = 1.0 - smoothstep(0.055, 0.085, seg);
    }

    // hash konkrétneho okna (svetová pozícia + podlažie zo svetovej výšky + variant)
    float var_h = hash13(vec3(col_id + wid * 13.0,
                             floor_f * 7.0 + module_world_y * 0.031 + wid * 3.0,
                             wall_seed + float(light_variant) * 0.37));
    float var2 = hash13(vec3(col_id * 3.0 + wid + 5.0,
                             floor_f + module_world_y * 0.047 + 11.0,
                             wall_seed * 1.7 + 2.0));

    // záclony / žalúzie (rôzne varianty okien)
    float curtain = 0.0;
    if (var2 < 0.34) {
        curtain = smoothstep(0.18, 0.42, q.y) * (0.55 + 0.30 * var_h);      // žalúzie hore
    } else if (var2 < 0.64) {
        float side = var2 < 0.49 ? -1.0 : 1.0;
        curtain = smoothstep(0.10, 0.45, q.x * side) * 0.55;                // záves zboku
    }

    // jemná hĺbka interiéru: tmavší strop, rohy a vnorený rám otvoru
    float dark = 1.0;
    dark *= 1.0 - 0.34 * smoothstep(0.35, 1.0, q.y);
    dark *= 1.0 - 0.24 * smoothstep(0.55, 1.0, abs(q.x));
    dark *= 0.82 + 0.18 * var_h;
    float reveal = in_glass * (1.0 - smoothstep(0.015, 0.085, -d_glass));
    dark *= 1.0 - 0.40 * reveal * (0.45 + 0.55 * smoothstep(-0.4, 0.8, q.y));

    // sklo: tmavý studený odtieň; odraz oblohy rieši nízka roughness + metallic
    float grad = 0.5 + 0.5 * q.y;
    vec3 glass_col = mix(vec3(0.030, 0.050, 0.072), vec3(0.095, 0.145, 0.200), grad) * dark;
    glass_col = mix(glass_col, vec3(0.30, 0.28, 0.24) * (0.65 + 0.35 * var_h), curtain * 0.75);
    // jemný gradient odrazu oblohy (na skle je aj tak hlavný PBR odraz)
    glass_col += vec3(0.05, 0.075, 0.105) * smoothstep(0.25, 1.0, q.y) * (1.0 - curtain * 0.6);

    // špaleta (boky vnoreného otvoru), rám a parapet
    vec3 reveal_col = mix(wall * 0.96, vec3(0.54, 0.52, 0.48), 0.22);
    reveal_col *= mix(1.04, 0.50, smoothstep(0.0, 0.13, -d_out));
    bool light_frame = zone_kind == 0 || zone_kind == 1 || zone_kind == 5;
    vec3 frame_col = light_frame
        ? mix(wall * 0.55, vec3(0.60, 0.58, 0.53), 0.60)
        : mix(wall * 0.42, vec3(0.26, 0.24, 0.21), 0.45);
    vec3 sill_col = mix(wall * 1.14, vec3(0.44, 0.43, 0.40), 0.30);

    float vis = mask;
    albedo *= 1.0 - 0.22 * sill_shadow * vis;

    // reliéf: rám mierne vystúpi, sklo sa vnorí (normála sa ohne do otvoru)
    if (vis > 0.01) {
        // špaleta: normála mieri dovnútra otvoru (smerom k oknu)
        vec2 go = rect_grad(p, wc, wh + frame_pad + reveal_pad);
        nrm_xy -= go * reveal_mask * vis * 0.85;
        vec2 gf = rect_grad(p, wc, wh + frame_pad);
        nrm_xy += gf * frame_mask * vis * 0.38;
        vec2 gg = rect_grad(p, wc, wh);
        float bev = in_glass * (1.0 - smoothstep(0.010, 0.070, -d_glass));
        nrm_xy -= gg * bev * vis * 0.55;
        nrm_xy += vec2(0.0, 1.0) * sill_mask * vis * 0.30;
    }

    float frame_total = clamp(frame_mask + in_glass * mullion, 0.0, 1.0) * vis;
    float glass_total = in_glass * (1.0 - mullion) * vis;

    // ---------- ambient occlusion (vnútorné okno, parapet, rám) ----------
    // Godot AO výstup násobí iba okolité (ambient/indirect) svetlo, takže
    // zákutia ostanú tmavé aj bez drahého ray-trace; SSAO dopĺňa okolie.
    ao *= 1.0 - 0.45 * sill_shadow * vis;
    ao *= 1.0 - 0.38 * reveal * vis * glass_total;
    ao *= 1.0 - 0.25 * glass_total * smoothstep(0.25, 0.95, q.y);
    ao *= 1.0 - 0.22 * frame_mask * vis;
    ao *= 1.0 - 0.42 * reveal_mask * vis * smoothstep(0.0, 0.13, -d_out);
    // POM hĺbka: čím hlbšie lúč do otvoru prenikol, tým tmavšie zákutie
    ao *= 1.0 - 0.34 * smoothstep(0.05, 0.34, pomDepthHit) * vis;

    albedo = mix(albedo, reveal_col, reveal_mask * vis);
    albedo = mix(albedo, frame_col, frame_total);
    albedo = mix(albedo, sill_col, sill_mask * vis);
    albedo = mix(albedo, glass_col, glass_total);

    rough = mix(rough, 0.86, reveal_mask * vis);
    rough = mix(rough, 0.58, frame_total);
    rough = mix(rough, 0.72, sill_mask * vis);
    rough = mix(rough, 0.07 + 0.05 * var_h, glass_total);
    metal = mix(metal, 0.55, glass_total);
    spec = mix(spec, 0.78, glass_total);

    // ---------- nočná emisia okien ----------
    // variant 0 = teplé, 1 = chladnejšie TV/PC, 2 = stlmené teplé
    float v_energy = light_variant == 0 ? 1.0 : (light_variant == 1 ? 0.92 : 0.82);
    float lit_ratio = light_variant == 0 ? 0.48 : (light_variant == 1 ? 0.42 : 0.30);
    if (zone_kind == 2) lit_ratio = 0.62;
    float lit = var_h < lit_ratio ? 1.0 : 0.0;
    vec3 warm = vec3(1.0, 0.78, 0.46);
    vec3 warm_white = vec3(1.0, 0.90, 0.72);
    vec3 cool = vec3(0.62, 0.78, 1.0);
    vec3 emit_col;
    if (light_variant == 1) {
        emit_col = mix(cool, warm_white, step(0.55, var2));
    } else {
        emit_col = mix(warm, warm_white, step(0.62, var2));
    }
    float room = 0.74 + 0.26 * (1.0 - abs(q.y - 0.30) * 0.75);
    room *= 1.0 - 0.42 * reveal;
    room *= 1.0 - 0.35 * curtain;
    float emit = lit * glass_total * night * v_energy * room * 1.55;

    ALBEDO = albedo;
    AO = clamp(ao, 0.15, 1.0);
    ROUGHNESS = clamp(rough, 0.03, 1.0);
    METALLIC = clamp(metal, 0.0, 1.0);
    SPECULAR = clamp(spec, 0.0, 1.0);
    EMISSION = emit_col * emit;
    vec3 nt = normalize(vec3(nrm_xy.x, nrm_xy.y, 1.0));
    NORMAL_MAP = nt * 0.5 + 0.5;
    NORMAL_MAP_DEPTH = 1.0;
}
