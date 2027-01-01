shader_type spatial;
render_mode cull_back, diffuse_burley, specular_schlick_ggx;

// Nízko-poly koruny listnatých stromov (MultiMesh): per-vertex odtiene zelenej
// a AO × per-instancia COLOR, facetované normály z meshu, jemný vietor,
// falošné presvitanie a sneh na vrchných facetách.

uniform vec3 backlight_color : source_color = vec3(0.08, 0.14, 0.04);
uniform float wind_strength = 0.85;
uniform float snow_amount = 0.0;

varying vec3 v_world_n;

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
}

void fragment() {
    // COLOR = per-vertex farba (odtieň + AO) × per-instancia farba z MultiMeshu
    vec3 col = COLOR.rgb;
    // UV.y nesie normalizovanú výšku vrcholu v rámci koruny (0 dole, 1 hore)
    float crown_h = clamp(UV.y, 0.0, 1.0);
    // druhá jemná vrstva AO podľa výšky v samotnej korune (spodok tmavší)
    col *= mix(0.90, 1.04, crown_h);
    // sneh na vrchných facetách v zime
    float top = smoothstep(0.05, 0.68, v_world_n.y + 0.28 * crown_h);
    float snow_mask = clamp(snow_amount * top * 0.92, 0.0, 1.0);
    col = mix(col, vec3(0.88, 0.92, 0.98), snow_mask);

    ALBEDO = col;
    ROUGHNESS = mix(0.88, 0.74, snow_mask);
    SPECULAR = 0.24;
    BACKLIGHT = backlight_color * (0.35 + 0.65 * crown_h) * (1.0 - snow_mask * 0.85);
}
