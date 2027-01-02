shader_type canvas_item;
render_mode unshaded;

// Finálny filmový look (GTA IV / zlatá hodina): jemné doostrovanie (unsharp
// mask), chromatická aberácia, desaturácia + kontrast, split toning (chladné
// tiene, teplé svetlá), filmový šum a vineta. Beží ako fullscreen ColorRect
// na vlastnom CanvasLayer pod HUD (CanvasLayer 5), HUD ostáva ostrý.

uniform sampler2D screen_tex : hint_screen_texture, filter_linear, repeat_disable;
uniform float grade_strength = 1.0;
uniform float saturation = 0.94;
uniform float contrast = 1.12;
uniform float lift = 0.010;
uniform vec3 shadow_tint = vec3(0.90, 0.97, 1.06);
uniform vec3 highlight_tint = vec3(1.06, 1.00, 0.90);
uniform float vignette = 0.30;
uniform float grain = 0.022;
uniform float aberration = 0.0012;
uniform float sharpness = 0.42;

float hash12(vec2 p) {
    vec3 p3 = fract(vec3(p.xyx) * 0.1031);
    p3 += dot(p3, p3.yzx + 33.33);
    return fract((p3.x + p3.y) * p3.z);
}

void fragment() {
    vec2 uv = SCREEN_UV;
    vec2 c = uv - 0.5;
    float r2 = dot(c, c);
    vec2 px = SCREEN_PIXEL_SIZE;

    // chromatická aberácia rastie k okrajom obrazu
    vec2 off = c * r2 * aberration * 4.0;
    vec3 col;
    col.r = texture(screen_tex, clamp(uv + off, vec2(0.0), vec2(1.0))).r;
    col.g = texture(screen_tex, uv).g;
    col.b = texture(screen_tex, clamp(uv - off, vec2(0.0), vec2(1.0))).b;

    // doostrovanie (unsharp mask) — vyrovná mäkkosť TAA a upscale
    if (sharpness > 0.001) {
        vec3 nb = texture(screen_tex, uv + vec2(px.x, 0.0)).rgb;
        nb += texture(screen_tex, uv - vec2(px.x, 0.0)).rgb;
        nb += texture(screen_tex, uv + vec2(0.0, px.y)).rgb;
        nb += texture(screen_tex, uv - vec2(0.0, px.y)).rgb;
        nb *= 0.25;
        vec3 detail = col - nb;
        // obmedz detail, aby ostré hrany nezačali svietiť
        detail = clamp(detail, vec3(-0.12), vec3(0.12));
        col += detail * sharpness;
    }

    // ---------- farebná korekcia ----------
    vec3 graded = max(col, vec3(0.0));
    float l = dot(graded, vec3(0.2126, 0.7152, 0.0722));
    graded = mix(vec3(l), graded, saturation);
    // S-krivka: jemné prehĺbenie tieňov a pridanie lesku svetlám
    graded = clamp(graded, 0.0, 4.0);
    graded = (graded - 0.5) * contrast + 0.5;
    graded = mix(graded, graded * graded * (3.0 - 2.0 * clamp(graded, 0.0, 1.0)), 0.18);
    // split toning: studené tiene, teplé svetlá
    vec3 tint = mix(shadow_tint, highlight_tint, smoothstep(0.04, 0.70, l));
    graded *= tint;
    // mierne nadvihnuté čierne (hmlistý filmový podtón)
    graded = max(graded, vec3(lift * 0.85, lift * 0.95, lift * 1.08));

    // filmový šum (jemnejší vo svetlách, zrnitejší v tieniach)
    float n = hash12(floor(uv * vec2(1600.0, 900.0)) + floor(TIME * 24.0) * 7.13);
    graded += (n - 0.5) * grain * (0.35 + 0.65 * (1.0 - clamp(l, 0.0, 1.0)));

    // vineta
    float vig = 1.0 - vignette * smoothstep(0.14, 0.72, r2 * 1.55);
    graded *= vig;

    COLOR = vec4(mix(col, graded, grade_strength), 1.0);
}
