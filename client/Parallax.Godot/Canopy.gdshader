shader_type spatial;
render_mode cull_disabled, diffuse_lambert_wrap, specular_disabled;

uniform sampler2D pattern : source_color, filter_linear_mipmap_anisotropic, repeat_disable;
uniform float display_time;
varying vec3 wood_space;

void vertex() {
    wood_space = VERTEX;
    vec3 p = (MODEL_MATRIX * vec4(VERTEX, 1.)).xyz;
    float flutter = (1. - smoothstep(.18, .88, UV.y)) * clamp(.45 + VERTEX.y * .055, .0, 1.1);
    float gust = sin(dot(p.xz, vec2(.21, .17)) - 1.58 * display_time);
    VERTEX.xz += vec2(.074, .032) * flutter * (gust + .34 * sin(p.y * 4.3 + 4.1 * display_time));
}

void fragment() {
    float dist = length(VERTEX);
    vec4 shape = texture(pattern, UV);
    bool branch = UV.y > .90;
    // Clear an envelope around the lens, including low branches. Discard whole leaves before
    // their billboards fill the screen. The fade never affects the simulated terrain.
    if (dist < 1.25) discard;
    if (!branch) {
        float threshold = mix(.49, .38, smoothstep(15., 80., dist));
        if (shape.a < threshold || shape.a < (1. - smoothstep(1.33, 2.7, dist)) * 1.05) discard;
    }
    float bark = sin(wood_space.y * 4. + 83. * wood_space.x + 49. * wood_space.z
        + 2.4 * sin(wood_space.y * 2.4 + 17. * wood_space.z));
    float shade = branch ? .83 + .135 * bark : .77 + .41 * shape.r;
    vec3 leaf = COLOR.rgb * shade;
    if (!branch) leaf *= vec3(.97, .91, .94);
    float light = max(.0, dot(NORMAL, VIEW));
    float edge = (1. - light) * (1. - light);
    ALBEDO = leaf * (branch ? 1. : 1. + .18 * edge);
    ROUGHNESS = .96;
    SPECULAR = .0;
    EMISSION = leaf * (branch ? .025 : .075 + .073 * edge);
}
