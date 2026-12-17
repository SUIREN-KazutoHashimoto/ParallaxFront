shader_type sky;

uniform sampler2D grain : filter_linear_mipmap, repeat_enable;
uniform vec3 sun_dir;
uniform float daylight;
uniform float cloud_cover;

float clouds(vec2 p) {
    mat2 rotation = mat2(vec2(.79, -.61), vec2(.61, .79));
    float column = .63 * texture(grain, p).r;
    p = rotation * p * 2.47 + .24;
    column += .24 * texture(grain, p).r;
    p = rotation * p * 2.83 - .19;
    return column + .10 * texture(grain, p).r + .03 * texture(grain, p * 3.1).r;
}

float stars(vec3 dir) {
    vec3 cell = dir * 138.;
    vec3 key = fract(floor(cell) * vec3(.103, .107, .113));
    key += dot(key, key.yzx + 33.33);
    float value = fract((key.x + key.y) * key.z);
    vec3 r = fract(cell) - .5;
    return smoothstep(.945, .999, value) * (1. - smoothstep(.015, .18, length(r)));
}

void sky() {
    vec3 dir = normalize(EYEDIR);
    float h = max(0., dir.y);
    float disc = max(0., dot(dir, sun_dir));
    float dusk = (1. - smoothstep(.035, .48, abs(sun_dir.y))) * (1. - cloud_cover);
    vec3 horizon = mix(vec3(.092,.136,.218), vec3(.81,.86,.88), daylight);
    horizon = mix(horizon, vec3(1.,.553,.306), dusk * (.29 + .63 * disc));
    vec3 zenith = mix(vec3(.011,.027,.072), vec3(.111,.315,.556), daylight);
    vec3 color = mix(horizon, zenith, smoothstep(-.029,.86,pow(h,.67)));
    vec2 plane = dir.xz / (.094 + h);
    vec2 p = plane * vec2(.106,.129) + vec2(.41,.82);
    float moisture = texture(grain, p * .48 - .36).r;
    float column = clouds(p + .024 * moisture);
    float column_lit = clouds(p + sun_dir.xz * .027 + .024 * moisture);
    float rim = column - column_lit;
    float patches = .82 * column + .18 * moisture + cloud_cover * .34;
    float opacity = smoothstep(.454,.60,patches) * smoothstep(.008,.183,h);
    float daylight_factor = clamp(.62 + rim * 2.5 + (disc - .63) * .33 - cloud_cover * .37
        - .68 * (patches - .55), 0., 1.);
    vec3 cloud = mix(vec3(.363,.435,.54), vec3(1.12,1.083,1.055), daylight_factor);
    cloud *= mix(vec3(.124,.169,.23), vec3(1.), daylight) * (1. - .19 * cloud_cover);
    cloud += vec3(.42,.115,.027) * dusk * smoothstep(.12,.75, daylight_factor) * (.45 + .55 * disc);
    float streamers = smoothstep(.465,.73, texture(grain, plane * vec2(.053,.37) + .23).r);
    color += (.056 + .070 * streamers) * streamers * daylight * smoothstep(.02,.44,h);
    color = mix(color, mix(vec3(.105,.139,.172), vec3(.49,.555,.592), daylight), cloud_cover * .70);
    float moon = max(0., dot(dir,-sun_dir));
    if (daylight < 1.) {
        color += (stars(dir) * smoothstep(.06,.32,h) * .6
            + smoothstep(.99981,.99989,moon) + .106 * pow(moon,37.))
            * (1. - daylight) * vec3(.78,.878,1.);
    }
    color = mix(color, cloud, opacity);
    color += vec3(1.,.826,.554) * (.17 * pow(disc,5.) + .64 * pow(disc,88.)
        + 4.3 * smoothstep(.99991,.99999,disc)) * (1. - .88 * opacity) * (1. - cloud_cover);
    COLOR = color;
}
