shader_type spatial;
render_mode cull_disabled, depth_draw_never, vertex_lighting, diffuse_lambert, specular_disabled;

uniform sampler2D grain : filter_linear_mipmap, repeat_enable;
uniform float level;
uniform float display_time;
uniform float rain;
varying vec2 sea;
varying float depth_m;

void vertex() {
    depth_m = level - VERTEX.y;
    VERTEX.y = level;
    sea = VERTEX.xz;
    NORMAL = vec3(0., 1., 0.);
}

void fragment() {
    float time = display_time * (.72 + rain * .75);
    vec2 swell = vec2(dot(sea, vec2(.8,.6)),dot(sea,vec2(-.6,.8)));
    float a = texture(grain, swell * vec2(.019,.051) - .021 * time).r;
    float b = texture(grain, sea * vec2(.086,.192) + .041 * time).r;
    float grazing = 1. - abs(clamp(dot(NORMAL,VIEW), -1.,1.));
    float shelf = smoothstep(.2,8.4,depth_m + (a - .5) * 1.4);
    vec3 lagoon = mix(vec3(.13,.62,.57),vec3(.025,.257,.407),shelf);
    vec3 horizon = mix(vec3(.61,.74,.82), vec3(.37,.462,.481),rain);
    float lace = 1. - smoothstep(.018,.77,depth_m + a + b - 1.);
    vec3 body = mix(lagoon, horizon, grazing * grazing * .85);
    body = mix(body * (.72 + .28 * a + .28 * b),vec3(.845,.926,.941),lace * b);
    bool below = CAMERA_POSITION_WORLD.y < level;
    ALBEDO = below ? vec3(.16,.475,.566) : body;
    ROUGHNESS = .58;
    ALPHA = below ? .58 : clamp(.48 + .41 * shelf + .27 * grazing, .0, .96);
}
