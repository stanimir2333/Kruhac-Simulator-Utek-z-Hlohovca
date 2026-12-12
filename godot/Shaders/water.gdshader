shader_type spatial;
render_mode blend_mix, depth_draw_never, cull_disabled, diffuse_burley, specular_schlick_ggx;

uniform sampler2D ripple_tex : hint_normal, filter_linear_mipmap, repeat_enable;
uniform sampler2D depth_tex : hint_depth_texture, filter_nearest;
uniform vec4 deep_color : source_color = vec4(0.035, 0.11, 0.14, 1.0);
uniform vec4 shallow_color : source_color = vec4(0.13, 0.30, 0.28, 1.0);
uniform float flow = 0.55;
uniform float ripple_strength = 0.30;

varying vec3 world_pos;
varying mat3 view_basis;

void vertex() {
    world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
    view_basis = mat3(VIEW_MATRIX);
}

void fragment() {
    // dve vrstvy animovaných vlniek
    vec2 uv1 = world_pos.xz * 0.020 + TIME * flow * vec2(0.012, 0.007);
    vec2 uv2 = world_pos.xz * 0.034 - TIME * flow * vec2(0.005, 0.013);
    vec3 n1 = texture(ripple_tex, uv1).rgb * 2.0 - 1.0;
    vec3 n2 = texture(ripple_tex, uv2).rgb * 2.0 - 1.0;
    vec2 ripple = (n1.xy + n2.xy) * 0.5;
    vec3 wn = normalize(vec3(ripple.x * ripple_strength, 1.0, ripple.y * ripple_strength));
    NORMAL = normalize(view_basis * wn);

    float fres = pow(1.0 - clamp(dot(NORMAL, VIEW), 0.0, 1.0), 3.0);

    // hĺbka: fade podľa vzdialenosti dna za hladinou
    float depth = texture(depth_tex, SCREEN_UV).r;
    vec4 ndc = vec4(SCREEN_UV * 2.0 - 1.0, depth, 1.0);
    vec4 vp = INV_PROJECTION_MATRIX * ndc;
    vp.xyz /= vp.w;
    float thickness = clamp((-vp.z) - (-VERTEX.z), 0.0, 8.0);
    float fade = smoothstep(0.0, 4.5, thickness);

    vec3 col = mix(shallow_color.rgb, deep_color.rgb, fade);
    ALBEDO = col;
    ROUGHNESS = mix(0.045, 0.20, fade);
    METALLIC = 0.0;
    SPECULAR = 0.65;
    ALPHA = clamp(mix(0.52, 0.94, fade) + fres * 0.28, 0.0, 0.97);
    EMISSION = col * fres * 0.20;
}
