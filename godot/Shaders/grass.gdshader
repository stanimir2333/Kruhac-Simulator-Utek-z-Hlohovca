shader_type spatial;
render_mode cull_disabled, diffuse_burley, specular_schlick_ggx;

// Trávnaté trsy (alpha-scissor textúrované vejáre tenkých stebiel) a kvety:
// - husté organické trsy bez ostrých „zubov“
// - vietor s nárazmi
// - plynulé zníženie výšky na okraji prstenca (bez popovania)
// - zladené s albedom terénu (tmavé korene → teplé špičky)

uniform sampler2D grass_tex : source_color, filter_linear_mipmap, repeat_disable;
uniform bool use_texture = true;
uniform float alpha_scissor = 0.30;
uniform vec3 focus_pos = vec3(0.0);
uniform float fade_start = 42.0;
uniform float fade_end = 70.0;
uniform float wind_strength = 1.0;
uniform float snow_amount = 0.0;
uniform float wetness = 0.0;
uniform float blade_height = 0.44;
uniform vec3 backlight_color : source_color = vec3(0.045, 0.075, 0.018);

varying float v_height;
varying float v_fade;
varying vec3 v_world_pos;

void vertex() {
    vec3 origin = MODEL_MATRIX[3].xyz;
    float dist = length(origin.xz - focus_pos.xz);
    v_fade = 1.0 - smoothstep(fade_start, fade_end, dist);

    float h = clamp(VERTEX.y / max(blade_height, 0.01), 0.0, 1.0);
    v_height = h;

    // plynulé zmiznutie v teréne pri okraji prstenca
    VERTEX.y *= v_fade;

    // vietor: pomalá vlna nárazov + jemné chvenie špičiek
    float bend = h * h * v_fade * wind_strength;
    float gust = sin(TIME * 0.65 + origin.x * 0.055 + origin.z * 0.045) * 0.5 + 0.5;
    float phase = origin.x * 0.43 + origin.z * 0.59;
    VERTEX.x += (sin(TIME * 1.9 + phase) * 0.075 + gust * 0.095) * bend;
    VERTEX.z += (cos(TIME * 1.55 + phase * 1.21) * 0.055 + gust * 0.050) * bend;

    // jemná zaoblená normála smerom nahor (žiadne tmavé/svetlé šachovnicové pruhy)
    NORMAL = normalize(vec3(0.0, 1.0, 0.0));

    v_world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
}

void fragment() {
    if (v_fade <= 0.01) {
        discard;
    }

    vec3 tex_rgb = vec3(1.0);
    if (use_texture) {
        vec4 t = texture(grass_tex, UV);
        if (t.a < alpha_scissor) {
            discard;
        }
        tex_rgb = t.rgb;
    }

    // vertikálne AO zladené s lúkou terénu (jemnejší prechod, bez čiernych korienkov)
    float ao = mix(0.74, 1.0, v_height);
    vec3 col = COLOR.rgb * tex_rgb * ao * 1.20;

    // makro škvrny po poliach (rovnaký rytmus ako terrain.gdshader)
    float patch_v = sin(v_world_pos.x * 0.025) * cos(v_world_pos.z * 0.022);
    col *= mix(vec3(0.94, 0.98, 0.92), vec3(1.03, 1.00, 0.91), patch_v * 0.5 + 0.5);

    // sneh na vrcholkoch stebiel
    float snow_mask = clamp(snow_amount * smoothstep(0.18, 0.88, v_height), 0.0, 1.0);
    col = mix(col, vec3(0.84, 0.88, 0.94), snow_mask);

    // mokrosť v daždi
    col *= mix(1.0, 0.72, wetness);

    ALBEDO = col;
    ROUGHNESS = mix(mix(0.88, 0.36, wetness), 0.76, snow_mask);
    SPECULAR = mix(0.16, 0.42, wetness);
    BACKLIGHT = backlight_color * mix(1.0, 0.25, snow_mask) * (0.35 + 0.65 * v_height);
}
