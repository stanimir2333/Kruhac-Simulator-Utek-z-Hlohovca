shader_type spatial;
render_mode cull_disabled, diffuse_burley, specular_schlick_ggx;

uniform sampler2D grass_tex : source_color, filter_linear_mipmap, repeat_enable;
uniform sampler2D dirt_tex : source_color, filter_linear_mipmap, repeat_enable;
uniform sampler2D normal_tex : hint_normal, filter_linear_mipmap, repeat_enable;
uniform float uv_scale = 0.055;
uniform float normal_strength = 0.55;
uniform float snow_amount = 0.0;

varying vec3 world_pos;
varying vec3 world_normal;

void vertex() {
    world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
    world_normal = normalize((MODEL_MATRIX * vec4(NORMAL, 0.0)).xyz);
}

void fragment() {
    vec3 n = normalize(world_normal);
    float slope = 1.0 - n.y;
    vec2 uv = world_pos.xz * uv_scale;

    vec3 grass = texture(grass_tex, uv).rgb;
    vec3 dirt = texture(dirt_tex, uv * 1.6).rgb;

    // výškové pásy: niva pri Váhu je piesočnatá, kopce tmavšie
    float low = 1.0 - smoothstep(-2.0, 3.0, world_pos.y);
    float high = smoothstep(40.0, 150.0, world_pos.y);
    vec3 tint = mix(vec3(1.0), vec3(0.82, 0.75, 0.55), low);
    tint *= mix(vec3(1.0), vec3(0.72, 0.82, 0.66), high);

    float rock = smoothstep(0.22, 0.55, slope);
    vec3 col = mix(grass * tint, dirt, rock);
    col *= 0.92 + 0.16 * texture(grass_tex, uv * 4.0).g;
    // Foto trávy má priemernú sRGB hodnotu ~0,32; po prevode do lineárneho
    // priestoru je z nej 0,08 a svet ide do čierna. Gamma 0,55 ju vráti na
    // reálnu albedu lúky (~0,25 lineárne) bez toho, aby vyhorela zem.
    col = pow(max(col, vec3(0.0)), vec3(0.55));
    col *= vec3(1.02, 1.05, 0.92);
    // makro variácia: rozbije 20 m opakovanie textúry na veľkých plochách
    float macro = texture(grass_tex, world_pos.xz * 0.0045).g;
    col *= 0.86 + 0.28 * macro;

    // snehová pokrývka: hornejšie plochy (a viac v kopcoch)
    float snowMask = snow_amount * smoothstep(0.35, 0.78, n.y) * (0.55 + 0.45 * smoothstep(-2.0, 60.0, world_pos.y));
    col = mix(col, vec3(0.93, 0.95, 0.99), clamp(snowMask, 0.0, 1.0));

    ALBEDO = col;
    ROUGHNESS = mix(0.96, 0.82, rock);
    SPECULAR = 0.18;
    NORMAL_MAP = texture(normal_tex, uv * 2.0).rgb;
    NORMAL_MAP_DEPTH = normal_strength * (1.0 - 0.5 * rock);
}
