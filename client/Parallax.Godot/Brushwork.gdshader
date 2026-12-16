shader_type spatial;
render_mode diffuse_burley, specular_schlick_ggx;

uniform sampler2D grain : filter_linear_mipmap, repeat_enable;
uniform bool glass = false;
uniform bool wheels = false;
uniform bool field_detail = false;
uniform bool road = false;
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
}
