shader_type spatial;
render_mode cull_disabled, depth_draw_never, diffuse_burley, specular_disabled;
uniform sampler2D grain : filter_linear_mipmap, repeat_enable;
uniform float simulation_time = 0.;
uniform float drive = 0.;
uniform float bend = 0.;
uniform bool night = false;
uniform vec4 stripe : source_color;
varying vec2 hull;
varying vec3 local_eye;

void vertex() {
    const float offset = 4.5;
    hull = VERTEX.xz - vec2(offset, 0.);
    local_eye = transpose(mat3(MODEL_MATRIX)) * (CAMERA_POSITION_WORLD - MODEL_MATRIX[3].xyz);
    local_eye.x -= offset;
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
    // Reflect the local hull and cabin silhouette in small ripples, using a rough
    // ellipsoid in the boat's coordinates so nothing outside the projected view can appear.
    float margin = length(max(vec2(abs(hull.x + .1) - 3.95, abs(hull.y) - beam), vec2(0.)));
    float shadow = (1. - smoothstep(.02, .89, margin + wobble)) * .56;
    float reflected = .0;
    vec3 pigment = vec3(.035,.118,.136);
    if (local_eye.y > 0. && length(VERTEX) < 80.) {
        vec2 delta = hull - local_eye.xz;
        float run = max(.001, length(delta));
        vec2 direction = delta / run;
        float rise = max(.017, local_eye.y / run + .32 * (blot - .5) + .14 * (fizz - .5) + .08 * (mist - .5));
        vec2 scale = vec2(.234,.74);
        vec2 a = (hull + vec2(.18, wobble)) * scale;
        vec2 b = direction * scale;
        float r = dot(a,b);
        float d = r * r - dot(b,b) * (dot(a,a) - 1.);
        float near_m = (-r - sqrt(max(0.,d))) / max(.0001,dot(b,b));
        if (d > 0. && near_m > 0.) {
            float y = near_m * rise;
            float paint = 1. - smoothstep(.07,.19,abs(y - .55));
            vec3 mirror = mix(vec3(.64,.711,.70), stripe.rgb, paint);
            mirror = mix(vec3(.063,.143,.166), mirror, smoothstep(.09,.43,y));
            mirror = mix(mirror, vec3(.16,.27,.31), smoothstep(.87,1.43,y));
            float sheen = (1. - smoothstep(.96,2.5,y)) * (1. - smoothstep(2.2,4.07,near_m));
            reflected = .62 * sheen * (1. - smoothstep(.32,1.21,rise)) * smoothstep(.0,.02,d);
            pigment = mix(pigment, mirror, reflected / max(.001, shadow + reflected));
        }
    }
    float body = min(.80, reflected + shadow) * smoothstep(-.05,.55,local_eye.y);
    float coverage = foam + body * (1. - foam);
    float top = foam / max(.001,coverage);
    ALBEDO = mix(pigment, bubbles, top);
    EMISSION = bubbles * top * (night ? .032 : .26) * (.30 + .70 * lace);
    ROUGHNESS = .91;
    ALPHA = coverage * (1. - smoothstep(100.,163.,length(VERTEX))) * (FRONT_FACING ? 1. : .32);
}
