shader_type spatial;
render_mode cull_disabled, diffuse_burley, specular_schlick_ggx;

uniform sampler2D grass_tex : source_color, filter_linear_mipmap, repeat_enable;
uniform sampler2D dirt_tex : source_color, filter_linear_mipmap, repeat_enable;
uniform sampler2D normal_tex : hint_normal, filter_linear_mipmap, repeat_enable;
uniform sampler2D grass_rough_tex : filter_linear_mipmap, repeat_enable;
uniform float uv_scale = 0.055;
uniform float normal_strength = 0.62;
uniform float snow_amount = 0.0;
uniform float wetness = 0.0;

varying vec3 world_pos;
varying vec3 world_normal;

// otočená matica pre potlačenie dlaždicového opakovania na veľkých plochách
vec2 rotate_uv(vec2 uv, float c, float s) {
    return vec2(c * uv.x - s * uv.y, s * uv.x + c * uv.y);
}

void vertex() {
    world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
    world_normal = normalize((MODEL_MATRIX * vec4(NORMAL, 0.0)).xyz);
}

void fragment() {
    vec3 n = normalize(world_normal);
    float slope = 1.0 - n.y;
    vec2 uv = world_pos.xz * uv_scale;
    vec2 uv_rot = rotate_uv(uv * 0.73, 0.7986, 0.6018) + vec2(17.3, 9.1);

    // makro maska pre rozbitie vzoru (dve vrstvy)
    float macro_a = texture(grass_tex, world_pos.xz * 0.0042).g;
    float macro_b = texture(grass_tex, rotate_uv(world_pos.xz * 0.0019, 0.866, -0.5)).r;
    float blend_anti = smoothstep(0.28, 0.72, macro_a * 0.65 + macro_b * 0.35);

    vec3 grass = mix(texture(grass_tex, uv).rgb, texture(grass_tex, uv_rot).rgb, blend_anti);
    vec3 dirt = mix(texture(dirt_tex, uv * 1.5).rgb, texture(dirt_tex, uv_rot * 1.15).rgb, 0.45);

    // výškové pásy: niva pri Váhu je piesočnato-štrková, lúky svieže, kopce tmavšie
    float bank = 1.0 - smoothstep(-0.8, 2.2, world_pos.y);
    float low = 1.0 - smoothstep(-2.0, 6.0, world_pos.y);
    float high = smoothstep(38.0, 155.0, world_pos.y);
    vec3 tint = mix(vec3(1.0), vec3(0.82, 0.76, 0.58), low * 0.75);
    // GTA IV: menej sýta, prachomšia zeleň na kopcoch
    tint *= mix(vec3(1.0), vec3(0.78, 0.80, 0.70), high);

    // strmé svahy (hradný vrch, brehy) = hlina / skala; tesne pri vode = piesok/štrk
    float rock = smoothstep(0.18, 0.50, slope);
    float sand = bank * smoothstep(0.02, 0.14, slope + 0.05);
    vec3 col = mix(grass * tint, dirt * vec3(0.95, 0.90, 0.80), max(rock, sand * 0.65));

    // jemný mikro detail
    col *= 0.90 + 0.20 * texture(grass_tex, uv * 3.8).g;

    // Foto trávy má priemernú sRGB hodnotu ~0,32; po prevode do lineárneho
    // priestoru je z nej 0,08 a svet ide do čierna. Gamma 0,55 ju vráti na
    // reálnu albedu lúky (~0,25 lineárne) bez toho, aby vyhorela zem.
    col = pow(max(col, vec3(0.0)), vec3(0.47));
    // prirodzené teplé/chladné škvrny po poliach a lúkach (miernejšie, bez neónu)
    col *= mix(vec3(0.97, 1.01, 0.94), vec3(1.04, 1.00, 0.91), macro_b);
    col *= mix(vec3(1.0, 1.03, 0.95), vec3(1.03, 1.02, 0.96), macro_b);
    col *= 0.92 + 0.16 * macro_a;

    // jemné AO v dolinách a strmých puklinách
    col *= mix(1.0, 0.86, smoothstep(0.28, 0.65, slope));

    // snehová pokrývka: hornejšie plochy (a viac v kopcoch)
    float snow_mask = clamp(snow_amount * smoothstep(0.32, 0.76, n.y) * (0.55 + 0.45 * smoothstep(-2.0, 60.0, world_pos.y)), 0.0, 1.0);
    col = mix(col, vec3(0.92, 0.95, 0.99), snow_mask);

    // mokrá pôda počas dažďa
    col *= mix(1.0, 0.68, wetness * (1.0 - snow_mask));

    float grass_r = texture(grass_rough_tex, uv * 1.4).r;
    float base_rough = mix(clamp(0.78 + grass_r * 0.20, 0.75, 0.98), 0.82, rock);
    float rough = mix(base_rough, 0.30, wetness * (1.0 - snow_mask));
    rough = mix(rough, 0.72, snow_mask);

    vec3 n1 = texture(normal_tex, uv * 2.0).rgb;
    vec3 n2 = texture(normal_tex, uv_rot * 1.7).rgb;

    ALBEDO = col;
    ROUGHNESS = rough;
    SPECULAR = mix(0.18, 0.52, wetness * (1.0 - snow_mask));
    NORMAL_MAP = mix(n1, n2, blend_anti);
    NORMAL_MAP_DEPTH = normal_strength * (1.0 - 0.35 * rock) * (1.0 - 0.5 * snow_mask);
}
