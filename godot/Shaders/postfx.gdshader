shader_type canvas_item;
render_mode unshaded;

// GTA IV filmový look: chromatická aberácia, desaturácia, kontrast,
// chladné tiene + teplé svetlá, jemný filmový šum a vineta.
// Beží ako fullscreen ColorRect na vlastnom CanvasLayer pod HUD.

uniform sampler2D screen_tex : hint_screen_texture, filter_linear, repeat_disable;
uniform float grade_strength = 1.0;
uniform float saturation = 0.82;
uniform float contrast = 1.08;
uniform float lift = 0.012;
uniform vec3 shadow_tint = vec3(0.92, 0.98, 1.04);
uniform vec3 highlight_tint = vec3(1.04, 1.00, 0.92);
uniform float vignette = 0.28;
uniform float grain = 0.035;
uniform float aberration = 0.0016;

float hash12(vec2 p) {
    vec3 p3 = fract(vec3(p.xyx) * 0.1031);
    p3 += dot(p3, p3.yzx + 33.33);
    return fract((p3.x + p3.y) * p3.z);
}

void fragment() {
    vec2 uv = SCREEN_UV;
    vec2 c = uv - 0.5;
    float r2 = dot(c, c);

    // chromatická aberácia rastie k okrajom obrazu
    vec2 off = c * r2 * aberration * 4.0;
    vec3 col;
    col.r = texture(screen_tex, uv + off).r;
    col.g = texture(screen_tex, uv).g;
    col.b = texture(screen_tex, uv - off).b;

    // farebná korekcia iba ak grade_strength > 0
    vec3 graded = col;
    float l = dot(graded, vec3(0.2126, 0.7152, 0.0722));
    graded = mix(vec3(l), graded, saturation);
    graded = (graded - 0.5) * contrast + 0.5;
    // split toning: studené tiene, teplé svetlá (Liberty City betón)
    vec3 tint = mix(shadow_tint, highlight_tint, smoothstep(0.05, 0.72, l));
    graded *= tint;
    // mierne nadvihnuté čierne (hmlistý filmový podtón)
    graded = max(graded, vec3(lift * 0.85, lift * 0.95, lift * 1.08));

    // filmový šum (jemnejší vo svetlách, zrnitejší v tieniach)
    float n = hash12(floor(uv * vec2(1600.0, 900.0)) + floor(TIME * 24.0) * 7.13);
    graded += (n - 0.5) * grain * (0.35 + 0.65 * (1.0 - l));

    // vineta
    float vig = 1.0 - vignette * smoothstep(0.14, 0.72, r2 * 1.55);
    graded *= vig;

    COLOR = vec4(mix(col, graded, grade_strength), 1.0);
}
