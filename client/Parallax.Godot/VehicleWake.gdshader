shader_type spatial;
render_mode cull_disabled, depth_draw_never, diffuse_burley, specular_disabled;
uniform sampler2D grain : filter_linear_mipmap, repeat_enable;
uniform float simulation_time = 0.;
uniform float drive = 0.;
uniform float bend = 0.;
uniform bool night = false;
varying vec2 hull;

void vertex() {
    hull = VERTEX.xz - vec2(6.3, 0.);
    float beside = abs(hull.y) - (.46 + .24 * (3.75 - hull.x));
    float crest = 1. - smoothstep(.03, .75, abs(beside));
    float bow = smoothstep(-4.6, 2.1, hull.x) * (1. - smoothstep(3.3, 4.3, hull.x));
    float roll = .5 + .5 * sin(4.1 * hull.x + simulation_time * 8.2);
    VERTEX.y += (.092 + .103 * roll) * drive * bow * crest;
}

void fragment() {
    // The surface is stationary at pause. The wake is procedural and never retains a hidden actor's trail.
    float trail = max(0., -4.1 - hull.x);
    float t = simulation_time;
    float s = abs(hull.y + bend * trail * trail * .009);
    vec2 drift = hull + vec2(t * (.38 + 2.4 * drive), .16 * sin(t * 1.7));
    float blot = texture(grain, drift * vec2(.073, .152)).r;
    float fizz = texture(grain, drift * vec2(.31, .53) + .17 * blot).r;
    float mist = texture(grain, drift * 1.37 + vec2(t * .039, -.1 * t)).r;
    float wobble = .16 * (blot - .5) + .1 * (fizz - .5);
    float aft = 1. - smoothstep(4., 4.47, -hull.x);
    float fore = 1. - smoothstep(3.45, 4.22, hull.x);
    float beam = 1.32 - 1.29 * smoothstep(1., 4.34, hull.x) - .23 * smoothstep(1.2, 4., -hull.x);
    float contact = (1. - smoothstep(.014, .23, abs(s - beam + wobble))) * aft * fore;
    float transom = (1. - smoothstep(.02,.24,abs(hull.x + 4.08 + wobble))) * (1. - smoothstep(.6,1.35,s));
    float v = 1. - smoothstep(.02, .6 + trail * .038, abs(s - (.44 + .24 * (3.75 - hull.x)) + wobble * 2.));
    float prop = 1. - smoothstep(.06,.61 + .18 * trail, abs(s - .59 + wobble * 2.));
    prop *= smoothstep(3.9, 4.44, -hull.x);
    float froth = clamp(.13 + .95 * fizz + .52 * mist - .54 * blot, .0, 1.);
    float turbulence = drive * fore * (1. - smoothstep(.5,12.6,trail));
    float edge = (.36 + .28 * drive) * (contact + transom);
    float lace = smoothstep(.21, .85, froth);
    float churn = prop * (1. - smoothstep(.0, .7 + trail * .15, abs(s - .59 + wobble)));
    float broken = smoothstep(.17, .78, fizz + .58 * (mist - .5));
    float foam = clamp(edge + turbulence * (.87 * prop + .74 * v + .32 * churn), 0., .96)
        * (.31 + .48 * lace + .21 * broken);
    vec3 bubbles = mix(vec3(.31,.64,.66), vec3(.97,.99,1.), .24 + .53 * lace + .23 * broken);
    ALBEDO = bubbles;
    EMISSION = bubbles * (night ? .032 : .26) * (.30 + .70 * lace);
    ROUGHNESS = .91;
    ALPHA = foam * (1. - smoothstep(100.,163.,length(VERTEX))) * (FRONT_FACING ? 1. : .32);
}
