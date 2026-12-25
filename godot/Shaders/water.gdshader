shader_type spatial;
render_mode blend_mix, depth_draw_never, cull_disabled, diffuse_burley, specular_schlick_ggx;

uniform sampler2D ripple_tex : hint_normal, filter_linear_mipmap, repeat_enable;
uniform sampler2D depth_tex : hint_depth_texture, filter_nearest;
uniform vec4 deep_color : source_color = vec4(0.018, 0.068, 0.095, 1.0);
uniform vec4 shallow_color : source_color = vec4(0.075, 0.195, 0.185, 1.0);
uniform vec3 sky_tint : source_color = vec3(0.24, 0.36, 0.50);
uniform vec3 sun_dir = vec3(0.45, 0.72, 0.52);
uniform vec3 sun_color : source_color = vec3(1.0, 0.94, 0.82);
uniform float sun_energy = 1.0;
uniform float flow = 0.55;
uniform float ripple_strength = 0.34;
uniform float rain = 0.0;

varying vec3 world_pos;
varying mat3 view_basis;

void vertex() {
    world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
    float w = sin(world_pos.x * 0.12 + TIME * 1.15) * cos(world_pos.z * 0.10 + TIME * 0.88);
    VERTEX.y += w * 0.05;
    view_basis = mat3(VIEW_MATRIX);
}

void fragment() {
    vec2 uv1 = world_pos.xz * 0.024 + TIME * flow * vec2(0.013, 0.007);
    vec2 uv2 = world_pos.xz * 0.042 - TIME * flow * vec2(0.006, 0.015);
    vec2 uv3 = world_pos.xz * 0.105 + TIME * flow * vec2(-0.019, 0.011);
    vec3 n1 = texture(ripple_tex, uv1).rgb * 2.0 - 1.0;
    vec3 n2 = texture(ripple_tex, uv2).rgb * 2.0 - 1.0;
    vec3 n3 = texture(ripple_tex, uv3).rgb * 2.0 - 1.0;
    vec2 ripple = (n1.xy + n2.xy) * 0.42 + n3.xy * 0.16;

    // krúžky dažďa: v každej bunke jeden náhodný zdroj, ktorý sa roztvára a tlmí
    if (rain > 0.001) {
        vec2 ruv = world_pos.xz * 0.32;
        vec2 cell = floor(ruv);
        vec2 lf = fract(ruv) - 0.5;
        float rnd = fract(sin(dot(cell, vec2(127.1, 311.7))) * 43758.5453);
        float phase = fract(TIME * 1.35 + rnd);
        vec2 ctr = (vec2(fract(rnd * 13.7), fract(rnd * 7.3)) - 0.5) * 0.55;
        vec2 dv = lf - ctr;
        float rad = length(dv);
        float ring = sin((rad - phase * 0.42) * 46.0) * (1.0 - phase)
                     * smoothstep(0.5, 0.0, rad) * smoothstep(0.05, 0.18, phase);
        ripple += (dv / max(rad, 0.001)) * ring * 0.16 * rain;
    }

    vec3 wn = normalize(vec3(ripple.x * ripple_strength, 1.0, ripple.y * ripple_strength));
    NORMAL = normalize(view_basis * wn);

    float ndv = clamp(dot(NORMAL, VIEW), 0.0, 1.0);
    // obmedzený Fresnel, aby rieka v diaľke nezbiela
    float fres = clamp(pow(1.0 - ndv, 3.0), 0.0, 0.72);

    float depth = texture(depth_tex, SCREEN_UV).r;
    vec4 ndc = vec4(SCREEN_UV * 2.0 - 1.0, depth, 1.0);
    vec4 vp = INV_PROJECTION_MATRIX * ndc;
    vp.xyz /= vp.w;
    float thickness = clamp((-vp.z) - (-VERTEX.z), 0.0, 8.0);
    float fade = smoothstep(0.0, 3.8, thickness);

    // jemná pena pri brehu
    float foam_noise = clamp(0.5 + 0.5 * (n1.x + n2.y + n3.x * 0.7), 0.0, 1.0);
    float shore = (1.0 - smoothstep(0.05, 0.85, thickness)) * smoothstep(0.38, 0.78, foam_noise);
    float edge_line = (1.0 - smoothstep(0.0, 0.16, thickness)) * 0.35;
    float foam = clamp(shore * 0.45 + edge_line, 0.0, 0.65);

    vec3 water_col = mix(shallow_color.rgb, deep_color.rgb, fade);
    // tlmenejšia farba odrazu oblohy, aby Váh ostal sýto modrozelený
    vec3 refl = sky_tint * 0.16 * max(0.20, min(sun_energy, 1.1));
    vec3 col = mix(water_col, refl, fres * 0.50);
    // jemné zvlnenie svetlosti na hladine (vidno prúd rieky)
    col *= 0.88 + 0.26 * (0.5 + 0.5 * (n1.x + n2.y));

    vec3 foam_col = mix(vec3(0.45, 0.52, 0.55), sun_color * 0.55, 0.25) * max(0.2, min(sun_energy, 1.1));
    col = mix(col, foam_col, foam);

    vec3 v_sun = normalize(view_basis * normalize(sun_dir));
    vec3 half_v = normalize(v_sun + VIEW);
    float spec = pow(max(dot(NORMAL, half_v), 0.0), 140.0) * min(sun_energy, 1.2);

    ALBEDO = col;
    ROUGHNESS = mix(mix(0.08, 0.24, fade), 0.78, foam) + rain * 0.05;
    METALLIC = 0.0;
    SPECULAR = 0.65;
    ALPHA = clamp(mix(0.68, 0.96, fade) + fres * 0.18 + foam * 0.28, 0.0, 0.98);
    EMISSION = refl * fres * 0.08 + sun_color * spec * 0.55;
}
