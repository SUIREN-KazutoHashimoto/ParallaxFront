shader_type spatial;
render_mode cull_disabled, diffuse_lambert_wrap, specular_disabled;

uniform sampler2D pattern : filter_linear_mipmap_anisotropic, repeat_disable;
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
        float threshold = mix(.51, .35, smoothstep(6., 76., dist));
        if (shape.a < threshold || shape.a < (1. - smoothstep(1.33, 2.7, dist)) * 1.05) discard;
    }
    float bark = sin(wood_space.y * 4. + 83. * wood_space.x + 49. * wood_space.z
        + 2.4 * sin(wood_space.y * 2.4 + 17. * wood_space.z));
    float foliage = branch ? 0. : smoothstep(.23,.84,shape.g);
    vec3 wood = branch ? COLOR.rgb * (.78 + .19 * bark) : vec3(.29,.224,.152) * (.53 + .53 * shape.r);
    vec3 pigment = vec3(.82 + .32 * shape.b, .89, 1.02 - .2 * shape.b);
    vec3 leaf = COLOR.rgb * (.41 + .88 * shape.r) * pigment;
    // Upper needles and glossy leaf rims catch more skylight than the interior of the tree.
    float light = abs(dot(NORMAL, VIEW));
    float edge = (1. - light) * (1. - light);
    ALBEDO = mix(wood, leaf * (1. + .13 * edge), foliage);
    ROUGHNESS = .96;
    SPECULAR = .0;
    EMISSION = mix(wood * .018, leaf * (.057 + .074 * edge), foliage);
}
