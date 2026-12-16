shader_type spatial;
render_mode diffuse_burley, specular_schlick_ggx;

uniform sampler2D grain : filter_linear_mipmap, repeat_enable;
uniform bool glass = false;
uniform bool wheels = false;
uniform bool exercise = false;
uniform bool field_detail = false;
uniform bool road = false;
uniform bool launch = false;
uniform bool night = false;
uniform float waterline = -512.;
varying vec3 local;

void vertex() {
    local = VERTEX;
}

void fragment() {
    vec2 p = local.xz + vec2(.05, 1.) * local.y;
    float fine = texture(grain, p * .82).r;
    float rain = texture(grain, vec2(p.x * .8, p.y * .084)).r;
    float variation = texture(grain, p * .13).r;
    vec3 tint = COLOR.rgb;
    float dust = wheels ? .15 : (.03 + .26 * (1. - smoothstep(.42, 1.15, local.y + fine * .19)));
    vec3 soil = vec3(.38,.284,.193) * (.52 + .72 * fine);
    ALBEDO = mix(tint * (.69 + .12 * fine + .17 * variation + .08 * rain), soil, dust);
    ROUGHNESS = wheels ? .89 : (.40 + .40 * fine);
    METALLIC = wheels ? .025 : .29;
    SPECULAR = .21;
    if (glass) {
        ALBEDO = tint * vec3(.47, .50, .49) * (.8 + .34 * rain);
        ROUGHNESS = .18;
        METALLIC = .38;
        SPECULAR = .72;
    }
    if (field_detail) {
        vec2 face = vec2(local.z + local.x * .81, local.y - local.x * .36);
        float detail = 1. - smoothstep(20., 78., length(VERTEX));
        float grit = texture(grain, face * 2.35).r;
        float wear = texture(grain, face * vec2(.48, .087)).r;
        float rim = pow(1. - clamp(dot(NORMAL, VIEW), 0., 1.), 3.);
        if (glass) {
            // Curved canopies and flat cabin glazing pick up the sky and a darker horizon.
            vec3 ray = (INV_VIEW_MATRIX * vec4(reflect(-VIEW, NORMAL), 0.)).xyz;
            float sky = smoothstep(-.12, .27, ray.y + .03 * (wear - .5));
            vec3 sheen = mix(vec3(.06,.085,.092), vec3(.41,.57,.69), sky);
            float window = smoothstep(.0,.08,tint.b - tint.r);
            vec3 reflected = mix(tint * .39, sheen, .21 + .45 * rim);
            ALBEDO = mix(tint * .86, reflected, window);
            ROUGHNESS = .105 + .08 * wear;
            METALLIC = .23;
            SPECULAR = .52;
            EMISSION = tint * (.054 * (1. - window));
            if (window > .8 && (road || launch)) {
                // Bright upper sky and cloud banks pass across each pane as the viewer moves.
                // Leave the lower edge dark where the cabin and instrument panel are reflected.
                float base = launch ? 1.63 : 1.24;
                float span = launch ? .76 : .59;
                float y = clamp((local.y - base) / span, 0., 1.);
                vec2 sky_uv = ray.xz / (.24 + max(.0, ray.y)) * vec2(.13, .157);
                float cloud = smoothstep(.43, .66, texture(grain, sky_uv + vec2(.41,.82)).r);
                float bright = sky * (.34 + .66 * cloud) * (night ? .06 : 1.);
                float seal = smoothstep(.0,.07, min(y, 1. - y));
                float shade = (.42 + .58 * smoothstep(.09, .79, y)) * (.6 + .4 * seal);
                ALBEDO *= shade;
                EMISSION += vec3(.068,.103,.14) * bright * (.62 + .75 * rim) * seal;
                NORMAL = normalize(NORMAL + (vec3(.5 - wear, grit - .5, fine - .5) *
                    vec3(.018, .006, .009)) * detail);
                if (launch) {
                    ALBEDO *= vec3(.52,.72,.91);
                    ROUGHNESS = .089 + .055 * wear;
                }
            }
            if (road) {
                if (local.x > 2.1 && local.y > .78) {
                    float reflector = .81 + .19 * cos(local.z * 199.);
                    ALBEDO *= reflector;
                    EMISSION = tint * reflector * (night ? 2.9 : .13);
                } else if (local.x < -2.12) {
                    EMISSION += tint * (night ? .72 : .04);
                } else if (window > .8) {
                    // A dark interior and reflected horizon give angled laminated glass depth.
                    float interior = smoothstep(1.21, 1.73, local.y);
                    float band = smoothstep(1.72, 1.85, local.y);
                    ALBEDO *= (.69 + .31 * interior) * (1. - .24 * band);
                    float dust = smoothstep(.63,.83,grit) * .063 * detail;
                    ALBEDO += vec3(.66,.54,.38) * dust;
                    ROUGHNESS = .13 + .085 * wear + .16 * dust;
                    METALLIC = .28;
                }
            }
        } else {
            float coat = .68 + .16 * variation + .25 * wear + .18 * fine + .09 * grit;
            float dirt = road ? 1. - smoothstep(.18, 1.27, local.y + .32 * (wear - .5)) : .0;
            float mud = wheels ? .18 : .21 * dirt;
            vec3 pigment = mix(tint * coat, soil * .56, mud);
            ALBEDO = pigment * (1. - .24 * dirt) * (.94 + .09 * rim);
            METALLIC = wheels ? .025 : .15;
            ROUGHNESS = wheels ? .89 : .39 + .26 * rain + .15 * dirt;
            SPECULAR = wheels ? .13 : .31;
            NORMAL = normalize(NORMAL + vec3(grit - .5, wear - .5, fine - .5) * detail * (wheels ? .084 : .032));
        }
    }
    if (launch && field_detail && !glass) {
        float line = 1. - smoothstep(.065,.32,abs(local.y - .045));
        float foot = 1. - smoothstep(.82,1.42,local.y);
        float inner = (1. - smoothstep(.8,1.36,abs(local.z))) * smoothstep(.77,.96,local.y);
        float shade = smoothstep(-3.83,-3.33,local.x) * (1. - smoothstep(-1.15,-.84,local.x));
        shade *= inner * (1. - smoothstep(2.13,2.35,local.y));
        ALBEDO *= (1. - .43 * shade) * (1. - .16 * line - .052 * foot);
        ROUGHNESS = mix(ROUGHNESS, .16, line);
        if (local.y > 2.33 && local.y < 2.57 && local.x < -1.17) {
            float seam = smoothstep(.87, .99, abs(sin(local.z * 9.1)));
            ALBEDO *= .92 - .14 * seam;
            ROUGHNESS = .92;
        }
    }
    if (exercise && !glass) {
        // Mottled matte finishes and panel wash. Keep team hues on the identification patches.
        float neutral = dot(tint, vec3(.25,.64,.11));
        float emblem = smoothstep(.15, .33, max(max(tint.r,tint.g),tint.b)-min(min(tint.r,tint.g),tint.b));
        vec3 coat = mix(ALBEDO, vec3(neutral), .13);
        float sun_bleach = texture(grain, vec2(local.x * .34 + local.z * .19, local.y * 1.19)).r - .5;
        if (road) {
            vec2 field = vec2(local.x - .62 * local.z, local.y * .94 + .46 * local.z);
            float shapes = texture(grain, field * .053).r + .19 * (fine - .5);
            vec3 patch = mix(vec3(.51,.54,.51), vec3(.87,.93,.81), smoothstep(.414,.46,shapes));
            patch = mix(patch, vec3(.78,.67,.57), smoothstep(.68,.727,shapes));
            float painted = smoothstep(.016,.065,tint.g-tint.b) * (1.-emblem);
            coat *= mix(vec3(.83), patch, painted);
            coat *= .79 + .21 * smoothstep(.50,1.38,local.y);
        } else {
            // Less specular glare on light-grey aircraft and hull plating.
            coat *= launch ? vec3(.64,.68,.72) : vec3(.75,.78,.80);
            coat *= 1. - (launch ? .24 : .15) * smoothstep(.42,.94,neutral);
            if (launch) {
                float fade = .74 + .26 * smoothstep(.03,2.83,local.y);
                coat *= fade;
                float runoff = texture(grain, vec2(local.x * 1.84 + local.z, local.y * .132)).r;
                coat *= 1. - .16 * smoothstep(.61,.78,runoff);
            }
        }
        ALBEDO = mix(coat, ALBEDO * .60, emblem) * (1. + .16 * sun_bleach);
        ROUGHNESS = max(ROUGHNESS, .53);
        METALLIC = .095;
    }
    if (waterline > -500. && CAMERA_POSITION_WORLD.y >= waterline) {
        float depth = waterline - (INV_VIEW_MATRIX * vec4(VERTEX, 1.)).y;
        float tint_amount = 1. - exp(-1.9 * max(0., depth));
        ALBEDO = mix(ALBEDO, vec3(.042,.205,.25), tint_amount * .92);
        METALLIC *= 1. - tint_amount;
        SPECULAR *= 1. - tint_amount;
        EMISSION *= 1. - tint_amount;
    }
}
