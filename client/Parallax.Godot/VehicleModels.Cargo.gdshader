shader_type spatial;
render_mode diffuse_burley, specular_schlick_ggx;

uniform int cover = 0;
uniform vec4 dye : source_color;
varying vec3 local_point;
varying vec3 local_normal;

void vertex() {
    local_point = VERTEX;
    local_normal = NORMAL;
}

float seed(vec2 p) {
    vec3 p3 = fract(p.xyx * vec3(.1031, .1030, .0973));
    p3 += dot(p3, p3.yzx + 33.33);
    return fract((p3.x + p3.y) * p3.z);
}

float grain(vec2 p) {
    vec2 i = floor(p);
    vec2 u = fract(p);
    u = u * u * (3. - 2. * u);
    return mix(mix(seed(i), seed(i + vec2(1., 0.)), u.x),
        mix(seed(i + vec2(0., 1.)), seed(i + vec2(1.)), u.x), u.y);
}

void fragment() {
    // Woven stripes and panel wear stay in local metres when the body turns and pitches.
    vec2 uv = local_point.xy + local_point.z * vec2(.73, -.79);
    float pixel = length(fwidth(uv));
    float near_detail = 1. - smoothstep(.00052, .0028, pixel);
    float fine = grain(uv * 340.);
    float fold = grain(uv * vec2(57., 21.));
    float fabric = COLOR.a;
    bool web = fabric > .56 && fabric < .69;
    bool cloth = fabric > .82 || web;
    bool dyed = fabric > .69 && fabric < .94 && cover != 0;
    bool metal = fabric > .14 && fabric < .27;
    vec3 tint = COLOR.rgb;
    if (dyed) {
        vec3 ground = dye.rgb;
        if (cover == 5) {
            float patches = grain(uv * 25.) + .38 * fold + .086 * (fine - .5);
            float edge = .027 + smoothstep(.004, .025, pixel) * .23;
            ground = mix(vec3(.163, .207, .124), vec3(.39, .44, .278),
                smoothstep(.57 - edge, .57 + edge, patches));
            ground = mix(ground, vec3(.66, .624, .415), smoothstep(.88 - edge, .88 + edge, patches));
        }
        tint = ground * (.68 + .58 * dot(COLOR.rgb, vec3(.26, .63, .11)));
    }
    float variation = .18 * (fine - .5) * near_detail + .061 * (fold - .5);
    float edge_light = pow(1. - clamp(dot(NORMAL, VIEW), 0., 1.), 3.);
    if (cloth) {
        vec2 warp = uv * (web ? 2450. : 3430.);
        float thread = sin(warp.x) * cos(warp.y);
        float nap = grain(uv * vec2(121., 184.)) - .5;
        float weave = sin(uv.y * 638. + fold * 6.1 + sin(uv.x * 223.));
        variation += .093 * (fold - .5) + .087 * edge_light;
        variation += (.115 * thread + .16 * nap + .044 * weave) * near_detail;
        NORMAL = normalize(NORMAL + vec3(thread, .64 * sin(warp.y) + nap, fine - .5) * (.061 * near_detail));
    }
    float shade = .83 + .17 * clamp(local_normal.y + .53, 0., 1.);
    ALBEDO = tint * (.89 + variation) * shade;
    METALLIC = metal ? .68 : .016;
    SPECULAR = metal ? .56 : cloth ? .14 : .31;
    ROUGHNESS = clamp((metal ? .28 : cloth ? .87 : fabric < .39 ? .31 : .54) + variation, .12, .99);
}
