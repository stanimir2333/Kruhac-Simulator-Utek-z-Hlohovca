shader_type spatial;
render_mode cull_back, diffuse_burley, specular_schlick_ggx;

// Nízko-poly koruny listnatých stromov (MultiMesh): per-vertex odtiene zelenej
// a AO × per-instancia COLOR, facetované normály z meshu, jemný vietor,
// falošné presvitanie, procedurálna listová štruktúra (rozbitie plochých
// facetov jemným šumom) a sneh na vrchných facetách.

uniform vec3 backlight_color : source_color = vec3(0.09, 0.16, 0.045);
uniform float wind_strength = 0.85;
uniform float snow_amount = 0.0;

varying vec3 v_world_n;
varying vec3 v_world_pos;

float hash13(vec3 p3) {
    p3 = fract(p3 * 0.1031);
    p3 += dot(p3, p3.zyx + 31.32);
    return fract((p3.x + p3.y) * p3.z);
}

float vnoise3(vec3 p) {
    vec3 i = floor(p);
    vec3 f = fract(p);
    f = f * f * (3.0 - 2.0 * f);
    float n000 = hash13(i);
    float n100 = hash13(i + vec3(1.0, 0.0, 0.0));
    float n010 = hash13(i + vec3(0.0, 1.0, 0.0));
    float n110 = hash13(i + vec3(1.0, 1.0, 0.0));
    float n001 = hash13(i + vec3(0.0, 0.0, 1.0));
    float n101 = hash13(i + vec3(1.0, 0.0, 1.0));
    float n011 = hash13(i + vec3(0.0, 1.0, 1.0));
    float n111 = hash13(i + vec3(1.0, 1.0, 1.0));
    return mix(mix(mix(n000, n100, f.x), mix(n010, n110, f.x), f.y),
               mix(mix(n001, n101, f.x), mix(n011, n111, f.x), f.y), f.z);
}

void vertex() {
    vec3 origin = MODEL_MATRIX[3].xyz;
    float phase = origin.x * 0.37 + origin.z * 0.53;
    // jemný náraz vetra prechádza lesom (koruna je ťažšia ako listové karty)
    float gust = 0.65 + 0.55 * sin(TIME * 0.45 + origin.x * 0.04 + origin.z * 0.03);
    float h = max(VERTEX.y, 0.0);
    float sway = h * h * 0.0018 * wind_strength * gust;
    VERTEX.x += sin(TIME * 1.15 + phase) * sway;
    VERTEX.z += cos(TIME * 0.95 + phase * 1.31) * sway * 0.75;
    v_world_n = normalize((MODEL_MATRIX * vec4(NORMAL, 0.0)).xyz);
    v_world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
}

void fragment() {
    // COLOR = per-vertex farba (odtieň + AO) × per-instancia farba z MultiMeshu
    vec3 col = COLOR.rgb;
    // UV.y nesie normalizovanú výšku vrcholu v rámci koruny (0 dole, 1 hore)
    float crown_h = clamp(UV.y, 0.0, 1.0);

    // procedurálna listová štruktúra: dve frekvencie šumu lámu ploché facety
    float n1 = vnoise3(v_world_pos * 1.9);
    float n2 = vnoise3(v_world_pos * 5.3 + vec3(13.1, 4.7, 8.3));
    float leaf = n1 * 0.62 + n2 * 0.38;
    col *= 0.80 + 0.36 * leaf;
    // zelenšie a žltšie špičky (mladé listy hore), tmavšia vnútorná koruna
    col *= mix(vec3(0.92, 0.97, 0.90), vec3(1.06, 1.05, 0.93), leaf * crown_h);
    // druhá jemná vrstva AO podľa výšky v samotnej korune (spodok tmavší)
    col *= mix(0.84, 1.06, crown_h);

    // sneh na vrchných facetách v zime
    float top = smoothstep(0.05, 0.68, v_world_n.y + 0.28 * crown_h);
    float snow_mask = clamp(snow_amount * top * 0.92, 0.0, 1.0);
    col = mix(col, vec3(0.88, 0.92, 0.98), snow_mask);

    ALBEDO = col;
    ROUGHNESS = mix(0.88, 0.74, snow_mask);
    SPECULAR = 0.24;
    BACKLIGHT = backlight_color * (0.35 + 0.65 * crown_h) * (1.0 - snow_mask * 0.85);
}
