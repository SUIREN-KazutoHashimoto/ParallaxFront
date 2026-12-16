shader_type sky;

uniform sampler2D grain : filter_linear_mipmap, repeat_enable;
uniform vec3 sun_dir;
uniform float daylight;
uniform float cloud_cover;

float clouds(vec2 p) {
    return .69 * texture(grain, p).r + .23 * texture(grain, p * 3.83 + .24).r
        + .08 * texture(grain, p * 10.03 - .19).r;
}

void sky() {
    vec3 dir = normalize(EYEDIR);
    float h = max(0., dir.y);
    float disc = max(0., dot(dir, sun_dir));
    float dusk = (1. - smoothstep(.01, .51, abs(sun_dir.y))) * (1. - cloud_cover);
    vec3 horizon = mix(vec3(.13, .18, .27), vec3(.82, .892, .94), daylight);
    horizon = mix(horizon, vec3(1., .585, .36), dusk * (.52 + .48 * disc));
    vec3 zenith = mix(vec3(.024, .064, .145), vec3(.155, .385, .64), daylight);
    vec3 sky_tint = mix(horizon, zenith, smoothstep(-.055, .79, pow(h, .71)));
    vec2 p = dir.xz / (.12 + h) * .25 + vec2(.13, .68);
    float column = clouds(p);
    float rim = column - clouds(p + sun_dir.xz * .019);
    float opacity = smoothstep(.41, .62, column + .32 * cloud_cover) * smoothstep(.01, .24, h);
    vec3 cloud = mix(vec3(.56, .61, .69), vec3(1.02, 1.01, .99),
        clamp(.73 + rim * 3.2 + (disc - .5) * .37 - cloud_cover * .68, 0., 1.));
    cloud *= mix(vec3(.12, .16, .22), vec3(1.), daylight) * (1. - .29 * cloud_cover);
    cloud += vec3(.34, .14, .046) * dusk;
    vec3 color = mix(sky_tint, cloud, opacity);
    color += vec3(1., .84, .61) * (.17 * pow(disc, 6.) + .53 * pow(disc, 106.)
        + 3.2 * smoothstep(.9999, .99999, disc)) * (1. - .84 * opacity) * (1. - cloud_cover);
    COLOR = color;
}
