shader_type spatial;
render_mode depth_draw_never, cull_disabled, diffuse_lambert, specular_disabled;
uniform sampler2D grain : filter_linear_mipmap, repeat_enable;
uniform float clock = 0.;
uniform float activity = 0.;
uniform float track = 1.34;
uniform float bend = 0.;
uniform bool wet = false;
varying float life;
varying vec2 seed;

// Short, chassis-local wisps. No persistent particles or trails from a previous view.
void vertex() {
    float i = float(INSTANCE_ID);
    float side = 2. * mod(i, 2.) - 1.;
    float phase = (floor(i * .5) + .31 * side) * .1;
    seed = fract(vec2(.1991, .3797) * i + .37);
    life = fract(phase + clock * (wet ? 2.83 : 1.12));
    float size = (.63 + life * (wet ? 1.06 : 3.38)) * (.71 + .54 * seed.x);
    float length_m = wet ? 3.12 : 8.4;
    vec3 local = vec3(-1.78 - length_m * life,
        .19 + life * (.47 + seed.y) + (wet ? .52 * sin(life * 3.14159) : .03),
        side * (track + (.29 + seed.x * .66) * life) + bend * life * life * 2.25);
    vec3 center = (MODELVIEW_MATRIX * vec4(local, 1.)).xyz;
    POSITION = PROJECTION_MATRIX * vec4(center + vec3(VERTEX.xy * size, 0.), 1.);
    NORMAL = (VIEW_MATRIX * vec4(0., 1., 0., 0.)).xyz;
}

void fragment() {
    vec2 uv = UV - .5;
    vec2 flow = uv * .31 + seed + vec2(.075 * life, -.061 * life);
    float broad = texture(grain, flow).r;
    float eddy = texture(grain, flow * 2.31).r;
    float edge = 1. - smoothstep(.14, .51, length(uv) + .207 * (broad - .5));
    float envelope = smoothstep(0., .1, life) * (1. - smoothstep(.12, 1., life));
    ALBEDO = (wet ? vec3(.28,.275,.23) : vec3(.47,.391,.275)) * (.78 + .36 * broad);
    ROUGHNESS = 1.;
    ALPHA = activity * envelope * edge * smoothstep(.09, .84, .63 * broad + .37 * eddy) * (wet ? .28 : .49);
}
