shader_type spatial;
render_mode unshaded, cull_disabled, depth_draw_never, fog_disabled;
uniform float sea_level;
uniform float display_time;
uniform bool night;
varying float intensity;

void vertex() {
    float size = INSTANCE_CUSTOM.a;
    vec3 wind = vec3(.132 + .018 * size, -1., -.073);
    vec3 eye = CAMERA_POSITION_WORLD;
    vec3 box = vec3(24., 22., 24.);
    vec3 drop = mod(INSTANCE_CUSTOM.xyz * box + wind * display_time * (12.3 + 4.7 * size) - eye, box) - box * .5;
    vec3 right = cross(wind, drop);
    right /= max(length(right), .01);
    float d = length(drop);
    float fade = smoothstep(.6, 2., d) * (1. - smoothstep(6., 11., d));
    intensity = fade * (.22 + .31 * size) * smoothstep(0., .2, eye.y + drop.y - sea_level);
    // Face the observer even in a vertical dive. The projected length shortens with viewing angle.
    VERTEX = drop + wind * VERTEX.y * (.15 + size * .16)
        + right * VERTEX.x * (.006 + .0015 * d);
}

void fragment() {
    vec2 edge = abs(UV * 2. - 1.);
    ALBEDO = night ? vec3(.47,.58,.68) : vec3(.78,.84,.89);
    ALPHA = intensity * (1. - edge.x * edge.x) * (1. - edge.y * edge.y);
}
