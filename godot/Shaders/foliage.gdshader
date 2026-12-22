shader_type spatial;
render_mode cull_disabled, diffuse_burley, specular_schlick_ggx;

// Listová karta stromov (MultiMesh): alfa-scissor textúra, per-instancia farba
// (COLOR = vertex farba × farba inštancie), falošná priesvitnosť zozadu a
// vietor vo vertex shadere. Vietor je len posun vrcholov — 0 draw callov,
// 0 CPU navyše (žiadna aktualizácia transformov inštancií za behu).

uniform sampler2D leaf_tex : source_color, filter_linear_mipmap, repeat_enable;
uniform vec3 backlight_color : source_color = vec3(0.10, 0.19, 0.05);
uniform float wind_strength = 1.0;
uniform float alpha_scissor = 0.5;

void vertex() {
    // fáza vetra z polohy stromu (MODEL_MATRIX obsahuje transform inštancie)
    vec3 origin = MODEL_MATRIX[3].xyz;
    float phase = origin.x * 0.37 + origin.z * 0.53;
    // vyššie časti koruny sa hýbu viac (kmeň zostáva na mieste)
    float h = max(VERTEX.y, 0.0);
    float sway = h * h * 0.0020 * wind_strength;
    VERTEX.x += sin(TIME * 1.15 + phase) * sway;
    VERTEX.z += cos(TIME * 0.95 + phase * 1.31) * sway * 0.75;
    // jemné chvenie samotných listových kariet
    float flutter = sin(TIME * 3.7 + VERTEX.x * 3.1 + VERTEX.z * 2.7 + phase) * 0.010 * wind_strength;
    VERTEX.y += flutter * clamp(h * 0.4, 0.0, 1.0);
}

void fragment() {
    vec4 tex = texture(leaf_tex, UV);
    if (tex.a < alpha_scissor) {
        discard;
    }
    ALBEDO = tex.rgb * COLOR.rgb;
    ROUGHNESS = 0.88;
    SPECULAR = 0.22;
    BACKLIGHT = backlight_color * tex.rgb;
}
