shader_type spatial;
render_mode diffuse_burley, specular_schlick_ggx;

uniform sampler2D grain : filter_linear_mipmap_anisotropic, repeat_enable;
uniform bool night = false;
uniform bool raining = false;
varying vec3 world;
varying vec3 facing;

// Stable, low-contrast variations per stone or roof tile. No additional textures.
float age(vec2 address) {
    vec3 q = fract(address.xyx * vec3(.1031,.1137,.1379));
    q += dot(q, q.yzx + 19.19);
    return fract((q.x + q.y) * q.z);
}

void vertex() {
    world = (MODEL_MATRIX * vec4(VERTEX, 1.)).xyz;
    facing = (MODEL_MATRIX * vec4(NORMAL, 0.)).xyz;
}

void fragment() {
    // Colour alpha encodes CoastSettlements.Finish. All buildings and piers share this batch.
    float kind = round(COLOR.a * 16.);
    vec2 p = world.xz + world.y * vec2(.23,.35);
    float patchiness = texture(grain, p * .074).r;
    float grit = texture(grain, p * .71).r;
    float dust = texture(grain, p * 2.35).r;
    float footprint = length(fwidth(world));
    float detail = 1. - smoothstep(.022, .16, footprint);
    float near_detail = 1. - smoothstep(.011, .066, footprint);
    float wet = raining ? 1. : 0.;
    vec3 tint = COLOR.rgb * (.67 + .25 * patchiness + .14 * grit + .09 * dust);
    vec3 glow = vec3(0.);
    float relief = .036;
    float rough = .85;
    float spec = .14;
    float metal = .0;

    if (kind == 9.) {
        // Lime render with salt marks close to the foundation, rain washing and a shaded eave.
        float run = texture(grain, UV * vec2(.26,.039)).r;
        float pores = texture(grain, p * 4.12 + grit * .019).r;
        float flake = smoothstep(.67,.81,.49 * patchiness + .28 * run + .23 * grit);
        float damp = 1. - smoothstep(.04,.68,UV.y + .41 * (run - .5) + .23 * (grit - .5));
        float eave = smoothstep(2.08,2.74,UV.y);
        tint *= .76 + .13 * run + near_detail * (.15 * pores - .075);
        tint *= 1. - .18 * eave - .11 * wet;
        tint = mix(tint, vec3(.27,.22,.16), .51 * flake);
        tint = mix(tint, tint * vec3(.57,.63,.54), damp);
        relief = .16 + .17 * flake;
    } else if (kind == 1.) {
        float course = world.y * 5.55 + (patchiness - .5) * .075;
        float join = smoothstep(.0,.096,fract(course));
        tint *= .78 + .13 * age(vec2(floor(course),1.)) - .16 * detail * (1. - join);
        rough = .76;
    } else if (kind == 4.) {
        // Irregular courses and recessed mineral joints, faded out before they alias at range.
        float row = UV.y * 3.57 + (grit - .5) * .087 + (patchiness - .5) * .18;
        float brick = UV.x * (1.62 + .7 * age(vec2(floor(row),3.))) + age(vec2(2.,floor(row)));
        vec2 grid = vec2(brick + (grit - .5) * .096,row);
        vec2 edge = abs(fract(grid) - vec2(.5));
        float mortar = smoothstep(.43,.495,max(edge.x,edge.y));
        float mineral = age(floor(grid));
        tint *= .61 + .29 * mineral + .12 * patchiness;
        tint = mix(tint, vec3(.18,.159,.129), .59 * detail * mortar);
        relief = .25;
    } else if (kind == 2. || kind == 5.) {
        vec2 roof = abs(facing.x) > abs(facing.z) ? world.zx : world.xz;
        vec2 cell = roof * vec2(4.12,3.92);
        float course = floor(cell.y);
        cell.x += .11 * age(vec2(course,5.));
        float lip = 1. - smoothstep(.0,.125,fract(cell.y));
        float curve = cos(6.283185 * cell.x);
        if (kind == 2.) {
            float clay = age(floor(cell));
            tint *= .71 + .13 * detail * (clay - .5) + .11 * patchiness;
            tint *= 1. - detail * (.12 * lip + .066 * curve);
            relief = .084;
        } else {
            tint *= .79 + .07 * detail * curve;
            rough = .56;
            metal = .17;
        }
        // Avoid turning the underside of a roof into a second, brightly lit roof surface.
        if (facing.y < -.15) tint *= .48;
    } else if (kind == 3. || kind == 10.) {
        vec3 ray = (INV_VIEW_MATRIX * vec4(reflect(-VIEW,NORMAL),0.)).xyz;
        float sky = smoothstep(-.16,.22,ray.y + .07 * (patchiness - .5));
        float grazing = pow(1. - clamp(dot(VIEW,NORMAL),0.,1.), 3.);
        float border = 1. - smoothstep(.73,1.04,max(abs(UV.x) * 1.92, abs(UV.y) * 1.85));
        vec3 skyline = mix(vec3(.051,.076,.057), vec3(.26,.35,.399), sky);
        tint = mix(COLOR.rgb * .34, skyline, .46 + .43 * grazing) * (.66 + .31 * border);
        relief = .009;
        rough = .2 + .065 * grit;
        metal = .18;
        spec = .46;
        if (kind == 10. && night) {
            float curtain = .78 + .081 * sin(UV.x * 32. + .72 * UV.y) + .16 * grit;
            glow = vec3(.94,.511,.208) * curtain * (.34 + .37 * border) * (1. - .72 * grazing);
        }
    } else if (kind == 11.) {
        if (night) glow = vec3(1.,.60,.25) * 1.16;
    } else if (kind == 12.) {
        // Photovoltaic panels share no light emission with the cabin glazing.
        tint *= .61;
        rough = .27;
        metal = .29;
        spec = .46;
    }

    vec3 bump = vec3(dust - .5, grit - .5, patchiness - .5);
    NORMAL = normalize(NORMAL + (VIEW_MATRIX * vec4(bump,0.)).xyz * near_detail * relief);
    ALBEDO = tint * (1. - .085 * wet);
    EMISSION = glow;
    ROUGHNESS = max(.13, rough - .22 * wet);
    SPECULAR = spec + .11 * wet;
    METALLIC = metal;
}
