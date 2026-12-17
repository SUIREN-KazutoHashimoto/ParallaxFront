shader_type spatial;
render_mode diffuse_burley, specular_schlick_ggx;

#include "res://CoastTrack.gdshaderinc"
#include "res://Soil.gdshaderinc"

uniform sampler2D grain : filter_linear_mipmap_anisotropic, repeat_enable;
uniform float sea_level;
uniform float display_time;
uniform float rain;
uniform bool temperate = false;
uniform bool outcrop = false;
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
    float strata = world.y + .14 * world.x + .09 * world.z + .92 * cover + .22 * stones;
    float stripe = texture(grain, vec2(.029 * p.x - .011 * p.y, .18 * strata)).r;
    float grain_light = .52 + .25 * stones + .32 * grit + .38 * sand;
    float moisture = smoothstep(.22, .84, .62 * broad + .28 * cover + .10 * stones);
    vec3 turf = mix(vec3(.205, .307, .161), vec3(.645, .558, .334), moisture);
    if (temperate) turf = mix(vec3(.174, .251, .137), vec3(.462, .435, .306), moisture);
    turf *= (.68 + .42 * cover + .12 * grit) * grain_light;
    vec3 cliff = mix(vec3(.22, .218, .186), vec3(.71, .68, .61), .33 * cover + .25 * stones + .42 * stripe);
    float fissure = 1. - smoothstep(.016, .059, abs(stripe + .27 * (grit - .5) - .43));
    cliff *= 1. - .22 * fissure;
    vec3 shingle = mix(vec3(.46, .399, .326), vec3(.90, .82, .644), .49 * cover + .51 * stones);
    float beach = smoothstep(.33, 2.23, h + (cover - .5) * 2.1 + (grit - .5) * .75);
    float rock = smoothstep(.077, .29, incline + .21 * (stones - .5)
        + .18 * (cover - .5) + max(0., h - 64.) * .0024);
    vec3 base = mix(shingle * grain_light, turf, beach);
    base = mix(base, cliff * grain_light, rock);
    float snow = smoothstep(131., 180., h + (cover - .5) * 54. - incline * 124.);
    base = mix(base, vec3(.85, .89, .92), snow);
    float footprint = min(.72, .37 * length(fwidth(world.xz)));
    if (!outcrop && h > 0.) {
        base = unpaved(base, world.xz, stones, grit, sand, footprint);
    }
    if (outcrop) {
        vec3 exposed = mix(COLOR.rgb, cliff, .33) * (.52 + .43 * stripe + .58 * grit);
        float lichen = smoothstep(.42, .71, stones + .42 * (grit - .5) - .29 * incline);
        base = mix(exposed, vec3(.45, .46, .274), lichen * .45) * grain_light;
    }
    float water = 1. - smoothstep(-.22, .54, h + .29 * (stones - .5));
    float deep = 1. - exp(-.19 * max(0., -h));
    vec3 submerged = mix(base * vec3(.49, .81, .82), vec3(.028, .16, .21) * grain_light, deep);
    if (h < 0.) {
        vec2 drift = vec2(.012, -.016) * display_time;
        float glint = texture(grain, p * .098 + drift + .035 * stones).r;
        float bands = 1. - smoothstep(.009, .071, abs(glint - .47));
        submerged *= 1. + .26 * bands * (1. - deep);
    }
    vec3 ground = mix(base, submerged, water);
    float puddle = rain * (1. - smoothstep(.004,.065,incline)) *
        smoothstep(.523,.674, cover + .23 * (grit - .5)) * smoothstep(0., .21, h);
    vec3 bump = vec3(grit - .5, 0., sand - .5) * (outcrop ? .52 : .22);
    scatter_soil(p, length(VERTEX), outcrop ? .0 : beach * (1. - rock), rain, ground, bump);
    ALBEDO = ground * (1. - rain * .18 - .15 * puddle) * (.82 + .24 * broad);
    ROUGHNESS = mix(mix(.93, .56, max(rain, water)), .152, puddle);
    SPECULAR = .054 + .13 * rain + .39 * puddle;
    bump *= (1. - .84 * puddle);
    NORMAL = normalize(NORMAL + (VIEW_MATRIX * vec4(bump, 0.)).xyz);
}
