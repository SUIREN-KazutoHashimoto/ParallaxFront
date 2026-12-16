shader_type spatial;
render_mode diffuse_burley, specular_schlick_ggx;

uniform sampler2D grain : filter_linear_mipmap, repeat_enable;
uniform bool glass = false;
uniform bool wheels = false;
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
}
