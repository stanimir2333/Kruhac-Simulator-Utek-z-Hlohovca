shader_type spatial;
render_mode cull_disabled, diffuse_burley, specular_schlick_ggx;

// Listová karta stromov a kríkov (MultiMesh): alfa-scissor textúra, per-instancia
// farba (COLOR = vertex farba × farba inštancie), falošná priesvitnosť zozadu,
// snehový poprašok a vietor s nárazmi vo vertex shadere.

uniform sampler2D leaf_tex : source_color, filter_linear_mipmap, repeat_enable;
uniform vec3 backlight_color : source_color = vec3(0.12, 0.22, 0.06);
uniform float wind_strength = 1.0;
uniform float alpha_scissor = 0.28;
uniform float snow_amount = 0.0;

varying float v_height;
varying vec3 v_world_n;

void vertex() {
    vec3 origin = MODEL_MATRIX[3].xyz;
    float phase = origin.x * 0.37 + origin.z * 0.53;
    float h = max(VERTEX.y, 0.0);
    v_height = clamp(h / 4.5, 0.0, 1.0);
    // náraz vetra (pomalá vlna prechádza celým lesom)
    float gust = 0.65 + 0.55 * sin(TIME * 0.45 + origin.x * 0.04 + origin.z * 0.03);
    float sway = h * h * 0.0022 * wind_strength * gust;
    VERTEX.x += sin(TIME * 1.15 + phase) * sway;
    VERTEX.z += cos(TIME * 0.95 + phase * 1.31) * sway * 0.75;
    // jemné chvenie samotných listových kariet
    float flutter = sin(TIME * 3.7 + VERTEX.x * 3.1 + VERTEX.z * 2.7 + phase) * 0.011 * wind_strength * gust;
    VERTEX.y += flutter * clamp(h * 0.4, 0.0, 1.0);
    v_world_n = normalize((MODEL_MATRIX * vec4(NORMAL, 0.0)).xyz);
}

void fragment() {
    vec4 tex = texture(leaf_tex, UV);
    if (tex.a < alpha_scissor) {
        discard;
    }
    // jemné korunkové AO: spodok koruny je hlbší/tmavší, vrch svetlejší
    float crown_ao = mix(0.76, 1.12, v_height);
    vec3 col = tex.rgb * COLOR.rgb * crown_ao;

    // sneh na vrchných vetvách v zime
    float top = smoothstep(0.05, 0.68, v_world_n.y + 0.28 * v_height);
    float snow_mask = clamp(snow_amount * top * 0.92, 0.0, 1.0);
    col = mix(col, vec3(0.88, 0.92, 0.98), snow_mask);

    ALBEDO = col;
    ROUGHNESS = mix(0.86, 0.72, snow_mask);
    SPECULAR = 0.24;
    BACKLIGHT = backlight_color * tex.rgb * (1.0 - snow_mask * 0.85);
}
