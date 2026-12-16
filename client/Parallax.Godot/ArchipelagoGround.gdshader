shader_type spatial;
render_mode diffuse_burley, specular_schlick_ggx;

uniform sampler2D grain : filter_linear_mipmap_anisotropic, repeat_enable;
uniform float sea_level;
uniform float rain;
varying vec3 world;
varying float incline;

void vertex() {
    world = (MODEL_MATRIX * vec4(VERTEX, 1.)).xyz;
    incline = 1. - NORMAL.y;
}

void fragment() {
    vec2 p = world.xz + world.y * vec2(.31, -.48);
    float h = world.y - sea_level;
    float broad = texture(grain, p * .0017).r;
    float cover = texture(grain, p * .012 + .37).r;
    float stones = texture(grain, p * .117).r;
    float grit = texture(grain, p * .68).r;
    float sand = texture(grain, p * 2.12).r;
    float stripe = texture(grain, vec2(.016 * p.x, .14 * (world.y + stones * .37) + .005 * p.y)).r;
    float grain_light = .55 + .28 * stones + .29 * grit + .31 * sand;
    float moisture = smoothstep(.19, .81, .58 * broad + .32 * cover + .1 * stones);
    vec3 turf = mix(vec3(.19, .275, .145), vec3(.67, .60, .375), moisture);
    turf *= (.68 + .42 * cover + .12 * grit) * grain_light;
    vec3 cliff = mix(vec3(.24, .245, .23), vec3(.69, .65, .54), .34 * cover + .23 * grit + .43 * stripe);
    vec3 shingle = mix(vec3(.46, .399, .326), vec3(.90, .82, .644), .49 * cover + .51 * stones);
    float beach = smoothstep(.33, 2.23, h + (cover - .5) * 2.1 + (grit - .5) * .75);
    float rock = smoothstep(.065, .26, incline + .17 * (stones - .5) + max(0., h - 40.) * .003);
    vec3 base = mix(shingle * grain_light, turf, beach);
    base = mix(base, cliff * grain_light, rock);
    float snow = smoothstep(176., 277., h + (cover - .5) * 114. - incline * 124.);
    base = mix(base, vec3(.85, .89, .92), snow);
    float water = 1. - smoothstep(-.22, .54, h + .29 * (stones - .5));
    float deep = 1. - exp(-.19 * max(0., -h));
    vec3 submerged = mix(base * vec3(.49, .81, .82), vec3(.028, .16, .21) * grain_light, deep);
    if (h < 0.) {
        vec2 drift = vec2(.012, -.016) * TIME;
        float glint = texture(grain, p * .098 + drift + .035 * stones).r;
        float bands = 1. - smoothstep(.009, .071, abs(glint - .47));
        submerged *= 1. + .26 * bands * (1. - deep);
    }
    vec3 ground = mix(base, submerged, water);
    ALBEDO = ground * (1. - rain * .17) * (.82 + .24 * broad);
    ROUGHNESS = mix(.93, .60, max(rain, water));
    SPECULAR = .054 + .13 * rain;
    NORMAL = normalize(NORMAL + (VIEW_MATRIX * vec4(grit - .5, 0., sand - .5, 0.)).xyz * .28);
}
