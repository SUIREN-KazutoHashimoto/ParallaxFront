shader_type spatial;
render_mode cull_disabled, depth_draw_never, diffuse_burley, specular_schlick_ggx;

uniform sampler2D grain : filter_linear_mipmap, repeat_enable;
uniform float sea_level;
uniform float daylight;
uniform float wind;
varying vec3 water_position;
varying float water_depth;

void vertex() {
    // The bottom and its projection share exactly the same triangle boundaries.
    water_depth = sea_level - VERTEX.y;
    VERTEX.y = sea_level;
    water_position = (MODEL_MATRIX * vec4(VERTEX, 1.)).xyz;
    NORMAL = vec3(0., 1., 0.);
}

void fragment() {
    vec2 p = water_position.xz;
    vec3 eye = CAMERA_POSITION_WORLD - water_position;
    float range_m = max(length(eye), .01);
    float angle = clamp(abs(eye.y) / range_m, 0., 1.);
    float grazing = pow(1. - angle, 3.);
    float t = TIME * (.53 + wind * .84);
    vec2 swell = mat2(vec2(.8, .6), vec2(-.6, .8)) * p;
    float trough = texture(grain, p * .0014 + vec2(t * .0014, -.31)).r;
    float chop = texture(grain, swell * vec2(.038, .012) - t * .013).r;
    float surge = texture(grain, swell * vec2(.016, .052) + vec2(.011, -.025) * t).r;
    vec2 detail = vec2(texture(grain, p * vec2(.085, .21) + .044 * t).r,
        texture(grain, swell * vec2(.32, .11) - .031 * t).r);
    vec2 slope = (vec2(chop, surge) - .5) * (.29 + .26 * wind)
        + (detail - .5) * (.14 + .25 * wind);
    vec3 wave = normalize(vec3(slope.x, 1., slope.y));
    bool below = eye.y < 0.;
    NORMAL = (VIEW_MATRIX * vec4(below ? -wave : wave, 0.)).xyz;

    float depth = max(0., water_depth);
    float shelf = smoothstep(.2, 8.5, depth * (.75 + .5 * trough));
    vec3 lagoon = mix(vec3(.145, .66, .60), vec3(.025, .292, .43), shelf);
    vec3 body = lagoon * (.74 + .48 * trough + .15 * (surge - .5));
    vec3 skyline = mix(vec3(.46, .67, .81), vec3(.49, .57, .62), wind);
    body = mix(body, skyline, grazing * .71);
    // A broken, moving foam line follows the true intersection with the sand.
    float breaker = depth + .79 * (surge - .5) + .21 * sin(1.7 * t + chop * 7.);
    float lace = 1. - smoothstep(.065, .62, breaker + .62 * (detail.x - .5));
    float outer = (1. - smoothstep(.018, .19, abs(breaker - .87))) * smoothstep(.32, .69, chop);
    float foam = clamp((lace + .74 * outer) * (.17 + 1.15 * detail.y), 0., .92);
    if (below) {
        body = mix(vec3(.055, .28, .34), vec3(.36, .72, .78), angle);
        foam *= .28;
    }
    ALBEDO = mix(body, vec3(.89, .96, .97), foam);
    METALLIC = below ? .04 : .13 + grazing * .22;
    ROUGHNESS = mix(.12 + .14 * wind + .055 * chop, .66, foam);
    SPECULAR = .47;
    EMISSION = body * (.07 + .07 * daylight);
    float opacity = below ? .58 : .34 + .24 * shelf + .35 * grazing;
    ALPHA = mix(opacity, .91, foam);
}
