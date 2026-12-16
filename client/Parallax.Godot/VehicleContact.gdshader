shader_type spatial;
render_mode unshaded, depth_draw_never, shadows_disabled;
uniform vec4 stroke = vec4(0.);
uniform float centre = 0.;
varying vec2 offset;

void vertex() {
    offset = VERTEX.xz;
    // Interpolate the same four road contacts as the independent wheel instances.
    vec2 axle = clamp(.5 + offset / vec2(2.82, 1.706), vec2(0.), vec2(1.));
    float left = mix(stroke.x, stroke.y, axle.x);
    float right = mix(stroke.z, stroke.w, axle.x);
    float bed = mix(left, right, axle.y);
    float middle = (1. - abs(2. * axle.x - 1.)) * (1. - abs(2. * axle.y - 1.));
    VERTEX.y = mix(bed, centre, middle) + .046;
}

void fragment() {
    vec2 q = abs(offset);
    float belly = 1. - smoothstep(.23, 1., length(q / vec2(2.83, 1.52)));
    float rubber = 1. - smoothstep(.15, 1., length((q - vec2(1.41,.853)) / vec2(.54,.36)));
    float fade = 1. - smoothstep(45., 74., length(VERTEX));
    ALBEDO = vec3(.016, .019, .014);
    ALPHA = fade * min(.8, .46 * belly + .56 * rubber);
}
